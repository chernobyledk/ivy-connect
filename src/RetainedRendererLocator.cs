using System;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Automation;
using Accessibility;

// Uses fresh COM objects and remembers only window and session evidence.
internal sealed class RetainedRendererLocator : IDisposable
{
    internal const string RendererClass = "Chrome_RenderWidgetHostHWND";
    private readonly Target target;
    private readonly WinEvent callback;
    private readonly IntPtr hook;
    private IntPtr renderer;
    internal IntPtr Renderer => Volatile.Read(ref renderer);
    private uint rendererThread;
    private int invalidated, targetInvalidated;
    internal bool TargetInvalidated => Volatile.Read(ref targetInvalidated) != 0;
    private SessionEvidence original;

    internal RetainedRendererLocator(Target target)
    {
        this.target = target;
        callback = OnWindowEvent;
        // Out-of-context WinEvent on the probe's message loop. No DLL runs inside QQ.
        hook = SetWinEventHook(0x8000, 0x8001, IntPtr.Zero, callback, (uint)target.Pid, 0, 0);
    }

    internal string Remember(IntPtr hwnd, IAccessible accessible, SessionEvidence current)
    {
        if (hook == IntPtr.Zero) return "baseline-window-events-unavailable";
        if (!current.Complete) return "baseline-session-evidence-incomplete";
        if (!target.SameWindow() || Volatile.Read(ref invalidated) != 0) return "baseline-window-changed";
        if (hwnd == IntPtr.Zero || Native.Class(hwnd) != RendererClass)
            return "baseline-renderer-unknown";
        var thread = Native.GetWindowThreadProcessId(hwnd, out uint owner);
        if (thread == 0 || owner != target.Pid) return "baseline-renderer-instance-mismatch";

        // Both the successful native mapping and the native object's reported owner must
        // identify the same renderer before it can serve as the origin of a fallback.
        if (WindowFromAccessibleObject(accessible, out var nativeOwner) != 0 || nativeOwner != hwnd)
            return "baseline-editor-owner-unproven";

        Interlocked.Exchange(ref renderer, hwnd);
        rendererThread = thread;
        original = current;
        return "baseline-recorded";
    }

    internal string TryRead(SessionEvidence current, int descendantCount, Func<SessionEvidence> refresh, Action<string> log) =>
        TryResolve(current, descendantCount, refresh, log, out _);

    internal string TryResolve(SessionEvidence current, int descendantCount, Func<SessionEvidence> refresh,
        Action<string> log, out IAccessible mapped)
    {
        mapped = null;
        var hwnd = Volatile.Read(ref renderer);
        var liveThread = Native.GetWindowThreadProcessId(hwnd, out uint owner);
        var sameRenderer = liveThread != 0 && liveThread == rendererThread &&
            owner == target.Pid && Native.Class(hwnd) == RendererClass;
        var gate = CheckEvidence(original, current, target.SameWindow(), Volatile.Read(ref invalidated) != 0,
            sameRenderer, descendantCount);
        if (gate != "eligible")
        {
            if (gate != "baseline-missing" && gate != "original-path-ambiguous")
                Interlocked.Exchange(ref invalidated, 1);
            return gate;
        }

        try
        {
            var iid = typeof(IAccessible).GUID;
            var hr = AccessibleObjectFromWindow(hwnd, unchecked((uint)-4), ref iid, out var root);
            log($"fallback client-hr=0x{hr:X8}");
            if (hr != 0 || root == null) return "client-unavailable";
            if (root.accFocus is not IAccessible editor) return "no-native-focus-object";
            if (WindowFromAccessibleObject(editor, out var nativeOwner) != 0 || nativeOwner != hwnd)
                return "editor-owner-mismatch";
            var role = editor.get_accRole(0);
            if (!Equals(role, 0x14) && !Equals(role, 0x2a)) return "editor-role-mismatch";
            if (editor.get_accState(0) is not int state || (state & 0x100041) != 0x100000)
                return "editor-state-ineligible";
            editor.accLocation(out int x, out int y, out int width, out int height, 0);
            if (!MatchesBounds(current.Bounds, x, y, width, height)) return "editor-bounds-mismatch";
            if (editor.get_accValue(0) == null) return "editor-value-unavailable";

            var after = refresh();
            var afterThread = Native.GetWindowThreadProcessId(hwnd, out uint afterOwner);
            var afterGate = CheckEvidence(original, after, target.SameWindow(), Volatile.Read(ref invalidated) != 0,
                afterThread == rendererThread && afterOwner == target.Pid && Native.Class(hwnd) == RendererClass, 0);
            if (afterGate != "eligible")
            {
                Interlocked.Exchange(ref invalidated, 1);
                return "after-read-" + afterGate;
            }
            if (!MatchesBounds(after.Bounds, x, y, width, height)) return "editor-moved-during-read";
            mapped = editor;
            return "found-current-editor";
        }
        catch (COMException ex) { return $"native-read-hr=0x{ex.HResult:X8}"; }
        catch (ElementNotAvailableException) { return "uia-element-unavailable"; }
    }

    internal static string CheckEvidence(SessionEvidence original, SessionEvidence current, bool targetAlive,
        bool lifecycleChanged, bool rendererAlive, int descendantCount)
    {
        if (!targetAlive) return "target-window-changed";
        if (lifecycleChanged) return "window-lifecycle-invalidated";
        if (original == null) return "baseline-missing";
        if (!rendererAlive) return "renderer-instance-changed";
        if (!current.Complete) return "current-session-evidence-incomplete";
        if (original.Header != current.Header || original.History != current.History ||
            original.Selection != current.Selection) return "conversation-changed";
        if (original.Editor != current.Editor) return "uia-editor-replaced";
        if (descendantCount != 0) return "original-path-ambiguous";
        return "eligible";
    }

    private static bool MatchesBounds(Rect rect, int x, int y, int width, int height) =>
        !rect.IsEmpty && width > 0 && height > 0 && Math.Abs(rect.X - x) <= 1 && Math.Abs(rect.Y - y) <= 1 &&
        Math.Abs(rect.Width - width) <= 1 && Math.Abs(rect.Height - height) <= 1;

    private void OnWindowEvent(IntPtr _, uint eventId, IntPtr hwnd, int objectId, int childId, uint eventThread, uint time)
    {
        if (!IsWatchedLifecycle(eventId, hwnd, objectId, childId, target.Hwnd, Volatile.Read(ref renderer))) return;
        if (hwnd == target.Hwnd) Interlocked.Exchange(ref targetInvalidated, 1);
        Interlocked.Exchange(ref invalidated, 1);
    }

    internal static bool IsWatchedLifecycle(uint eventId, IntPtr hwnd, int objectId, int childId, IntPtr target, IntPtr renderer) =>
        (eventId == 0x8000 || eventId == 0x8001) && objectId == 0 && childId == 0 &&
        hwnd != IntPtr.Zero && (hwnd == target || hwnd == renderer);

    public void Dispose()
    {
        if (hook != IntPtr.Zero) UnhookWinEvent(hook);
        GC.KeepAlive(callback);
    }

    private delegate void WinEvent(IntPtr handle, uint eventId, IntPtr hwnd, int objectId, int childId, uint thread, uint time);
    [DllImport("user32.dll")]
    private static extern IntPtr SetWinEventHook(uint first, uint last, IntPtr module, WinEvent callback, uint pid, uint tid, uint flags);
    [DllImport("user32.dll")]
    private static extern bool UnhookWinEvent(IntPtr hook);
    [DllImport("oleacc.dll")]
    private static extern int AccessibleObjectFromWindow(IntPtr hwnd, uint id, ref Guid iid,
        [MarshalAs(UnmanagedType.Interface)] out IAccessible accessible);
    [DllImport("oleacc.dll")]
    private static extern int WindowFromAccessibleObject([MarshalAs(UnmanagedType.Interface)] IAccessible accessible, out IntPtr hwnd);

    internal sealed record SessionEvidence(string Header, string Selection, string History, string Editor, Rect Bounds)
    {
        internal bool Complete => !String.IsNullOrEmpty(Header) && !String.IsNullOrEmpty(History) &&
            !String.IsNullOrEmpty(Editor) && !Bounds.IsEmpty && Bounds.Width > 0 && Bounds.Height > 0;

        internal static SessionEvidence Read(Controls scene)
        {
            var editor = scene.Editor;
            if (editor != null && editor.Current.IsEnabled)
            {
                var id = editor.GetRuntimeId();
                if (id?.Length > 0)
                    return new SessionEvidence(scene.ConnectionHeaderProof(), scene.SelectedConversationProof(),
                        scene.HistoryLocator(), String.Join(".", id), editor.Current.BoundingRectangle);
            }
            return new SessionEvidence(null, null, null, null, Rect.Empty);
        }
    }
}