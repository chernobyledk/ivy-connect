using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

internal static class ManualConnectionChecks
{
    private const string Epoch = "simulated-window";
    private static readonly ManualConversation Selected = new ManualConversation("测试对象", "header", "selected", "history");
    private static readonly string Route = Selected.Stamp(Epoch);

    private sealed class Wire : IPrivateTransport, ICheckedPrivateTransport
    {
        internal readonly List<ReplyRow> Rows = new List<ReplyRow> { Row("old", "历史", false) };
        internal ManualConversation Current = Selected;
        internal bool Available = true, Echo = true, Draft;
        internal int Sends;
        public string Epoch { get; set; } = ManualConnectionChecks.Epoch;
        public void RequireReady() { Read(); }
        public ReplyRow[] Read()
        {
            if (!Available) throw new PrivateRouteLostException(ManualPrivateRoute.InvalidWindow);
            Selected.RequireSame(Current);
            return Rows.ToArray();
        }
        public ReplyRow[] ReadAfterSubmit(out bool empty) { empty = true; return Read(); }
        public void Submit(string text, Action verify, Action<Action> commit) { throw new Exception("Expected checked submit"); }
        public void SubmitChecked(string text, Action<ReplyRow[]> verify, Action<Action, Action> commit, Action<string> checkpoint)
        {
            verify(Read());
            if (Draft) throw new QqEditorUnavailableException("qq-draft-present");
            commit(() => verify(Read()), () => {
                Sends++;
                if (Echo) Rows.Add(Row("reply-" + Sends, text, true));
            });
        }
    }

    private sealed class FakeModel : IPrivateReplyProvider
    {
        internal int Calls;
        internal Action DuringGeneration;
        public Task<ReplyDraft> GenerateAsync(PrivateEvent item, CancellationToken cancel)
        {
            cancel.ThrowIfCancellationRequested();
            Calls++;
            if (DuringGeneration != null) DuringGeneration();
            return Task.FromResult(new ReplyDraft("模拟回复", null));
        }
    }

    private static ReplyRow Row(string id, string text, bool? own) => new ReplyRow(id, new[] { text }, own);
    private static PrivateReplyCore Core(PrivateStore store, Wire wire, PrivateRunControl run, FakeModel model) =>
        new PrivateReplyCore(store, wire, model, run, _ => true, _ => {}, 1, manualRoute: Route);

    private static void Assert(bool passed, string label)
    {
        if (!passed) throw new InvalidOperationException(label);
        Console.WriteLine("PASS " + label);
    }

    private static void Fails<T>(Action action, string label, string expected = null) where T : Exception
    {
        try { action(); }
        catch (T error) when (expected == null || error.Message == expected) { Assert(true, label); return; }
        throw new InvalidOperationException(label);
    }

    private static void Scenario(Action<string> test)
    {
        var folder = Path.Combine(Path.GetTempPath(), "ivy-manual-check-" + Guid.NewGuid().ToString("N"));
        try { test(folder); }
        finally
        {
            foreach (var name in new[] { "private-state.dpapi", "private-state.dpapi.next", "state.lock" })
                File.Delete(Path.Combine(folder, name));
            if (Directory.Exists(folder)) Directory.Delete(folder);
        }
    }

    private static IEnumerable<Control> Descendants(Control root)
    {
        foreach (Control child in root.Controls)
            foreach (var item in new[] { child }.Concat(Descendants(child))) yield return item;
    }

    private static int Choose(string[] names, bool accept)
    {
        Exception failure = null;
        using (var dialog = new ManualConnectDialog(names))
        {
            dialog.Shown += (s, e) => dialog.BeginInvoke(new Action(() => {
                try
                {
                    var controls = Descendants(dialog).ToArray();
                    var picker = controls.OfType<ListBox>().Single();
                    var next = controls.OfType<Button>().Single(b => b.Text == "继续");
                    var confirm = controls.OfType<Button>().Single(b => b.Text == "确认并连接");
                    var back = controls.OfType<Button>().Single(b => b.Text == "返回选择");
                    Assert(!next.Enabled && !confirm.Visible, "no default window or start from initial dialog");
                    picker.SelectedIndex = 0;
                    next.PerformClick();
                    Assert(controls.OfType<Label>().Any(l => l.Visible && l.Text.Contains(ManualConnectDialog.Confirmation) &&
                        l.Text.Contains(ManualConnectDialog.Notice)), "single confirmation page with both exact user instructions");
                    Assert(picker.Visible == false && confirm.Visible, "confirmation page exposes direct start");
                    back.PerformClick();
                    Assert(picker.Visible && !confirm.Visible, "back returns to window selection");
                    next.PerformClick();
                    if (accept) confirm.PerformClick();
                    else ((Button)dialog.CancelButton).PerformClick();
                }
                catch (Exception error) { failure = error; dialog.Close(); }
            }));
            var result = dialog.ShowDialog();
            if (failure != null) throw failure;
            return result == DialogResult.OK ? dialog.WindowIndex : -1;
        }
    }

    private static void FirstUse(string folder)
    {
        using (var store = new PrivateStore(folder))
        using (var run = new PrivateRunControl())
        {
            var wire = new Wire();
            var model = new FakeModel();
            Fails<InvalidOperationException>(() => new PrivateReplyCore(store, wire, model, run, _ => true, _ => {}),
                "original verified core still requires an actual binding");
            var core = Core(store, wire, run, model);
            core.Start(null, null);
            core.Tick();
            Assert(store.State.Binding == null && store.State.EnrollmentCodeHashes.Length == 0 && model.Calls == 0,
                "manual first use starts with no binding, no enrolled code and no historical reply");
            wire.Rows.Add(Row("self", "自己的发言", true));
            wire.Rows.Add(Row("unknown", "未知方向", null));
            wire.Rows.Add(Row("a", "一样的来信", false));
            wire.Rows.Add(Row("b", "一样的来信", false));
            core.Tick();
            core.Tick();
            core.Tick();
            Assert(wire.Sends == 2 && model.Calls == 2 && core.OwnIgnored >= 2 &&
                store.State.Events.All(e => e.Phase == PrivatePhase.LocalConfirmed &&
                    e.BotQq == null && e.PeerQq == null && e.BindingVersion == Route),
                "distinct identical messages each send once; own, unknown and repeat scans ignored; no account ID invented");
            run.Pause();
            wire.Rows.Add(Row("c", "暂停期间", false));
            core.Tick();
            Assert(wire.Sends == 2, "pause does not submit");
            run.Resume();
            core.Tick();
            Assert(wire.Sends == 3, "resume uses the same guarded conversation");
            run.Stop();
            core.StopUnsubmitted();
        }
    }

    private static void Changed(string folder, bool window)
    {
        using (var store = new PrivateStore(folder))
        using (var run = new PrivateRunControl())
        {
            var wire = new Wire();
            var model = new FakeModel { DuringGeneration = () => {
                if (window) wire.Available = false;
                else wire.Current = new ManualConversation(Selected.Name, Selected.Header, "different-selected", Selected.History);
            }};
            var core = Core(store, wire, run, model);
            core.Start(null, null);
            wire.Rows.Add(Row("incoming", "测试会话变化", false));
            Fails<PrivateRouteLostException>(() => core.Tick(), window ? "invalid window has exact reselection message" :
                "changed conversation detected even with the same display name", window ? ManualPrivateRoute.InvalidWindow : null);
            Assert(run.Paused && core.BindingInvalidated && wire.Sends == 0, "no new window or conversation receives old work");
        }
    }

    private static void Stopped(string folder)
    {
        using (var store = new PrivateStore(folder))
        using (var run = new PrivateRunControl())
        {
            var wire = new Wire();
            var model = new FakeModel { DuringGeneration = run.Stop };
            var core = Core(store, wire, run, model);
            core.Start(null, null);
            wire.Rows.Add(Row("incoming", "准备停止", false));
            Fails<OperationCanceledException>(() => core.Tick(), "stop invalidates a generated result before submission");
            Assert(wire.Sends == 0 && store.State.Events.Single().Phase == PrivatePhase.Cancelled, "unsubmitted job remains cancelled");
        }
    }

    private static void Uncertain(string folder)
    {
        var wire = new Wire { Echo = false };
        using (var store = new PrivateStore(folder))
        using (var run = new PrivateRunControl())
        {
            var core = Core(store, wire, run, new FakeModel());
            core.Start(null, null);
            wire.Rows.Add(Row("incoming", "未知发送结果", false));
            Fails<PrivateRouteLostException>(() => core.Tick(), "no bubble after submit remains unresolved");
            Assert(wire.Sends == 1 && store.State.Events.Single().Phase == PrivatePhase.Uncertain, "uncertain submission persisted");
        }
        using (var store = new PrivateStore(folder))
        using (var run = new PrivateRunControl())
        {
            var core = Core(store, wire, run, new FakeModel());
            core.Start(null, null);
            wire.Rows.Add(Row("new", "后续来信", false));
            core.Tick();
            Assert(core.RecoveryBlocked && wire.Sends == 1 && store.State.Events.Count(PrivateStore.IsPending) == 1,
                "restarting with the same route neither clears nor resends the unresolved submission");
        }
    }

    private static void DraftWait(string folder)
    {
        using (var store = new PrivateStore(folder))
        using (var run = new PrivateRunControl())
        {
            var wire = new Wire();
            var provider = new FakeModel();
            var core = Core(store, wire, run, provider);
            core.Start(null, null);
            wire.Draft = true;
            wire.Rows.Add(Row("incoming", "等待草稿的来信", false));
            Fails<QqEditorUnavailableException>(() => core.Tick(), "draft blocks writing");
            Assert(wire.Sends == 0 && store.State.Events.Single().Phase == PrivatePhase.Generated,
                "reply is retained while waiting for draft");
            wire.Draft = false;
            core.Tick();
            Assert(wire.Sends == 1 && provider.Calls == 1, "after draft clears the same reply is sent once");
        }
    }

    private static void CheckSelectionRefresh()
    {
        var before = new[] { Row("a", "来信一", false), Row("b", "回信一", true), Row("c", "来信二", false) };
        var next = new ManualConversation(Selected.Name, Selected.Header, "new-row", Selected.History);
        bool Check(ReplyRow[] rows) => VerifiedChatContinuity.HasDirectionalTailOverlap(before, rows);
        Assert(Selected.RequireSame(next, verifyHistory: () => Check(before.Concat(
            new[] { Row("d", "新消息预览", false) }).ToArray())), "recreated selection is accepted when ordered history is continuous");
        Fails<PrivateRouteLostException>(() => Selected.RequireSame(next, verifyHistory: () => Check(new[] {
            Row("a", "别的会话", false), before[1], before[2] })), "selection change without matching live history stops");
        Fails<PrivateRouteLostException>(() => Selected.RequireSame(
            new ManualConversation("不同聊天对象", "changed-header", "new-row", Selected.History),
            verifyHistory: () => true), "changed right-side chat cannot use refresh exception");
    }

    private static void CheckSelectionOnlyClassification()
    {
        void Check(ManualConversation current, bool expected)
        {
            try { Selected.RequireSame(current); }
            catch (PrivateRouteLostException ex)
            {
                Assert(ex.CanRefreshSnapshot == expected, "UIA node changes permit rereading only while the displayed chat matches");
                return;
            }
            throw new Exception("a changed selection must never pass route validation");
        }

        Check(new ManualConversation(Selected.Name, Selected.Header, "different-selected", Selected.History), true);
        Check(new ManualConversation(Selected.Name, Selected.Header, "different-selected", "different-history"), true);
        Check(new ManualConversation("其他联系人", Selected.Header, "different-selected", "different-history"), false);
        Check(new ManualConversation(Selected.Name, "different-header", "different-selected", Selected.History), true);
    }

    [STAThread]
    private static int Main(string[] args)
    {
        try
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            if (args.Length == 1 && args[0] == "--verify-current-connection")
            {
                var choices = QqConnection.Collect(null, () => { }, _ => { });
                Assert(choices.Length == 1, "exactly one live QQ window available for the connection check");
                var candidate = choices.Single();
                var compatibility = QqCompatibilityLaunch.Inspect(candidate.Target, log: Console.WriteLine);
                Assert(compatibility?.HasParameter == true && compatibility.Pid == candidate.Target.Pid &&
                    compatibility.Started == candidate.Target.Start, "WMI reads the setting on the exact live QQ process");
                Assert(candidate.Visible && !candidate.Minimized && candidate.Enabled, "actual QQ window is open and usable" +
                    " (visible=" + candidate.Visible + ", minimized=" + candidate.Minimized + ", enabled=" + candidate.Enabled + ")");
                var route = ManualPrivateRoute.Capture(candidate.Target, Console.WriteLine);
                var current = ManualPrivateRoute.Capture(route.Target);
                route.Conversation.RequireSame(current.Conversation, Console.WriteLine, () =>
                    VerifiedChatContinuity.HasDirectionalTailOverlap(route.InitialRows, current.InitialRows));
                Assert(route.Stamp == current.Stamp || current.Conversation.Name == route.Conversation.Name,
                    "rechecking the live conversation keeps the confirmed route");
                Scenario(folder => {
                    using var store = new PrivateStore(folder);
                    using var control = new PrivateRunControl();
                    using var locator = new RetainedRendererLocator(route.Target);
                    using var transport = new QqPrivateTransport(route, control.Token.ThrowIfCancellationRequested, _ => { },
                        rendererLocator: locator);
                    var reply = new FixedPrivateReply(_ => throw new InvalidOperationException("live verification must not generate replies"));
                    var core = new PrivateReplyCore(store, transport, reply, control, _ => false, _ => { }, manualRoute: route.Stamp);
                    core.Start(null, null);
                    Assert(!core.RecoveryBlocked && !core.BindingInvalidated, "live read-only receive baseline reaches waiting without a challenge");
                    core.Tick();
                    Assert(!store.State.Events.Any(), "live read-only verification queued no messages");
                    control.Stop();
                });
                return 0;
            }
            if (args.Length == 1 && args[0] == "--inspect-live")
            {
                var choices = QqConnection.Collect(null, () => {}, _ => {});
                Assert(choices.Length > 0, "actual QQ windows enumerated without an old binding");
                Assert(Choose(choices.Select(c => c.ToString()).ToArray(), false) == -1, "actual window list and confirmation safely cancelled");
                var ready = choices.FirstOrDefault(c => c.Visible && !c.Minimized && c.EditorReady);
                if (ready == null)
                {
                    Console.WriteLine("SKIP live conversation capture: no expanded candidate exposes a readable message editor");
                    return 0;
                }
                var selected = ManualPrivateRoute.Capture(ready.Target);
                selected.RequireSame(Controls.Scan(selected.Target, true));
                Assert(selected.Conversation.Name.Length > 0, "actual current conversation captured read-only without account or challenge checks");
                return 0;
            }
            Assert(Choose(new[] { "模拟私聊 A", "模拟私聊 B" }, false) == -1, "cancel does not select a target to start");
            Assert(Choose(new[] { "模拟私聊 A", "模拟私聊 B" }, true) == 0, "confirm returns chosen window directly");
            CheckSelectionOnlyClassification();
            CheckSelectionRefresh();
            Scenario(FirstUse);
            Scenario(DraftWait);
            Scenario(folder => Changed(folder, true));
            Scenario(folder => Changed(folder, false));
            Scenario(Stopped);
            Scenario(Uncertain);
            return 0;
        }
        catch (Exception error) { Console.Error.WriteLine("FAIL " + error.Message); return 1; }
    }
}
