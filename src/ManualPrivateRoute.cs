using System;
using System.IO;

internal sealed class ManualConversation
{
    internal readonly string Name, Header, Selection, History;

    internal ManualConversation(string name, string header, string selection, string history)
    {
        if (String.IsNullOrWhiteSpace(name) || String.IsNullOrEmpty(header))
            throw new PrivateRouteLostException("未能读取当前会话。请打开目标私聊，再重新选择。");
        Name = name;
        Header = header;
        Selection = selection;
        History = history;
    }

    internal bool RequireSame(ManualConversation current, Action<string> log = null, Func<bool> verifyHistory = null)
    {
        bool nameChanged = current.Name != Name;
        bool headerChanged = current.Header != Header;
        bool selectionChanged = Selection != null && current.Selection != Selection;
        bool historyChanged = History != null && current.History != History;
        bool refresh = !nameChanged && (headerChanged || selectionChanged || historyChanged) &&
            !String.IsNullOrEmpty(History) && !String.IsNullOrEmpty(current.History);
        if (refresh && verifyHistory?.Invoke() == true)
        {
            log?.Invoke("manual-route snapshot-refresh result=verified-history selection=" +
                (current.Selection == null ? "unavailable" : "recreated"));
            return true;
        }
        if (nameChanged || headerChanged || selectionChanged || historyChanged)
        {
            log?.Invoke("manual-route mismatch name=" + nameChanged + " header=" + headerChanged +
                " selection=" + selectionChanged + " history=" + historyChanged);
            throw new PrivateRouteLostException(nameChanged ? "聊天对象已变化，回复已暂停。请打开原私聊或重新手工核验。" :
                "聊天页面尚无法与原私聊复核，回复已暂停。请打开原私聊再恢复。",
                canRefreshSnapshot: refresh);
        }
        return false;
    }

    internal string Stamp(string epoch)
    {
        return MessageSnapshot.Hash(String.Join("\n", new[] { "manual-private", epoch, Name, Header, Selection, History }));
    }
}

internal sealed class ManualPrivateRoute
{
    internal const string ModeLabel = "手工核验 · 用户确认";
    internal const string InvalidWindow = "所选 QQ 窗口已失效，请重新选择。";
    internal readonly Target Target;
    internal readonly ManualConversation Conversation;
    internal readonly ReplyRow[] InitialRows;
    internal readonly string Stamp;

    private ManualPrivateRoute(Target target, ManualConversation conversation, ReplyRow[] initialRows)
    {
        Target = target;
        Conversation = conversation;
        InitialRows = initialRows;
        Stamp = conversation.Stamp(QqPrivateTransport.EpochOf(target));
    }

    internal static ManualPrivateRoute Capture(Target selected, Action<string> log = null)
    {
        RequireWindow(selected);
        log?.Invoke("qq-connect stage=window-validation result=usable pid=" + selected.Pid);
        var scene = Controls.Scan(selected, true);
        RequireWindow(selected);
        var conversation = Describe(scene);
        var rows = scene.ReplyRows();
        RequireWindow(selected);
        conversation.RequireSame(Describe(scene));
        log?.Invoke("qq-connect stage=right-chat result=readable rows=" + rows.Length);
        return new ManualPrivateRoute(selected, conversation, rows);
    }

    internal static void RequireWindow(Target target)
    {
        if (!target.SameWindow()) throw new PrivateRouteLostException(InvalidWindow);
        if (!Native.Visible(target.Hwnd) || Native.IsIconic(target.Hwnd))
            throw new PrivateRouteLostException("所选 QQ 窗口未展开，请恢复后重新选择。");
        if (!Native.IsWindowEnabled(target.Hwnd))
            throw new QqCaptureUnavailableException("qq-window-dialog");
    }

    internal void RequireSame(Controls scene, Action<string> log = null)
    {
        Conversation.RequireSame(ReadCurrent(scene), log);
    }

    internal ManualConversation ReadCurrent(Controls scene)
    {
        RequireWindow(Target);
        return Describe(scene);
    }

    private static ManualConversation Describe(Controls scene)
    {
        return new ManualConversation(scene.HeaderIdentity(), scene.ConnectionHeaderProof(),
            scene.SelectedConversationProof(), scene.HistoryLocator());
    }

    internal string JournalFolder(string profile)
    {
        return Path.Combine(profile, "manual-private", Stamp.TrimEnd('=').Replace('/', '_').Replace('+', '-'));
    }
}
