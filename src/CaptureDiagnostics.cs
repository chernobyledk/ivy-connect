using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Text.RegularExpressions;

internal sealed class QqCaptureUnavailableException : InvalidOperationException
{
    internal QqCaptureUnavailableException(string location, Exception cause = null)
        : base(location, cause) { }
}

// Raised only before the first draft write. It never represents a submission result.
internal sealed class QqEditorUnavailableException : InvalidOperationException
{
    internal QqEditorUnavailableException(string location) : base(location) { }
}

internal sealed class CaptureDiagnostics
{
    private readonly object gate = new object();
    private readonly Queue<string> trace = new Queue<string>();
    private readonly Stopwatch clock = Stopwatch.StartNew();
    private readonly Action<string> log;
    private long started, lastNotice = -30000;
    private bool scanning, stalled, previouslyFailed, foreground, lastForeground;
    private int qqPoints, lastQqPoints = -2;
    private string last = "等待启动采集";
    private string lastSuccess = "无";
    private string ledger = "";

    internal CaptureDiagnostics(Action<string> log) { this.log = log; }

    internal void Begin(Target target)
    {
        var hwnd = target.Hwnd;
        var sampledAt = DateTimeOffset.UtcNow;
        var hits = CountQqPoints(hwnd);
        lock (gate)
        {
            qqPoints = hits;
            foreground = Native.Pid(Native.GetForegroundWindow()) == target.Pid;
            scanning = true;
            stalled = false;
            started = clock.ElapsedMilliseconds;
            last = "pid=" + target.Pid + " hwnd=" + target.Hwnd +
                " window=" + (!Native.IsWindow(target.Hwnd) ? "gone" : Native.IsIconic(target.Hwnd) ? "minimized" :
                    Native.Visible(target.Hwnd) ? "expanded" : "hidden-or-cloaked") +
                " qq-foreground=" + foreground +
                " qq-points=" + qqPoints + " sample-utc=" + sampledAt.ToString("HH:mm:ss.fff");
        }
    }

    // Window hit samples explain the test geometry only. They never affect reading or sending.
    private static int CountQqPoints(IntPtr hwnd)
    {
        if (!Native.IsWindow(hwnd) || Native.IsIconic(hwnd) || !Native.Visible(hwnd)) return -1;
        System.Drawing.Rectangle area;
        try { area = Native.Bounds(hwnd); }
        catch (InvalidOperationException) { return -1; }
        if (area.Width < 4 || area.Height < 4) return -1;
        int hits = 0;
        for (int x = 1; x <= 3; x++)
            for (int y = 1; y <= 3; y++)
                if (Native.RootAt(area.Left + area.Width * x / 4, area.Top + area.Height * y / 4) == hwnd)
                    hits++;
        return hits;
    }

    internal void Finish(string result, int raw, int nodes, int rows, int hr = 0, string source = null)
    {
        string info = null;
        lock (gate)
        {
            scanning = false;
            var now = clock.ElapsedMilliseconds;
            bool failed = result != "ok";
            if (!failed) lastSuccess = DateTimeOffset.Now.ToString("HH:mm:ss");
            last += " stage=receive result=" + result + " scan-ms=" + (now - started) +
                " raw=" + raw + " nodes=" + nodes + " rows=" + rows + " last-ok=" + lastSuccess +
                (source == null ? "" : " source=" + source) +
                (hr == 0 ? "" : " hr=0x" + hr.ToString("X8"));
            if (stalled || failed != previouslyFailed || qqPoints != lastQqPoints || foreground != lastForeground ||
                now - lastNotice >= (failed ? 8000 : 30000))
            {
                lastNotice = now;
                info = "capture " + last;
            }
            previouslyFailed = failed;
            lastForeground = foreground;
            lastQqPoints = qqPoints;
        }
        if (info != null) log(info);
    }

    internal bool CheckStalled()
    {
        string info = null;
        lock (gate)
        {
            if (!scanning || clock.ElapsedMilliseconds - started < 8000) return false;
            if (!stalled)
            {
                stalled = true;
                info = "capture " + last + " stage=receive result=in-flight-slow scan-ms=" +
                    (clock.ElapsedMilliseconds - started) + " last-ok=" + lastSuccess;
            }
        }
        if (info != null) log(info);
        return true;
    }

    // The panel export uses an allowlist. It never loads the old app.log or displays a raw exception.
    private static readonly Regex Field = new Regex(
        @"\b(?:pid=\d+|hwnd=\d+|window=[a-z-]+|qq-foreground=(?i:true|false)|qq-points=-?\d+|scan-ms=\d+|raw=-?\d+|nodes=-?\d+|rows=-?\d+|last-ok=\d\d:\d\d:\d\d|hr=0x[0-9A-F]{8}|(?:visible|appended|own|direction-unknown|non-text|verification|scope|accepted|observed|local|pending|failed|cancelled)=\d+|stage=[a-z-]+|result=[a-z-]+|phase=[A-Za-z]+|flag=[a-z-]+|mode=[a-z-]+|selection=[a-z-]+|source=[a-zA-Z-]+|history-rid=(?:[-\d.]+|unavailable)|mono-ms=\d+|type=[A-Za-z]+)\b",
        RegexOptions.CultureInvariant);

    internal void Observe(string entry)
    {
        if (!(entry.StartsWith("capture ") || entry.StartsWith("receive scanned ") ||
            entry.StartsWith("timing ") || entry.StartsWith("reply fault ") || entry.StartsWith("send-return ") ||
            entry.StartsWith("local-id=") || entry.StartsWith("UIA ") || entry.StartsWith("qq-compat-") ||
            entry.StartsWith("qq-startup-policy ") || entry.StartsWith("qq-connect ") || entry.StartsWith("editor-map ") ||
            entry.StartsWith("manual-route ") || entry.StartsWith("route-layout ") ||
            entry.StartsWith("editor-write "))) return;
        int detail = entry.IndexOf(" detail=", StringComparison.Ordinal);
        if (detail >= 0) entry = entry.Substring(0, detail);
        var safe = new List<string>();
        foreach (Match field in Field.Matches(entry)) safe.Add(field.Value);
        if (safe.Count == 0) return;
        lock (gate)
        {
            if (trace.Count == 45) trace.Dequeue();
            trace.Enqueue(DateTime.Now.ToString("HH:mm:ss") + "  " + String.Join(" ", safe));
        }
    }

    internal string Snapshot()
    {
        lock (gate)
            return "最近采集状况\r\n" + (scanning ? last + " stage=receive in-flight" : last) +
                "\r\n最后成功采集 " + lastSuccess + "\r\n" + ledger +
                "\r\n\r\n本次运行阶段记录\r\n" + String.Join("\r\n", trace);
    }

    internal void Ledger(string counts) { lock (gate) ledger = counts; }
}
