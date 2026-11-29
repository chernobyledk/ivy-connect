using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Automation;

internal sealed class QqPrivateTransport : IPrivateTransport, ICheckedPrivateTransport, IDisposable
{
    private readonly Target target;
    private readonly PrivateBindingProof proof;
    private readonly ManualPrivateRoute manual;
    private readonly Action guard;
    private readonly Action<string> log;
    private readonly CaptureDiagnostics capture;
    private readonly RetainedRendererLocator rendererLocator;
    private readonly Mutex windowLease;
    private bool lastCaptureHadRows;
    private string lastDiagnosticLayout;
    private ManualConversation manualLive;
    private ReplyRow[] lastRouteRows;
    private string lastRightHistory;

    internal static string EpochOf(Target target)
    {
        return target.Pid + "/" + target.Start.ToUniversalTime().ToString("O") + "/" + target.Hwnd.ToInt64();
    }
    public string Epoch { get { return EpochOf(target); } }

    internal QqPrivateTransport(PrivateBindingProof proof, Action guard, Action<string> log, bool receiptOnly = false,
        CaptureDiagnostics capture = null, RetainedRendererLocator rendererLocator = null)
        : this(VerifiedTarget(proof), proof, null, guard, log, receiptOnly, capture, rendererLocator) { }

    internal QqPrivateTransport(ManualPrivateRoute manual, Action guard, Action<string> log,
        CaptureDiagnostics capture = null, RetainedRendererLocator rendererLocator = null)
        : this(manual.Target, null, manual, guard, log, false, capture, rendererLocator) { }

    private QqPrivateTransport(Target target, PrivateBindingProof proof, ManualPrivateRoute manual, Action guard,
        Action<string> log, bool receiptOnly, CaptureDiagnostics capture, RetainedRendererLocator rendererLocator)
    {
        this.target = target;
        this.proof = proof;
        this.manual = manual;
        manualLive = manual?.Conversation;
        lastRouteRows = manual?.InitialRows;
        lastRightHistory = manual?.Conversation.History;
        this.guard = guard;
        this.log = log;
        this.capture = capture;
        this.rendererLocator = rendererLocator;
        if (proof != null)
        {
            if (Epoch != proof.Epoch) throw new PrivateRouteLostException("QQ 窗口或进程代际已变化，请重新按号核验");
        }
        RequireWindow();
        if (receiptOnly) ReadStable(() => BoundRows(Scan(false)));
        else Read();
        windowLease = new Mutex(false, @"Local\QQWindowLab.Continuous." + target.Hwnd.ToInt64());
        bool owns;
        try { owns = windowLease.WaitOne(0); }
        catch (AbandonedMutexException) { owns = true; }
        if (!owns) { windowLease.Dispose(); throw new InvalidOperationException("该 QQ 窗口已有另一个收发进程"); }
    }

    private Controls Scan(bool needEditor = true, bool receiveOnly = false)
    {
        guard();
        RequireWindow();
        var ui = Controls.Scan(target, true, receiveOnly);
        if (!ui.HasMessageArea || String.IsNullOrEmpty(ui.ConnectionHeaderProof()))
            throw new QqCaptureUnavailableException("uia-message-area");
        RequireLiveRoute(ui);
        if (ui.HasVisibleConnectionWarning()) throw new InvalidOperationException("QQ 界面显示断线或重新连接");
        if (needEditor && (ui.Editor == null || !ui.Editor.Current.IsEnabled || ui.Button == null))
            throw new QqEditorUnavailableException("uia-editor-or-button");
        guard();
        return ui;
    }

    private void RequireWindow()
    {
        if (rendererLocator?.TargetInvalidated == true)
            throw new PrivateRouteLostException("所选 QQ 窗口已销毁或重建，请重新选择。");
        if (manual != null) { ManualPrivateRoute.RequireWindow(target); return; }
        if (!target.SameWindow()) throw new PrivateRouteLostException("机器人 QQ 窗口已关闭或重建。请打开原私聊后重新连接");
        if (Native.IsIconic(target.Hwnd)) throw new PrivateRouteLostException("机器人 QQ 已最小化。请从任务栏恢复，然后重新连接");
        if (!Native.Visible(target.Hwnd)) throw new PrivateRouteLostException("机器人 QQ 已隐藏。请从系统托盘打开，然后重新连接");
        if (!Native.IsWindowEnabled(target.Hwnd)) throw new QqCaptureUnavailableException("qq-window-dialog");
    }

    private void RequireLiveRoute(Controls ui)
    {
        if (manual != null)
        {
            var current = manual.ReadCurrent(ui);
            bool refreshed = manualLive.RequireSame(current, log, () =>
                VerifiedChatContinuity.HasDirectionalTailOverlap(lastRouteRows, ui.ReplyRows()));
            if (refreshed && current.Selection != null) manualLive = current;
            return;
        }
        if (ui.HeaderIdentity() != proof.PeerDisplay)
            throw new PrivateRouteLostException("聊天对象已变化，回复已暂停。请打开原私聊或重新核验。");
        if (String.IsNullOrEmpty(proof.LoginProof) || ui.LoginEvidence(proof.BotDisplay) != proof.LoginProof)
            throw new PrivateRouteLostException("QQ 登录账号无法复核，回复已暂停。");
        var header = ui.ConnectionHeaderProof();
        var selection = ui.SelectedConversationProof();
        if (header == proof.HeaderProof && !String.IsNullOrEmpty(proof.ConversationProof) &&
            selection == proof.ConversationProof) return;
        var rows = ui.ReplyRows();
        if (header == proof.HeaderProof && !String.IsNullOrEmpty(proof.ChallengeAnchor) &&
            rows.Count(row => row.Own == false && MessageSnapshot.Hash(row.Anchor) == proof.ChallengeAnchor) == 1) return;
        var history = ui.HistoryLocator();
        if (!String.IsNullOrEmpty(history) && history == lastRightHistory &&
            VerifiedChatContinuity.HasDirectionalTailOverlap(lastRouteRows, rows)) return;
        throw new PrivateRouteLostException("当前聊天页面尚无法与原私聊复核，回复已暂停。", canRefreshSnapshot: true);
    }

    private ReplyRow[] BoundRows(Controls ui)
    {
        var rows = ui.ReplyRows();
        // Scan has already checked the route before recording the next evidence snapshot.
        if (rows.Length != 0)
        {
            lastRightHistory = ui.HistoryLocator();
            lastRouteRows = rows;
        }
        return rows;
    }

    private T ReadStable<T>(Func<T> read)
    {
        try { return ReadStable(read, guard, log); }
        catch (ElementNotAvailableException)
        {
            RequireWindow();
            throw new QqCaptureUnavailableException("uia-stale-node");
        }
        catch (COMException ex)
        {
            RequireWindow();
            log("UIA snapshot unavailable hr=0x" + ex.HResult.ToString("X8"));
            throw new QqCaptureUnavailableException("uia-transient-com", ex);
        }
    }

    private static T ReadStable<T>(Func<T> read, Action guard, Action<string> log)
    {
        for (int attempt = 0; ; attempt++)
        {
            guard();
            try { return read(); }
            catch (PrivateRouteLostException ex) when (ex.CanRefreshSnapshot && attempt < 2)
            {
                log("route snapshot read retry");
                Thread.Sleep(250);
            }
            catch (ElementNotAvailableException)
            {
                if (attempt == 2) throw;
                log("UIA transient node: retry read only");
                Thread.Sleep(250);
            }
            catch (COMException ex)
            {
                if (attempt == 2) throw;
                log("UIA COM read retry only hr=0x" + ex.HResult.ToString("X8"));
                Thread.Sleep(250);
            }
        }
    }

    public ReplyRow[] Read()
    {
        capture?.Begin(target);
        int raw = -1, nodes = -1, count = -1, hr = 0;
        string result = "interrupted", source = null;
        try
        {
            var rows = ReadStable(() => {
                var ui = Scan(false, receiveOnly: true);
                source = ui.Source;
                if (capture != null)
                {
                    var layout = "source=" + source + " history-rid=" + (ui.HistoryLocator() ?? "unavailable");
                    if (layout != lastDiagnosticLayout)
                    {
                        lastDiagnosticLayout = layout;
                        log("route-layout " + layout);
                    }
                }
                raw = ui.Bubbles.Count;
                nodes = ui.NodeCount;
                if (raw == 0 && lastCaptureHadRows) throw new QqCaptureUnavailableException("uia-empty-history");
                return BoundRows(ui);
            }, guard, log);
            lastCaptureHadRows = rows.Length != 0;
            count = rows.Length;
            result = "ok";
            return rows;
        }
        catch (ElementNotAvailableException ex)
        {
            RequireWindow();
            result = "uia-stale-node";
            hr = ex.HResult;
            throw new QqCaptureUnavailableException(result, ex);
        }
        catch (COMException ex) when (ex.HResult == unchecked((int)0x80040201) ||
            ex.HResult == unchecked((int)0x80010108) || ex.HResult == unchecked((int)0x8001010A) ||
            ex.HResult == unchecked((int)0x80131505) || ex.HResult == unchecked((int)0x800705B4))
        {
            RequireWindow();
            result = "uia-transient-com";
            hr = ex.HResult;
            throw new QqCaptureUnavailableException(result, ex);
        }
        catch (QqCaptureUnavailableException ex) { result = ex.Message; throw; }
        catch (PrivateRouteLostException) { result = "route-lost"; throw; }
        finally { capture?.Finish(result, raw, nodes, count, hr, source); }
    }

    public ReplyRow[] ReadAfterSubmit(out bool draftEmpty)
    {
        var observed = ReadStable(() => {
            var scene = Scan(false);
            var rows = BoundRows(scene);
            bool empty = false;
            try { empty = scene.Editor != null && scene.EmptyDraft(); }
            catch (ElementNotAvailableException) { log("receipt draft unavailable; check bubble independently"); }
            catch (COMException) { log("receipt draft unavailable; check bubble independently"); }
            return Tuple.Create(rows, empty);
        });
        draftEmpty = observed.Item2;
        return observed.Item1;
    }

    public void RequireReady()
    {
        ReadStable(() => {
            var scene = Scan();
            if (rendererLocator != null && scene.EmptyDraft()) MapEditor(scene, allowFallback: false, out _);
            return true;
        });
    }

    private RetainedRendererLocator.SessionEvidence ReadEditorEvidence(Controls scene)
    {
        RequireLiveRoute(scene);
        var evidence = RetainedRendererLocator.SessionEvidence.Read(scene);
        // The live route check above establishes the session independently of sidebar nodes.
        return evidence with { Header = manual?.Conversation.Header ?? proof.HeaderProof,
            History = manual?.Conversation.History ?? evidence.History,
            Selection = manual?.Conversation.Selection ?? proof?.ConversationProof };
    }

    private Accessibility.IAccessible MapEditor(Controls scene, bool allowFallback, out bool fallback)
    {
        fallback = false;
        var renderer = IntPtr.Zero;
        int descendants = -1;
        var editor = MsaaProbe.FindMappedEditor(target, scene, log, hwnd => renderer = hwnd, count => descendants = count);
        if (rendererLocator == null) return editor;
        if (editor != null)
        {
            var result = rendererLocator.Remember(renderer, editor, ReadEditorEvidence(scene));
            log("editor-map stage=locate result=" + result);
            return editor;
        }
        if (!allowFallback || descendants != 0) return null;
        var evidence = ReadEditorEvidence(scene);
        var status = rendererLocator.TryResolve(evidence, descendants, () =>
            ReadEditorEvidence(Scan()), log, out editor);
        log("editor-map stage=locate result=" + status);
        fallback = editor != null;
        return editor;
    }

    void IPrivateTransport.Submit(string text, Action verifyBefore, Action<Action> commit)
    {
        throw new InvalidOperationException("QQ 发送必须走完整的写入与提交核验");
    }

    public void SubmitChecked(string text, Action<ReplyRow[]> verify, Action<Action, Action> commit, Action<string> checkpoint)
    {
        var prepared = ReadStable(() => {
            var scene = Scan(false);
            var rows = BoundRows(scene);
            verify(rows);
            if (scene.Editor == null || !scene.Editor.Current.IsEnabled || scene.Button == null)
                throw new QqEditorUnavailableException("uia-editor-or-button");
            RequireTargetReady();
            if (!scene.EmptyDraft()) throw new QqEditorUnavailableException("qq-draft-present");
            var nativeEditor = MapEditor(scene, allowFallback: true, out bool fallback);
            if (nativeEditor == null) throw new QqEditorUnavailableException("msaa-editor-no-exact-match");
            // These are live reads from the scene whose native editor was just mapped.
            RequireLiveRoute(scene);
            if (!scene.EmptyDraft() || (fallback && nativeEditor.get_accValue(0) != String.Empty))
                throw new QqEditorUnavailableException("qq-draft-present");
            return (Editor: nativeEditor, Rows: rows, Scene: scene, Fallback: fallback);
        });
        checkpoint("identity-before-write");
        RequireTargetReady();
        verify(prepared.Rows);
        var editorForWrite = prepared.Editor;
        var writeView = prepared.Scene;
        bool usedFallback = false;
        if (prepared.Fallback)
        {
            writeView = ReadStable(() => Scan());
            verify(BoundRows(writeView));
            editorForWrite = MapEditor(writeView, allowFallback: true, out usedFallback);
            if (editorForWrite == null) throw new QqEditorUnavailableException("msaa-editor-changed-before-write");
            if (!writeView.EmptyDraft() || (usedFallback && editorForWrite.get_accValue(0) != String.Empty))
                throw new QqEditorUnavailableException("qq-draft-present");
        }
        else
        {
            RequireLiveRoute(prepared.Scene);
            if (!prepared.Scene.EmptyDraft()) throw new QqEditorUnavailableException("qq-draft-present");
            verify(prepared.Rows);
        }
        RequireTargetReady();
        checkpoint("write-start");
        RequireLiveRoute(writeView);
        if (!writeView.EmptyDraft() || (usedFallback && editorForWrite.get_accValue(0) != String.Empty))
            throw new InvalidOperationException("写入前发现未发送内容，已保留草稿。");
        RequireTargetReady();
        var writeHr = MsaaProbe.PutValue(editorForWrite, text);
        log("editor-write stage=write hr=0x" + writeHr.ToString("X8"));
        if (writeHr != 0) throw new InvalidOperationException("MSAA 写入失败，请核对草稿");
        var expected = text.Replace("\r\n", "\n");
        for (int attempt = 0; ; attempt++)
        {
            guard();
            var draft = ReadStable(() => Scan().Draft());
            if (draft == expected) break;
            if (attempt >= 2) throw new InvalidOperationException("写入后草稿回读不一致，草稿已保留");
            // Renderer can replace the editor after the write. Reacquire it without writing again.
            log("write-verification waiting for a fresh UIA read");
            Thread.Sleep(120);
        }
        checkpoint("write-confirm");
        LegacyEditor.ILegacy action = null;
        Controls submissionView = null;
        commit(() => {
            // Acquire the action only after durable intent and the final full, live route check.
            action = ReadStable(() => {
                var current = Scan();
                verify(BoundRows(current));
               RequireTargetReady();
                var button = current.Button;
                var legacy = current.Legacy(button);
                if (current.Draft() != expected || button == null || !button.Current.IsEnabled ||
                    legacy == null || legacy.CurrentRole() != 0x2b || (legacy.CurrentState() & 1) != 0 ||
                    String.IsNullOrWhiteSpace(legacy.CurrentDefaultAction()))
                    throw new InvalidOperationException("提交前草稿或发送按钮已变化，未发送");
                RequireLiveRoute(current);
                submissionView = current;
                return legacy;
            });
            checkpoint("identity-before-submit");
            RequireTargetReady();
        }, () => {
            RequireTargetReady();
            RequireLiveRoute(submissionView);
            var hr = action.DoDefaultAction();
            log("send-return hr=0x" + hr.ToString("X8"));
        });
    }

    private void RequireTargetReady()
    {
        guard();
        RequireWindow();
 
    }

    internal void ClearExactTestDraft(PrivateEvent item)
    {
        if (proof == null || item.Phase != PrivatePhase.Failed || item.Detail != "blocked-before-submit" ||
            item.BotQq != proof.BotQq || item.PeerQq != proof.PeerQq ||
            !item.Reply.StartsWith("核心验证 ", StringComparison.Ordinal))
            throw new InvalidOperationException("非本轮已确认未提交的测试草稿");
        var ui = ReadStable(() => Scan());
        if (ui.EmptyDraft()) { log("cleanup editor already empty"); return; }
        if (ui.Draft() != item.Reply ||
            !ui.ReplyRows().Any(row => row.Own == false && row.Key == item.RuntimeKey && row.Digest == item.Digest))
            throw new InvalidOperationException("草稿不等于本测试写入的完整文本，已保留");
        var mapped = MsaaProbe.FindMappedEditor(target, ui, log);
        if (mapped == null || ReadStable(() => Scan().Draft()) != item.Reply)
            throw new InvalidOperationException("清理前无法复核测试草稿");
        if (MsaaProbe.PutValue(mapped, "") != 0) throw new InvalidOperationException("测试草稿清理失败");
        for (int i = 0; i < 5; i++)
        {
            Thread.Sleep(250);
            if (ReadStable(() => Scan().EmptyDraft())) { log("cleanup exact unsubmitted test draft removed"); return; }
        }
        throw new InvalidOperationException("未确认草稿已清理");
    }

    public void Dispose() { windowLease.ReleaseMutex(); windowLease.Dispose(); }

    private static Target VerifiedTarget(PrivateBindingProof proof)
    {
        CheckNumbers(proof.BotQq, proof.PeerQq);
        return Target.FromKnownHandle(proof.Window);
    }

    internal static void CheckNumbers(string bot, string peer)
    {
        if (!Regex.IsMatch(bot ?? "", "^[0-9]{5,12}$") || !Regex.IsMatch(peer ?? "", "^[0-9]{5,12}$") || bot == peer)
            throw new InvalidOperationException("请输入两个不同的 QQ 号");
    }

    internal static PrivateBindingProof Enroll(long hwnd, string bot, string peer, string botDisplay, string peerDisplay,
        string challenge, CancellationToken token, Action<string> log)
    {
        return EnrollCore(hwnd, bot, peer, botDisplay, peerDisplay, token, log, baseline => {
            if (baseline.Any(row => row.Text == MessageSnapshot.Normalize(challenge)))
                throw new InvalidOperationException("验证编号已出现在历史中");
            log("enrollment baseline established");
            return additions => {
                var hits = additions.Where(row => row.Text == MessageSnapshot.Normalize(challenge)).ToArray();
                if (hits.Length == 0) return null;
                if (hits.Length != 1 || hits[0].Own != false) throw new InvalidOperationException("来信核验编号不唯一或方向错误");
                return hits[0];
            };
        }, () => { });
    }

    internal static PrivateBindingProof EnrollNumeric(long hwnd, string bot, string peer, string botDisplay, string peerDisplay,
        PrivateStore store, CancellationToken token, Action<string> log, Action<NumericChallenge> opened, Action<int> failures)
    {
        NumericChallenge current = null;
        return EnrollCore(hwnd, bot, peer, botDisplay, peerDisplay, token, log, baseline => {
            var code = NumericChallenge.Generate(value => store.IsEnrollmentCode(value) ||
                baseline.Any(row => (row.RawText ?? "").Trim() == value));
            store.ReserveEnrollmentCode(code);
            token.ThrowIfCancellationRequested();
            current = new NumericChallenge(code);
            log("numeric enrollment baseline established");
            opened(current);
            return additions => current.Match(additions, token, failures);
        }, () => { if (current != null) current.Check(token); });
    }

    private static PrivateBindingProof EnrollCore(long hwnd, string bot, string peer, string botDisplay, string peerDisplay,
        CancellationToken token, Action<string> log, Func<ReplyRow[], Func<ReplyRow[], ReplyRow>> begin, Action checkAttempt)
    {
        CheckNumbers(bot, peer);
        var target = Target.FromKnownHandle(hwnd);
        if (!Native.Visible(target.Hwnd) || Native.IsIconic(target.Hwnd))
            throw new InvalidOperationException("请打开机器人的展开私聊窗口");
        var binding = ReadStable(() => new Binding(target, false), token.ThrowIfCancellationRequested, log);
        var initial = ReadStable(() => {
            var ui = binding.RequireMatch();
            var login = ui.LoginEvidence(botDisplay);
            if (String.IsNullOrEmpty(login) || ui.HeaderIdentity() != peerDisplay ||
                ui.HasVisibleConnectionWarning() || !ui.EmptyDraft())
                throw new InvalidOperationException("登录头像、聊天名称、网络或空草稿核验未通过");
            return Tuple.Create(login, ui.ReplyRows(), ui.SelectedConversationProof());
        }, token.ThrowIfCancellationRequested, log);
        var timeline = new ReplyTimeline();
        var before = initial.Item2;
        if (token.WaitHandle.WaitOne(350)) token.ThrowIfCancellationRequested();
        var currentRows = ReadStable(() => binding.RequireMatch().ReplyRows(), token.ThrowIfCancellationRequested, log);
        timeline.Seed(before, currentRows);
        var match = begin(currentRows);
        while (true)
        {
            if (token.WaitHandle.WaitOne(340)) token.ThrowIfCancellationRequested();
            checkAttempt();
            if (!Native.Visible(target.Hwnd) || Native.IsIconic(target.Hwnd))
                throw new InvalidOperationException("核验期间 QQ 窗口状态变化");
            var snapshot = ReadStable(() => {
                var ui = Controls.Scan(target, true);
                if (ui.ConnectionHeaderProof() != binding.HeaderProof || ui.LoginEvidence(botDisplay) != initial.Item1 || ui.HeaderIdentity() != peerDisplay ||
                     ui.HasVisibleConnectionWarning() || !ui.EmptyDraft())
                    throw new InvalidOperationException("核验期间账号、会话、草稿或连接状态变化");
                return ui.ReplyRows();
            }, token.ThrowIfCancellationRequested, log);
            var hit = match(timeline.Advance(snapshot));
            if (hit == null) continue;
            checkAttempt();
            return Capture(target, binding, bot, peer, botDisplay, peerDisplay, initial.Item1, MessageSnapshot.Hash(hit.Anchor), initial.Item3);
        }
    }

    private static PrivateBindingProof Capture(Target target, Binding binding, string bot, string peer,
        string botDisplay, string peerDisplay, string login, string anchor, string conversation = null)
    {
        return new PrivateBindingProof { Window = target.Hwnd.ToInt64(), Epoch = EpochOf(target), Version = Guid.NewGuid().ToString("N"),
            BotQq = bot, PeerQq = peer, BotDisplay = botDisplay, PeerDisplay = peerDisplay,
            HeaderProof = binding.HeaderProof, LoginProof = login, ChallengeAnchor = anchor, ConversationProof = conversation,
            VerifiedUtc = PrivateStore.Stamp() };
    }

    internal static PrivateBindingProof ImportVerifiedRun(string file, string botDisplay)
    {
        var clear = ProtectedData.Unprotect(File.ReadAllBytes(file), null, DataProtectionScope.CurrentUser);
        try
        {
            var lines = Encoding.UTF8.GetString(clear).Split('\n');
            if (lines[0] != "QQWindowLab external-private identity record v1" ||
                !lines.Contains("proof=operator-verified-private-by-qq-number+run-specific-incoming-challenge"))
                throw new InvalidDataException("无上一轮经核验的双账号记录");
            var fields = lines.Skip(2).Select(line => line.Split(new[] { '=' }, 2)).ToDictionary(x => x[0], x => x[1]);
            CheckNumbers(fields["local"], fields["peer"]);
            var target = Target.FromKnownHandle(Int64.Parse(fields["window"]));
            if (target.Start.ToUniversalTime().ToString("O") != fields["target-process-start"])
                throw new InvalidOperationException("上一轮 QQ 进程已换代，需重新核验");
            var binding = new Binding(target, false);
            var ui = binding.RequireMatch();
            var avatar = ui.LoginEvidence(botDisplay);
            if (binding.HeaderProof != fields["header-runtime-proof"] || ui.HeaderIdentity() != fields["header-label"] ||
                String.IsNullOrEmpty(avatar) || !ui.ReplyRows().Any(row => row.Own == false &&
                    MessageSnapshot.Hash(row.Anchor) == fields["anchor"]))
                throw new InvalidOperationException("上一轮按号核验锚点或登录头像已不可复核");
            return Capture(target, binding, fields["local"], fields["peer"], botDisplay, fields["header-label"],
                avatar, fields["anchor"], ui.SelectedConversationProof());
        }
        finally { Array.Clear(clear, 0, clear.Length); }
    }
}

// Keeps proof only for one live transport. A process restart or a gap always requires independent re-verification.
// The caller separately checks the current window epoch, the login avatar and the contact header before using this.
internal sealed class VerifiedChatContinuity
{
    private string history;
    private ReplyRow[] last;
    private bool walking;

    private static bool SameRow(ReplyRow a, ReplyRow b)
    { return a.Key == b.Key && a.Digest == b.Digest && a.Own == b.Own; }

    internal bool Check(string challenge, string list, ReplyRow[] current, out bool newlyContinued)
    {
        newlyContinued = false;
        if (String.IsNullOrEmpty(challenge)) return false;
        int hits = current.Count(row => row.Own == false && MessageSnapshot.Hash(row.Anchor) == challenge);
        if (hits == 1)
        {
            history = list;
            last = current;
            walking = false;
            return true;
        }
        if (hits != 0 || !HasOverlap(list, current))
        {
            history = null;
            last = null;
            walking = false;
            return false;
        }
        last = current;
        newlyContinued = !walking;
        walking = true;
        return true;
    }

    private bool HasOverlap(string list, ReplyRow[] current) =>
        !String.IsNullOrEmpty(list) && list == history && HasDirectionalTailOverlap(last, current);

    internal static bool HasDirectionalTailOverlap(ReplyRow[] last, ReplyRow[] current)
    {
        if (last == null || last.Length < 3 ||
            current.Select(row => row.Key).Distinct().Count() != current.Length ||
            last.Select(row => row.Key).Distinct().Count() != last.Length) return false;
        int tail = Array.FindIndex(current, row => SameRow(row, last[last.Length - 1]));
        int count = Math.Min(tail + 1, last.Length);
        if (count < 3) return false;
        bool incoming = false, outgoing = false;
        for (int offset = 0; offset < count; offset++)
        {
            var row = current[tail - offset];
            if (!SameRow(row, last[last.Length - 1 - offset])) return false;
            if (String.IsNullOrWhiteSpace(row.Text) || !row.Own.HasValue) continue;
            if (row.Own.Value) outgoing = true;
            else incoming = true;
        }
        return incoming && outgoing;
    }
}
