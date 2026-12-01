using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

internal sealed class PrivateCoreForm : Form
{
    private readonly string folder;
    private readonly Predicate<ReplyRow> acceptIncoming;
    private readonly TextBox[] fields = Enumerable.Range(0, 5).Select(i => new TextBox()).ToArray();
    private readonly TextBox status = new TextBox { Dock = DockStyle.Fill, Margin = new Padding(3, 5, 3, 2),
        ReadOnly = true, Multiline = true, ScrollBars = ScrollBars.Vertical, BorderStyle = BorderStyle.None,
        AccessibleName = "运行说明与下一步" };
    private readonly Label connectionState = new Label { AutoSize = true, UseMnemonic = false };
    private readonly Label runStage = new Label { AutoSize = true, UseMnemonic = false };
    private readonly CheckBox attested = new CheckBox { Text = "已从 QQ 资料卡核对双方号码，当前打开的是这个私聊", AutoSize = true };
    private readonly Button mechanical = new Button { Text = "机械核验（验证码）", AutoSize = true };
    private readonly Button bind = new Button { Text = "生成验证码", AutoSize = true };
    private readonly Button start = new Button { Text = "开始回复", AutoSize = true };
    private readonly Button pause = new Button { Text = "暂停", AutoSize = true };
    private readonly Button stop = new Button { Text = "停止", AutoSize = true };
    private readonly Button configure = new Button { Text = "模型与密钥", AutoSize = true };
    private readonly Label modelSummary = new Label { Dock = DockStyle.Fill, Padding = new Padding(0, 5, 0, 4),
        UseMnemonic = false, UseCompatibleTextRendering = true };
    private readonly Button roleSettings = new Button { Text = "打开角色与上下文", AutoSize = true };
    private readonly Label roleSummary = new Label { Dock = DockStyle.Fill, AutoSize = true, UseMnemonic = false };
    private readonly Label roleBudgetNotice = new Label { Dock = DockStyle.Fill, AutoSize = true, UseMnemonic = false, Visible = false };
    private ModelContextReport lastModelContext;
    private readonly Button connectQq = new Button { Text = "连接 QQ", AutoSize = true };
    private readonly Button prepareQq = new Button { Text = "重新启动 QQ 应用后台设置", AutoSize = true, Visible = false };
    private readonly Button findQq = new Button { Text = "复核已有连接", AutoSize = true };
    private readonly Button manualConnect = new Button { Text = "手工核验（用户确认）", AutoSize = true };
    private readonly Button pickQq = new Button { Text = "选择 QQ 窗口", AutoSize = true };
    private readonly Button advanced = new Button { Text = "开发者模式", AutoSize = true };
    private readonly Button showQq = new Button { Text = "显示 QQ", AutoSize = true };
    private readonly Button sideQq = new Button { Text = "侧边摆放", AutoSize = true };
    private readonly Button restoreQq = new Button { Text = "恢复原位置", AutoSize = true };
    private readonly Button showCover = new Button { Text = "显示遮罩", AutoSize = true };
    private readonly Button chooseCover = new Button { Text = "选择遮罩图片", AutoSize = true };
    private readonly Button resetCover = new Button { Text = "恢复默认图片", AutoSize = true };
    private readonly Button recheckReceipt = new Button { Text = "核查本地发送", AutoSize = true };
    private readonly Button markPeerReceipt = new Button { Text = "确认对方已收到", AutoSize = true };
    private readonly Label boundChat = new Label { Dock = DockStyle.Fill, UseMnemonic = false };
    private readonly Label deliveryState = new Label { Dock = DockStyle.Fill, Height = 25, AutoEllipsis = true,
        UseMnemonic = false, Text = "最近发送 · 暂无" };
    private readonly Label coverStatus = new Label { AutoSize = true, UseMnemonic = false };
    private readonly BindingPromptPanel bindPrompt = new BindingPromptPanel();
    private readonly Panel dashboardScroll = new Panel { Dock = DockStyle.Fill, AutoScroll = true, TabIndex = 1, TabStop = false };
    private readonly PictureCoverController pictureCover;
    private readonly ToolStripMenuItem trayCover = new ToolStripMenuItem("显示遮罩");
    private readonly Icon launcherIcon;
    private readonly QqPlacement placement = new QqPlacement();
    private readonly NotifyIcon tray = new NotifyIcon { Text = "Ivy connect" };
    private readonly ComboBox mode = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 121 };
    private readonly object logGate = new object();
    private readonly CaptureDiagnostics capture;
    private readonly DeveloperPanel developer;
    private readonly System.Windows.Forms.Timer captureTimer = new System.Windows.Forms.Timer { Interval = 1000 };
    private bool coverTransition;
    private PrivateRunControl run;
    private CancellationTokenSource enrollment;
    private CancellationTokenSource discovery;
    private bool closePending;
    private bool connecting;
    private bool regenerateEnrollment;
    private bool restoreAfterStop;
    private QqCandidate selectedCandidate;
    private QqCompatibilityLaunch.ProcessInfo lastCompatibleLaunch;
    private bool allowDefaultQq;
    private Target compatibilityTarget;
    private QqCompatibilityLaunch.ProcessInfo compatibilityEvidence;
    private readonly System.Collections.Generic.HashSet<string> restartedQqGenerations = new();
    private PrivateBindingProof liveProof;
    private ManualPrivateRoute liveManual;
    private ManualPrivateRoute confirmedManual;
    private bool manualModeSelected;
    private TableLayoutPanel verifiedAccounts;
    private TableLayoutPanel mechanicalSection;
    private bool runningModel;

    internal PrivateCoreForm(string folder, Predicate<ReplyRow> acceptIncoming = null)
    {
        this.folder = folder;
        this.acceptIncoming = acceptIncoming ?? (_ => true);
        capture = new CaptureDiagnostics(Log);
        developer = new DeveloperPanel(() => capture.Snapshot(), folder, () => allowDefaultQq, enabled => {
            if (run != null || enrollment != null || connecting) return false;
            allowDefaultQq = enabled;
            Log("qq-startup-policy result=" + (enabled ? "default-fallback" : "prepared-window"));
            if (enabled) prepareQq.Hide();
            return true;
        }, async () => { if (run == null) await LaunchCompatibleQq(); }, DescribeConnectionForDeveloper, DescribeMemoryForDeveloper);
        Text = "Ivy connect " + Application.ProductVersion;
        launcherIcon = PresentationAssets.ReadIcon();
        Icon = launcherIcon;
        tray.Icon = launcherIcon;
        AutoScaleDimensions = new SizeF(96, 96);
        AutoScaleMode = AutoScaleMode.Dpi;
        Font = LabTheme.Font();
        ClientSize = new Size(760, 716);
        MinimumSize = new Size(560, 410);
        StartPosition = FormStartPosition.CenterScreen;
        BuildLayout();
        pictureCover = new PictureCoverController(folder, text => coverStatus.Text = text);
        pictureCover.OpenChanged += RefreshCoverToggle;
        DisplayBinding(null, false);
        SetConnection("未连接", "点击「连接 QQ」，打开目标私聊后确认聊天对象。也可选择机械核验。");
        try
        {
            PrivateProfile.Migrate(folder);
            using (var store = new PrivateStore(folder))
            {
                var p = store.State.Binding;
                if (p != null)
                {
                    ReadLegacySubmissionTime(store.State.Events.FirstOrDefault(PrivateStore.IsPending));
                    var saved = new[] { p.BotQq, p.PeerQq, p.BotDisplay, p.PeerDisplay };
                    for (int i = 0; i < saved.Length; i++) fields[i].Text = saved[i];
                    DisplayBinding(p, false);
                    status.Text = Summary(store, "已保存核验。打开原私聊后选择机械核验，或选择手工核验。");
                }
            }
            Log("startup version=" + Application.ProductVersion + " pid=" + System.Diagnostics.Process.GetCurrentProcess().Id);
        }
        catch (Exception ex) { SetConnection("未连接", "状态不可读取。" + ModelConfigForm.DisplayError(ex)); }
        RefreshModelSummary();
        connectQq.Click += async (s, e) => await StartManualConnection();
        findQq.Click += async (s, e) => await LocateQq();
        manualConnect.Click += async (s, e) => await StartManualConnection(chooseAgain: true);
        prepareQq.Click += async (s, e) => await LaunchCompatibleQq(compatibilityTarget);
        pickQq.Click += async (s, e) => await SelectCandidate();
        advanced.Click += (s, e) => ToggleDeveloper();
        captureTimer.Tick += (s, e) => {
            if (run != null && !run.Paused && !run.Token.IsCancellationRequested &&
                capture.CheckStalled() && runStage.Text != "运行阶段 · 正在重新连接")
                SetConnection("正在重新连接", "聊天页面正在刷新，正在重新连接。请保持原私聊展开。");
            developer.RefreshSnapshot();
        };
        captureTimer.Start();
        showQq.Click += async (s, e) => await ArrangeQq("show");
        sideQq.Click += async (s, e) => await ArrangeQq("side");
        restoreQq.Click += async (s, e) => await ArrangeQq("restore");
        showCover.Click += async (s, e) => await TogglePictureCover();
        trayCover.Click += async (s, e) => await TogglePictureCover();
        chooseCover.Click += (s, e) => ChoosePicture();
        resetCover.Click += (s, e) => ChangePicture(() => pictureCover.Reset());
        recheckReceipt.Click += async (s, e) => await CheckPendingReceipt();
        markPeerReceipt.Click += (s, e) => ConfirmPeerReceipt();
        var menu = new ContextMenuStrip();
        menu.Items.Add("显示控制窗", null, (s, e) => ShowControl());
        menu.Items.Add("停止自动回复", null, (s, e) => RequestStop());
        menu.Items.Add("显示 QQ", null, async (s, e) => await ArrangeQq("show"));
        menu.Items.Add(trayCover);
        tray.ContextMenuStrip = menu;
        tray.DoubleClick += (s, e) => ShowControl();
        Resize += (s, e) => {
            if (WindowState != FormWindowState.Minimized) return;
            tray.Visible = true;
            Hide();
        };
        mechanical.Click += async (s, e) => {
            confirmedManual = null;
            manualModeSelected = false;
            ShowMechanicalFields(true);
            var saved = SavedBinding();
            DisplayBinding(saved, false);
            if (saved != null)
            {
                await LocateQq();
            }
            else if (!QqConnection.IsRunning()) await LaunchCompatibleQq();
            else SetConnection("待机械核验", "请填双方 QQ 资料。选定窗口后，生成并发送验证码。");
        };
        bind.Click += async (s, e) => await Enroll();
        bindPrompt.Regenerate += async (s, e) => {
            bindPrompt.End("正在生成新验证码…");
            if (enrollment == null) await Enroll();
            else { regenerateEnrollment = true; enrollment.Cancel(); }
        };
        bindPrompt.Cancel += (s, e) => {
            regenerateEnrollment = false;
            bindPrompt.End();
            if (enrollment != null) enrollment.Cancel();
        };
        configure.Click += (s, e) => {
            using (var dialog = new ModelConfigForm(folder, Log)) dialog.ShowDialog(this);
            RefreshModelSummary();
        };
        roleSettings.Click += (s, e) => {
            try
            {
                using var dialog = new RoleSettingsForm(folder, run == null && enrollment == null && !connecting, ChangeModelContext);
                dialog.ShowDialog(this);
                RefreshModelSummary();
            }
            catch (Exception error) { status.Text = "无法打开角色设置 · " + ModelConfigForm.DisplayError(error); }
        };
        mode.SelectedIndexChanged += (s, e) => {
            status.Text = mode.SelectedIndex == 0 ? "固定回复模式。点击启动后开始监听。" :
                "模型回复模式。启动后，已绑定私聊的新文字和设置范围内的上下文会发送给所配置的 API。";
        };
        start.Click += async (s, e) => await StartCore();
        pause.Click += (s, e) => {
            if (run == null || run.Token.IsCancellationRequested) return;
            if (run.Paused) { run.Resume(); pause.Text = "暂停"; SetConnection("运行中", "正在复核后恢复…"); }
            else { run.Pause(); pause.Text = "恢复"; SetConnection("暂停", "已请求暂停。已提交动作继续核查。"); }
        };
        stop.Click += (s, e) => RequestStop();
        FormClosing += (s, e) => {
            if (!connecting && run == null && enrollment == null) return;
            e.Cancel = true; closePending = true; RequestStop();
        };
        FormClosed += (s, e) => {
            captureTimer.Dispose();
            pictureCover.Dispose();
            try { if (placement.Restore()) Log("layout restored at close"); }
            catch (Exception ex) { Log("layout restore failed " + ModelConfigForm.DisplayError(ex)); }
            tray.Dispose();
            menu.Dispose();
            launcherIcon.Dispose();
        };
        UpdateButtons();
    }

    private void ToggleDeveloper()
    {
        if (developer.Visible) { CloseDeveloper(); return; }
        dashboardScroll.Hide();
        developer.Open();
        advanced.Text = "返回主界面";
    }

    private void CloseDeveloper()
    {
        developer.ClosePanel();
        dashboardScroll.Show();
        advanced.Text = "开发者模式";
        advanced.Focus();
    }

    private TableLayoutPanel Account(string title, int numberIndex, int nicknameIndex)
    {
        var card = new TableLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, ColumnCount = 2, Padding = new Padding(12, 2, 12, 8) };
        card.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        card.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        if (!SystemInformation.HighContrast) card.BackColor = Color.White;
        var heading = LabTheme.Section(title);
        card.Controls.Add(heading, 0, 0);
        card.SetColumnSpan(heading, 2);
        var labels = new[] { "QQ 号", "QQ 昵称" };
        var indexes = new[] { numberIndex, nicknameIndex };
        for (int i = 0; i < indexes.Length; i++)
        {
            var label = new Label { Text = labels[i], AutoSize = true, Anchor = AnchorStyles.Left };
            var input = fields[indexes[i]];
            input.AccessibleName = title + " " + labels[i];
            input.Dock = DockStyle.Top;
            input.MaxLength = i == 0 ? 12 : 60;
            card.Controls.Add(label, 0, i + 1);
            card.Controls.Add(input, 1, i + 1);
        }
        return card;
    }

    private void BuildLayout()
    {
        if (!SystemInformation.HighContrast) { BackColor = LabTheme.Surface; ForeColor = LabTheme.Ink; }
        var buttonSet = new[] { mechanical, bind, start, pause, stop, configure, roleSettings, findQq, connectQq, prepareQq, manualConnect, pickQq, advanced,
            showQq, sideQq, restoreQq, showCover, chooseCover, resetCover, recheckReceipt, markPeerReceipt };
        foreach (var button in buttonSet) LabTheme.StyleButton(button);
        LabTheme.StyleButton(start, LabTheme.Green);
        LabTheme.StyleButton(stop, LabTheme.Danger);
        LabTheme.StyleButton(configure, LabTheme.Green);
        LabTheme.StyleButton(connectQq, LabTheme.Green);

        var header = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 2,
            Padding = new Padding(18, 8, 16, 8), TabIndex = 0 };
        header.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        header.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        if (!SystemInformation.HighContrast) header.BackColor = Color.White;
        var title = new Label { Text = "Ivy connect", AutoSize = true, Font = LabTheme.Font(18, FontStyle.Bold), Margin = Padding.Empty };
        var version = new Label { Text = "v" + Application.ProductVersion, AutoSize = true, Font = LabTheme.Font(9), Margin = Padding.Empty };
        var identity = new TableLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, ColumnCount = 1, Margin = Padding.Empty };
        identity.Controls.Add(title);
        identity.Controls.Add(version);
        var headerActions = LabTheme.Row(configure, advanced);
        headerActions.Anchor = AnchorStyles.Right;
        headerActions.Dock = DockStyle.None;
        headerActions.WrapContents = false;
        header.Controls.Add(identity, 0, 0);
        header.Controls.Add(headerActions, 1, 0);

        var stateLine = LabTheme.Row(connectionState, runStage);
        connectionState.Font = LabTheme.Font(11, FontStyle.Bold);
        connectionState.Margin = new Padding(3, 5, 16, 2);
        runStage.Margin = new Padding(3, 7, 2, 2);
        if (!SystemInformation.HighContrast) { status.BackColor = Color.White; status.ForeColor = LabTheme.Ink; }
        var connectionCard = Card("QQ 连接与回复");
        connectionCard.Controls.Add(stateLine);
        boundChat.AutoEllipsis = true;
        boundChat.Height = 25;
        connectionCard.Controls.Add(boundChat);
        connectionCard.Controls.Add(deliveryState);
        status.Height = 58;
        connectionCard.Controls.Add(status);
        connectionCard.Controls.Add(LabTheme.Row(connectQq, manualConnect, mechanical));
        connectionCard.Controls.Add(LabTheme.Row(prepareQq));

        verifiedAccounts = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 2 };
        verifiedAccounts.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        verifiedAccounts.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        verifiedAccounts.Controls.Add(Account("电脑端自动回复账号", 0, 2), 0, 0);
        verifiedAccounts.Controls.Add(Account("给它发消息的聊天对象", 1, 3), 1, 0);

        var openData = new Button { Text = "打开数据目录" };
        var backup = new Button { Text = "备份本机数据" };
        var about = new Button { Text = "关于 Ivy connect" };
        LabTheme.StyleButton(openData);
        LabTheme.StyleButton(backup);
        LabTheme.StyleButton(about);
        openData.Click += (s, e) => DataAction(false);
        backup.Click += (s, e) => DataAction(true);
        about.Click += (s, e) => MessageBox.Show(this, Text + "\r\n版本 v" + Application.ProductVersion +
            "\r\nWindows QQ 单私聊自动回复", "关于 Ivy connect", MessageBoxButtons.OK, MessageBoxIcon.Information);
        fields[4].ReadOnly = true;
        fields[4].Width = 175;
        fields[4].AccessibleName = "自动获取的窗口句柄";
        fields[4].TabStop = false;
        developer.AddCommands(new Control[] { sideQq, restoreQq },
            new Control[] { recheckReceipt, markPeerReceipt },
            new Control[] { openData, backup, about });

        var body = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 1, Padding = new Padding(14, 8, 14, 12), TabIndex = 0 };
        // Measure the wrapped rows at the dashboard's width rather than at
        // their minimum width, which would leave empty space below each card.
        var column = new ColumnStyle(SizeType.Absolute);
        body.ColumnStyles.Add(column);
        void FitDashboard()
        {
            column.Width = Math.Max(0, dashboardScroll.ClientSize.Width - body.Padding.Horizontal -
                SystemInformation.VerticalScrollBarWidth);
            foreach (TableLayoutPanel card in body.Controls)
                card.ColumnStyles[0].Width = Math.Max(0, column.Width - card.Padding.Horizontal - card.Margin.Horizontal);
        }
        dashboardScroll.SizeChanged += (_, _) => FitDashboard();
        DpiChanged += (_, _) => BeginInvoke((Action)FitDashboard);
        body.Controls.Add(connectionCard);
        mechanicalSection = Card("机械核验");
        mechanicalSection.Controls.Add(verifiedAccounts);
        mechanicalSection.Controls.Add(attested);
        mechanicalSection.Controls.Add(LabTheme.Row(findQq, pickQq, bind));
        mechanicalSection.Controls.Add(bindPrompt);
        body.Controls.Add(mechanicalSection);
        ShowMechanicalFields(false);

        var modelCard = Card("模型与密钥");
        modelSummary.MinimumSize = new Size(0, 67);
        modelSummary.AutoEllipsis = true;
        modelCard.Controls.Add(modelSummary);
        body.Controls.Add(modelCard);

        var roleCard = Card("角色与上下文");
        roleCard.Controls.Add(roleSummary);
        roleCard.Controls.Add(roleBudgetNotice);
        roleCard.Controls.Add(LabTheme.Row(roleSettings));
        body.Controls.Add(roleCard);

        var appearance = Card("遮罩与图片");
        appearance.Controls.Add(LabTheme.Row(showCover, chooseCover, resetCover, showQq));
        appearance.Controls.Add(coverStatus);
        body.Controls.Add(appearance);
        dashboardScroll.Controls.Add(body);
        FitDashboard();

        mode.Items.AddRange(new[] { "固定回复", "模型回复" });
        mode.AccessibleName = "回复方式";
        mode.SelectedIndex = 0;
        var actions = LabTheme.Row(mode, start, pause, stop);
        actions.Dock = DockStyle.Bottom;
        actions.Padding = new Padding(14, 5, 12, 6);
        actions.TabIndex = 2;
        if (!SystemInformation.HighContrast) actions.BackColor = Color.White;
        var workspace = new Panel { Dock = DockStyle.Fill, TabIndex = 1 };
        workspace.Controls.Add(dashboardScroll);
        workspace.Controls.Add(developer);
        Controls.Add(workspace);
        Controls.Add(actions);
        Controls.Add(header);
        Shown += (sender, args) => {
            var area = Screen.FromControl(this).WorkingArea;
            if (Width > area.Width || Height > area.Height)
                Size = new Size(Math.Min(Width, area.Width), Math.Min(Height, area.Height));
        };
    }

    private static TableLayoutPanel Card(string heading)
    {
        var card = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 1, Padding = new Padding(12, 2, 12, 7), Margin = new Padding(0, 0, 0, 8) };
        card.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute));
        if (!SystemInformation.HighContrast) card.BackColor = Color.White;
        card.Controls.Add(LabTheme.Section(heading));
        return card;
    }

    private void DataAction(bool backup)
    {
        try
        {
            if (!backup) LabData.OpenFolder(folder);
            else
            {
                if (run != null || connecting || enrollment != null)
                {
                    developer.Report("请先停止回复或身份核验，再备份消息账本。");
                    return;
                }
                var path = LabData.BackupNow(folder);
                MessageBox.Show(this, "已备份并核对加密文件。副本供当前 Windows 用户恢复。", "本机数据备份");
                LabData.OpenFolder(path);
            }
        }
        catch (Exception) { developer.Report("无法操作本机数据目录。请检查权限和空间。"); }
    }

    private void ShowControl()
    {
        Show();
        WindowState = FormWindowState.Normal;
        tray.Visible = false;
        Activate();
    }

    private PrivateBindingProof SavedBinding()
    {
        using (var store = new PrivateStore(folder)) return store.State.Binding;
    }

    private void ShowMechanicalFields(bool show)
    {
        mechanicalSection.Visible = show;
    }

    private void SetConnection(string state, string detail)
    {
        if (state == "聊天对象已变化" || state == "暂停（需重新选择）" || state == "需要重新核验")
            connectionState.Text = "QQ 连接 · 需复核";
        else if (confirmedManual != null || liveManual != null) connectionState.Text = "QQ 连接 · " + ManualPrivateRoute.ModeLabel;
        else if (state == "已就绪" || state == "运行中") connectionState.Text = "QQ 连接 · 机械核验完成";
        else if (state != "暂停" && state != "正在重新连接" && state != "等待输入框" &&
            state != "等待草稿处理" && state != "网络或模型错误" && state != "已提交待确认" && state != "已停止")
            connectionState.Text = "QQ 连接 · " + state;
        bool neutral = state == "核验中" || state == "待机械核验" || state == "正在重新连接" ||
            state == "等待草稿处理" || state == "等待输入框";
        connectionState.ForeColor = neutral || connectionState.Text.Contains(ManualPrivateRoute.ModeLabel) ||
            connectionState.Text.EndsWith("机械核验完成", StringComparison.Ordinal)
            ? ForeColor : LabTheme.StatusTone(connectionState.Text);
        runStage.Text = "运行阶段 · " + state;
        runStage.Visible = connectionState.Text != "QQ 连接 · " + state;
        runStage.ForeColor = neutral ? ForeColor : LabTheme.StatusTone(state);
        status.Text = detail;
    }

    private void DisplayBinding(PrivateBindingProof proof, bool connected)
    {
        boundChat.Text = proof == null ? "已绑定会话 · 暂无" :
            (connected ? "当前聊天对象 · " : "已保存聊天对象 · ") + proof.PeerDisplay;
    }

    private void ReportConnection(QqConnectionResult result)
    {
        string state;
        switch (result.State)
        {
            case QqConnectState.Ready: state = "已就绪"; break;
            case QqConnectState.NeedsLogin: state = "需要登录"; break;
            case QqConnectState.NeedsChat: state = "需要打开目标私聊"; break;
            case QqConnectState.NeedsVerification: state = "需要核验"; break;
            case QqConnectState.ChooseWindow: state = "需要选择窗口"; break;
            case QqConnectState.Hidden: state = "QQ 在托盘隐藏"; break;
            case QqConnectState.Minimized: state = "QQ 已最小化"; break;
            case QqConnectState.Dialog: state = "QQ 有待处理提示"; break;
            case QqConnectState.Reconnecting: state = "QQ 未连通"; break;
            case QqConnectState.Draft: state = "需要处理草稿"; break;
            default: state = "未连接"; break;
        }
        SetConnection(state, result.Detail);
    }

    private async Task<PrivateBindingProof> LocateQq()
    {
        var local = fields[0].Text.Trim();
        var peer = fields[1].Text.Trim();
        if (!QqConnection.IsRunning())
        {
            await LaunchCompatibleQq();
            return null;
        }
        QqCompatibilityLaunch.ProcessInfo compatibility = null;
        Target target = null;
        connecting = true;
        SetConnection("检查中", "正在查找本机 QQ 窗口并核验原私聊…");
        fields[4].Clear();
        using (var pending = new CancellationTokenSource())
        {
            discovery = pending;
            UpdateButtons();
            try
            {
                var result = await Task.Run(() => {
                    var proof = SavedBinding();
                    if (proof != null && (proof.BotQq != local || proof.PeerQq != peer))
                        return new QqConnectionResult(QqConnectState.NeedsVerification,
                            "当前填写的双方账号与已核验记录不同。请依据 QQ 资料卡检查机器人与对端账号。",
                            new QqCandidate[0]);
                    pending.Token.ThrowIfCancellationRequested();
                    if (!QqConnection.IsRunning())
                        return new QqConnectionResult(QqConnectState.NeedsLogin,
                            "请先手动打开 QQ，然后在机器人账号中打开目标私聊后重试。", new QqCandidate[0]);
                    var found = QqConnection.Connect(proof, pending.Token.ThrowIfCancellationRequested, Log);
                    if (found.Binding != null)
                    {
                        target = QqConnection.Pinned(found.Binding);
                        compatibility = CheckSelectedQq(target);
                    }
                    if (found.Binding != null && !ReferenceEquals(proof, found.Binding))
                    {
                        using (var store = new PrivateStore(folder))
                        {
                            pending.Token.ThrowIfCancellationRequested();
                            if (store.State.Binding == null || proof.RouteStamp() != store.State.Binding.RouteStamp())
                                throw new PrivateRouteLostException("核验记录同时发生变化，请重新连接");
                            store.ReplaceBinding(found.Binding);
                            Log("route window relocated; previous unsubmitted tasks cancelled");
                        }
                    }
                    return found;
                }, pending.Token);
                pending.Token.ThrowIfCancellationRequested();
                ReportConnection(result);
                if (result.Binding != null)
                {
                    fields[4].Text = result.Binding.Window.ToString();
                    DisplayBinding(result.Binding, true);
                    ShowCompatibility(target, compatibility);
                }
                return result.Binding;
            }
            catch (OperationCanceledException) { SetConnection("未连接", "连接检查已取消。"); }
            catch (Exception ex) { SetConnection("未连接", "连接未完成。" + ModelConfigForm.DisplayError(ex)); }
            finally { discovery = null; connecting = false; Finished(); }
        }
        return null;
    }

    private async Task SelectCandidate()
    {
        connecting = true;
        selectedCandidate = null;
        using (var pending = new CancellationTokenSource())
        {
            discovery = pending;
            UpdateButtons();
            try
            {
                var list = await Task.Run(() => QqConnection.Collect(SavedBinding(), pending.Token.ThrowIfCancellationRequested, Log), pending.Token);
                if (closePending || pending.IsCancellationRequested) return;
                if (list.Length == 0) { SetConnection("未连接", "未发现可选择的 QQ 窗口。请打开并登录 QQ。"); return; }
                using (var dialog = new Form { Text = "选择机器人所在的 QQ 窗口", Width = 760, Height = 290, StartPosition = FormStartPosition.CenterParent })
                {
                    var info = new Label { Dock = DockStyle.Top, Height = 40, Padding = new Padding(8),
                        Text = "按登录显示名和当前会话选择窗口。核验时请以 QQ 资料卡上的号码为准。" };
                    var picker = new ListBox { Dock = DockStyle.Fill, HorizontalScrollbar = true };
                    picker.Items.AddRange(list);
                    var ok = new Button { Dock = DockStyle.Bottom, Text = "选择并继续核验", DialogResult = DialogResult.OK };
                    dialog.Controls.Add(picker);
                    dialog.Controls.Add(ok);
                    dialog.Controls.Add(info);
                    dialog.AcceptButton = ok;
                    if (dialog.ShowDialog(this) != DialogResult.OK || picker.SelectedIndex < 0) return;
                    selectedCandidate = list[picker.SelectedIndex];
                    fields[4].Text = selectedCandidate.Window.ToString();
                    attested.Checked = false;
                    SetConnection("需要核验", "请核对双方 QQ 资料卡，保持原私聊展开，勾选确认后点击「核验并绑定」。");
                }
            }
            catch (OperationCanceledException) { SetConnection("未连接", "窗口查找已取消。"); }
            catch (Exception ex) { SetConnection("未连接", ModelConfigForm.DisplayError(ex)); }
            finally { discovery = null; connecting = false; Finished(); }
        }
    }

    private async Task LaunchCompatibleQq(Target requestedTarget = null)
    {
        const string title = "准备 QQ 连接";
        if (connecting || enrollment != null) return;
        var activeTarget = requestedTarget ?? liveManual?.Target;
        if (activeTarget == null && liveProof != null)
        {
            try { activeTarget = QqConnection.Pinned(liveProof); }
            catch (PrivateRouteLostException) { }
        }

        connecting = true;
        using var operation = new CancellationTokenSource();
        discovery = operation;
        UpdateButtons();
        try
        {
            QqCompatibilityLaunch.ProcessInfo old = null;
            if (QqConnection.IsRunning())
            {
                var candidates = await Task.Run(() => QqConnection.Collect(null, operation.Token.ThrowIfCancellationRequested, Log,
                    includeHidden: true));
                operation.Token.ThrowIfCancellationRequested();
                var selected = activeTarget == null ? null :
                    candidates.FirstOrDefault(x => x.Target.Hwnd == activeTarget.Hwnd && x.Target.Start == activeTarget.Start);
                if (selected == null && requestedTarget != null)
                    throw new InvalidOperationException("所选 QQ 窗口已改变，请重新选择原私聊。");
                selected ??= ChooseRestartTarget(candidates);
                if (selected == null) return;
                old = await Task.Run(() => QqCompatibilityLaunch.Inspect(selected.Target, lastCompatibleLaunch, Log));
                operation.Token.ThrowIfCancellationRequested();
                if (old == null)
                    throw new InvalidOperationException("无法核对所选 QQ 进程的路径和参数，请恢复其窗口后重试。");
                ShowCompatibility(selected.Target, old);
                if (old.HasParameter == true)
                {
                    if (confirmedManual == null)
                        SetConnection("QQ 已准备", "保持目标私聊展开，再选择核验方式。");
                    return;
                }

                var draftMessage = selected.HasDraft ? "所选私聊检测到人工草稿，请先保存。\r\n" : "";
                var epoch = old.Pid + "/" + old.Started.ToUniversalTime().ToString("O");
                if (restartedQqGenerations.Contains(epoch))
                {
                    status.Text = "此 QQ 已请求过后台设置。可继续使用当前连接，或正常退出 QQ 后再点「连接 QQ」。";
                    return;
                }
                var reason = old.HasParameter == null ? "此 QQ 的后台设置无法读取。" : "此 QQ 未应用后台收发设置。";
                if (MessageBox.Show(this, draftMessage + reason + "\r\n" +
                    "如需应用设置，请先保存草稿，再从托盘正常退出电脑端 QQ。Ivy 会重新打开 QQ，登录由你完成。",
                    title, MessageBoxButtons.OKCancel, MessageBoxIcon.Information, MessageBoxDefaultButton.Button2) != DialogResult.OK)
                {
                    status.Text = "已取消重新启动。可以继续使用当前 QQ。";
                    return;
                }
                restartedQqGenerations.Add(epoch);
                if (run != null)
                {
                    run.Stop();
                    SetConnection("正在停止", "正在等待未提交任务取消与已提交记录落盘。");
                    var deadline = DateTime.UtcNow.AddSeconds(12);
                    while (run != null && DateTime.UtcNow < deadline) await Task.Delay(150, operation.Token);
                    if (run != null) throw new InvalidOperationException("回复任务仍在收尾。请等待停止后再重试。");
                }
            }

            var launch = QqCompatibilityLaunch.Find(out var original, old?.Executable);
            if (launch == null && old == null)
            {
                using var picker = new OpenFileDialog { Title = "选择腾讯 QQ 的 QQ.exe",
                    Filter = "QQ 程序 (QQ.exe)|QQ.exe", CheckFileExists = true, Multiselect = false };
                if (picker.ShowDialog(this) != DialogResult.OK) return;
                if (!QqCompatibilityLaunch.IsQq(picker.FileName))
                    throw new InvalidOperationException("请选择腾讯 QQ 安装目录中的 QQ.exe。");
                original = picker.FileName;
                launch = QqCompatibilityLaunch.Prepare(picker.FileName);
            }
            if (launch == null) throw new InvalidOperationException("找不到所选 QQ 的原启动程序。");
            Log("qq-compat-launch stage=original-entry exe=" + launch.FileName + " entry=" + original);
            if (old != null)
            {
                SetConnection("等待 QQ 正常退出", "请从系统托盘正常退出 QQ。检测到 QQ 已退出后将自动带参启动；也可点「停止」取消。");
                var deadline = DateTime.UtcNow.AddSeconds(90);
                while (QqConnection.IsRunning() && DateTime.UtcNow < deadline) await Task.Delay(250, operation.Token);
            }
            operation.Token.ThrowIfCancellationRequested();
            if (QqConnection.IsRunning())
                throw new InvalidOperationException("仍有 QQ 进程运行。请从托盘正常退出后重试，避免启动请求落到旧实例。");
            var requestedAt = DateTime.Now;
            using var process = System.Diagnostics.Process.Start(launch);
            if (process == null) throw new InvalidOperationException("启动未返回新进程。");
            int launchedPid = process.Id;
            selectedCandidate = null;
            Log("qq-compat-launch stage=request pid=" + launchedPid + " requested-feature=CalculateNativeWinOcclusion");
            var info = await Task.Run(() => QqCompatibilityLaunch.Inspect(launchedPid, Log));
            bool newProcess = info != null && info.Started >= requestedAt.AddSeconds(-1) &&
                String.Equals(info.Executable, launch.FileName, StringComparison.OrdinalIgnoreCase);
            var result = !newProcess || info.HasParameter == null ? "unknown" : info.HasParameter.Value ? "present" : "absent";
            lastCompatibleLaunch = result == "present" ? info : null;
            Log("qq-compat-launch stage=verify pid=" + launchedPid + " flag=" + result);
            operation.Token.ThrowIfCancellationRequested();
            confirmedManual = null;
            compatibilityTarget = null;
            compatibilityEvidence = null;
            prepareQq.Hide();
            boundChat.Text = "当前聊天对象 · 请重新选择";
            SetConnection("等待登录", "请在 QQ 登录并打开目标私聊，再点「连接 QQ」或选择核验方式。");
        }
        catch (OperationCanceledException) { SetConnection("已停止", "已取消兼容启动。"); }
        catch (Exception ex)
        {
            Log("qq-compat-launch stage=stop type=" + ex.GetType().Name);
            SetConnection("QQ 启动失败", ModelConfigForm.DisplayError(ex));
        }
        finally
        {
            discovery = null;
            connecting = false;
            Finished();
        }
    }

    private QqCandidate ChooseRestartTarget(QqCandidate[] candidates)
    {
        if (candidates.Length == 0)
            throw new InvalidOperationException("QQ 已运行但没有可核对的窗口。请先展开目标窗口，或从托盘正常退出后再试。");
        using var dialog = new Form { Text = "选择要正常重启的 QQ", ClientSize = new Size(660, 132),
            StartPosition = FormStartPosition.CenterParent, FormBorderStyle = FormBorderStyle.FixedDialog,
            MinimizeBox = false, MaximizeBox = false };
        using var choices = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 620 };
        foreach (var candidate in candidates) choices.Items.Add(candidate + " ｜ PID " + candidate.Target.Pid);
        using var confirm = new Button { Text = "继续", DialogResult = DialogResult.OK, Enabled = false };
        using var cancel = new Button { Text = "取消", DialogResult = DialogResult.Cancel };
        choices.SelectedIndexChanged += (s, e) => confirm.Enabled = choices.SelectedIndex >= 0;
        dialog.AcceptButton = confirm;
        dialog.CancelButton = cancel;
        dialog.Controls.Add(new FlowLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(12), Controls = { choices, confirm, cancel } });
        return dialog.ShowDialog(this) == DialogResult.OK && choices.SelectedIndex >= 0 ? candidates[choices.SelectedIndex] : null;
    }

    private void ShowCompatibility(Target target, QqCompatibilityLaunch.ProcessInfo info)
    {
        var launched = lastCompatibleLaunch;
        bool replacedWithoutParameter = info?.HasParameter == false && launched != null &&
            info.ParentPid == launched.Pid && info.Started >= launched.Started && info.Started - launched.Started < TimeSpan.FromMinutes(5);
        compatibilityTarget = target;
        compatibilityEvidence = info;
        prepareQq.Visible = !allowDefaultQq && QqCompatibilityLaunch.Evaluate(info, false) != QqCompatibilityLaunch.Readiness.Ready;
        Log("qq-compat-connection pid=" + target.Pid + " hwnd=" + target.Hwnd +
            " stage=selected-instance flag=" + (info?.HasParameter switch { true => "present", false => "absent", _ => "unknown" }) +
            " result=" + (replacedWithoutParameter ? "relaunched-without-parameter" : "window-verified") +
            " mode=" + (allowDefaultQq ? "fallback" : "prepared"));
    }

    private string DescribeConnectionForDeveloper()
    {
        if (compatibilityTarget == null) return "尚无已核对的 QQ 窗口。";
        var setting = compatibilityEvidence?.HasParameter switch {
            true => "已检测到",
            false => "未检测到",
            _ => "暂无法读取"
        };
        return boundChat.Text + Environment.NewLine +
            "窗口句柄 · " + compatibilityTarget.Hwnd + "    PID · " + compatibilityTarget.Pid + Environment.NewLine +
            "启动时间 · " + compatibilityTarget.Start.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss") + Environment.NewLine +
            "程序 · " + (compatibilityEvidence?.Executable ?? "未能读取") + Environment.NewLine +
            "--disable-features=CalculateNativeWinOcclusion · " + setting;
    }

    private QqCompatibilityLaunch.ProcessInfo CheckSelectedQq(Target target)
    {
        if (!target.SameWindow()) throw new PrivateRouteLostException(ManualPrivateRoute.InvalidWindow);
        var evidence = QqCompatibilityLaunch.Inspect(target, lastCompatibleLaunch, Log);
        if (!target.SameWindow()) throw new PrivateRouteLostException(ManualPrivateRoute.InvalidWindow);
        return evidence;
    }

    private async Task StartManualConnection(bool chooseAgain = false)
    {
        if (run != null || connecting || enrollment != null) return;
        if (!QqConnection.IsRunning())
        {
            Log("qq-connect stage=window-discovery result=qq-not-running");
            await LaunchCompatibleQq();
            return;
        }
        var previous = confirmedManual;
        var recheck = previous != null && !chooseAgain;
        var stage = recheck ? "manual-recheck" : "window-discovery";
        connecting = true;
        using var cancel = new CancellationTokenSource();
        discovery = cancel;
        UpdateButtons();
        try
        {
            ManualPrivateRoute choice;
            QqCompatibilityLaunch.ProcessInfo compatibility;
            if (recheck)
            {
                if (!previous.Target.SameWindow())
                {
                    ForgetManualConnection();
                    throw new PrivateRouteLostException(ManualPrivateRoute.InvalidWindow);
                }
                compatibility = await Task.Run(() => CheckSelectedQq(previous.Target), cancel.Token);
                var current = await Task.Run(() => ManualPrivateRoute.Capture(previous.Target, Log), cancel.Token);
                if (current.Conversation.Name != previous.Conversation.Name)
                {
                    ForgetManualConnection();
                    throw new PrivateRouteLostException("右侧聊天对象已变化。请打开原私聊，或重新选择要连接的聊天对象。");
                }
                previous.Conversation.RequireSame(current.Conversation, Log, () =>
                    VerifiedChatContinuity.HasDirectionalTailOverlap(previous.InitialRows, current.InitialRows));
                choice = previous;
            }
            else
            {
                var list = await Task.Run(() => QqConnection.Collect(null, cancel.Token.ThrowIfCancellationRequested, Log), cancel.Token);
                cancel.Token.ThrowIfCancellationRequested();
                Log("qq-connect stage=window-discovery result=" + (list.Length == 0 ? "no-candidate" : "candidates") + " rows=" + list.Length);
                if (list.Length == 0)
                {
                    SetConnection("未找到 QQ 窗口", "请从托盘展开 QQ 并进入目标私聊，再点击「连接 QQ」。");
                    return;
                }
                using var dialog = new ManualConnectDialog(list.Select(item => item.ToString()).ToArray());
                if (dialog.ShowDialog(this) != DialogResult.OK || dialog.WindowIndex < 0)
                {
                    Log("qq-connect stage=window-selection result=cancelled");
                    return;
                }
                var selected = list[dialog.WindowIndex];
                Log("qq-connect stage=window-selection result=user-confirmed pid=" + selected.Target.Pid +
                    " hwnd=" + selected.Window);
                stage = "compatibility";
                compatibility = await Task.Run(() => CheckSelectedQq(selected.Target), cancel.Token);
                stage = "manual-capture";
                choice = await Task.Run(() => ManualPrivateRoute.Capture(selected.Target, Log), cancel.Token);
                if (selected.Chat != null && selected.Chat != choice.Conversation.Name)
                    throw new PrivateRouteLostException("确认后检测到聊天对象变化，请重新手工核验。");
            }

            cancel.Token.ThrowIfCancellationRequested();
            if (closePending || IsDisposed) return;
            if (!choice.Target.SameWindow())
                throw new PrivateRouteLostException(ManualPrivateRoute.InvalidWindow);
            confirmedManual = choice;
            manualModeSelected = true;
            ShowMechanicalFields(false);
            boundChat.Text = "当前聊天对象 · " + choice.Conversation.Name;
            if (!recheck) RefreshManualDelivery(choice);
            ShowCompatibility(choice.Target, compatibility);
            Log("qq-connect stage=manual-bind result=" + (recheck ? "preserved" : "connected") + " pid=" + choice.Target.Pid);
            SetConnection("已就绪", "已连接用户确认的私聊。点击「开始回复」后等待新消息。");
        }
        catch (OperationCanceledException) { Log("qq-connect stage=" + stage + " result=cancelled"); }
        catch (Exception ex)
        {
            Log("qq-connect stage=" + stage + " result=failed type=" + ex.GetType().Name + " hr=0x" + ex.HResult.ToString("X8"));
            var detail = ex is QqCaptureUnavailableException
                ? "暂时无法读取当前私聊。请展开 QQ、处理弹窗并确认右侧已打开目标聊天。"
                : ModelConfigForm.DisplayError(ex);
            if (confirmedManual != null) status.Text = "本次未能复核或切换，保留原连接。 " + detail;
            else SetConnection("等待复核私聊", detail);
        }
        finally { discovery = null; connecting = false; Finished(); }
    }

    private void ForgetManualConnection()
    {
        confirmedManual = null;
        boundChat.Text = "当前聊天对象 · 待手工核验";
        deliveryState.Text = "最近发送 · 暂无";
        compatibilityTarget = null;
        compatibilityEvidence = null;
        prepareQq.Hide();
    }

    private async Task ArrangeQq(string command)
    {
        if (command == "show") pictureCover.Close();
        if (command == "show" && (liveManual ?? confirmedManual) is ManualPrivateRoute manual)
        {
            try { QqPlacement.Show(manual.Target); }
            catch (Exception ex) { coverStatus.Text = ModelConfigForm.DisplayError(ex); }
            return;
        }
        if (run != null)
        {
            if (command == "show")
            {
                try { QqPlacement.Show(liveManual == null ? QqConnection.Pinned(liveProof) : liveManual.Target); }
                catch (Exception ex) { coverStatus.Text = ModelConfigForm.DisplayError(ex); }
            }
            else if (command == "restore")
            {
                restoreAfterStop = true;
                RequestStop();
            }
            return;
        }
        if (connecting || enrollment != null) return;
        connecting = true;
        UpdateButtons();
        try
        {
            var proof = SavedBinding();
            var result = await Task.Run(() => {
                if (command == "restore" && !placement.Restore()) return "没有待恢复的摆放记录。";
                if (command == "show") QqPlacement.Show(QqConnection.Pinned(proof));
                if (command == "side")
                {
                    QqConnection.VerifyUnique(proof, () => { }, Log);
                    placement.Side(QqConnection.Pinned(proof));
                }
                Log("layout " + command + " applied; running=no");
                try { QqConnection.VerifyUnique(proof, () => { }, Log); }
                catch
                {
                    if (command == "side") placement.Restore();
                    throw;
                }
                return "窗口已整理，原绑定复核通过。";
            });
            status.Text = result;
        }
        catch (Exception ex) { status.Text = "窗口检查未通过 · " + ModelConfigForm.DisplayError(ex); }
        finally { connecting = false; Finished(); }
    }

    private async Task ShowPictureCover()
    {
        try
        {
            var manual = liveManual ?? confirmedManual;
            if (manual != null)
            {
                ManualPrivateRoute.RequireWindow(manual.Target);
                pictureCover.Show(manual.Target);
                return;
            }
            var proof = run != null ? liveProof : await LocateQq();
            if (proof != null && !IsDisposed && !closePending) pictureCover.Show(QqConnection.Pinned(proof));
        }
        catch (Exception ex) { coverStatus.Text = "遮罩未打开 · " + ModelConfigForm.DisplayError(ex); }
    }

    private async Task TogglePictureCover()
    {
        if (coverTransition) return;
        if (pictureCover.IsOpen) { pictureCover.Close(); return; }
        coverTransition = true;
        UpdateButtons();
        try { await ShowPictureCover(); }
        finally
        {
            coverTransition = false;
            RefreshCoverToggle();
            if (!IsDisposed) UpdateButtons();
        }
    }

    private void RefreshCoverToggle()
    {
        showCover.Text = trayCover.Text = pictureCover.IsOpen ? "关闭遮罩" : "显示遮罩";
    }

    private void ChoosePicture()
    {
        using (var picker = new OpenFileDialog { Title = "选择遮罩图片", Filter = "图片|*.png;*.jpg;*.jpeg;*.bmp;*.gif|所有文件|*.*" })
            if (picker.ShowDialog(this) == DialogResult.OK) ChangePicture(() => pictureCover.UseCustom(picker.FileName));
    }

    private void ChangePicture(Action change)
    {
        try { change(); }
        catch (Exception) { coverStatus.Text = "图片无法读取或保存，保留原遮罩设置。"; }
    }

    private string Summary(PrivateStore store, string head, bool manual = false)
    {
        var events = store.State.Events;
        var pending = events.FirstOrDefault(PrivateStore.IsPending);
        ShowDeliveryState(events);
        capture.Ledger("observed=" + events.Length + " local=" + events.Count(x => x.Phase == PrivatePhase.LocalConfirmed) +
            " pending=" + events.Count(PrivateStore.IsPending) + " failed=" + events.Count(x => x.Phase == PrivatePhase.Failed) +
            " cancelled=" + events.Count(x => x.Phase == PrivatePhase.Cancelled));
        return head +
            (pending == null ? "" : manual ?
            Environment.NewLine + "此私聊仍有提交待确认，程序会保留记录。可在开发者模式的「消息与发送」中处理。" :
            Environment.NewLine + "仍有提交待确认。请到开发者模式的「消息与发送」核查，程序会保留原记录。");
    }

    private void RefreshManualDelivery(ManualPrivateRoute route)
    {
        var journal = route.JournalFolder(folder);
        if (!File.Exists(Path.Combine(journal, "private-state.dpapi")))
        {
            deliveryState.Text = "最近发送 · 暂无";
            return;
        }
        try { using var store = new PrivateStore(journal); ShowDeliveryState(store.State.Events); }
        catch (Exception) { deliveryState.Text = "最近发送 · 暂无法读取记录"; }
    }

    private void ShowDeliveryState(PrivateEvent[] events)
    {
        var last = events.LastOrDefault(item => item.PeerConfirmedUtc != null ||
            item.Phase == PrivatePhase.LocalConfirmed || item.Phase == PrivatePhase.Failed);
        var message = events.Any(PrivateStore.IsPending) ? "已提交，结果待确认" :
            last == null ? "暂无" : !String.IsNullOrEmpty(last.PeerConfirmedUtc) ? "已登记人工收件" :
            last.Phase == PrivatePhase.LocalConfirmed ? "已确认本地出站" : "回复未完成";
        void Paint()
        {
            if (IsDisposed) return;
            deliveryState.Text = "最近发送 · " + message;
            deliveryState.ForeColor = LabTheme.StatusTone(message);
        }
        if (InvokeRequired) BeginInvoke((Action)Paint);
        else Paint();
    }

    private static string ReceiptDescription(string chat, PrivateEvent item)
    {
        var time = item.Submission == null ? item.LegacySubmittedUtc : item.Submission.IntentUtc;
        DateTimeOffset stamp;
        var moment = DateTimeOffset.TryParse(time ?? item.ObservedUtc, out stamp) ? stamp.ToLocalTime().ToString("MM-dd HH:mm:ss") : "时间不详";
        return chat + " · " + moment + " · " + item.LocalId;
    }

    private void ReadLegacySubmissionTime(PrivateEvent item)
    {
        if (item == null || item.Submission != null || !String.IsNullOrEmpty(item.LegacySubmittedUtc)) return;
        try
        {
            var logPath = Path.Combine(folder, "app.log");
            if (!File.Exists(logPath)) return;
            var needle = "timing id=" + item.LocalId + " stage=submit ";
            var proof = File.ReadLines(logPath).Where(line => line.Contains(needle)).Take(2).ToArray();
            DateTimeOffset timestamp;
            if (proof.Length == 1 && DateTimeOffset.TryParse(proof[0].Split(' ')[0], out timestamp))
                item.LegacySubmittedUtc = timestamp.ToString("O");
        }
        catch (IOException) { }
    }

    private async Task CheckPendingReceipt()
    {
        if (run != null || connecting || enrollment != null || !developer.IsUnlocked) return;
        var manual = confirmedManual;
        var journal = manual?.JournalFolder(folder) ?? folder;
        connecting = true;
        using (var cancel = new CancellationTokenSource())
        {
            discovery = cancel;
            UpdateButtons();
            try
            {
                SetConnection("只读核查", "正在核验原私聊和待确认任务…");
                developer.Report("正在核查原私聊的本地出站记录…");
                var message = await Task.Run(() => {
                    using (var store = new PrivateStore(journal))
                    {
                        var item = store.State.Events.FirstOrDefault(PrivateStore.IsPending);
                        if (item == null) return Summary(store, "当前账本没有待确认的任务。", manual != null);
                        ReadLegacySubmissionTime(item);
                        var proof = store.State.Binding;
                        if (manual != null && item.BindingVersion != manual.Stamp)
                            return Summary(store, "请连接原手工核验私聊后再核查。", true);
                        if (manual == null)
                        {
                            if (proof == null || proof.PeerQq != item.PeerQq || proof.BotQq != item.BotQq)
                                return Summary(store, "请恢复任务的原账号和原私聊，再核查。");
                            var result = QqConnection.Resolve(proof, QqConnection.Collect(proof, cancel.Token.ThrowIfCancellationRequested, Log), true);
                            if (result.Binding == null) return Summary(store, result.Detail);
                            proof = result.Binding;
                        }
                        using (var wire = manual == null
                            ? new QqPrivateTransport(proof, cancel.Token.ThrowIfCancellationRequested, Log, true)
                            : new QqPrivateTransport(manual, cancel.Token.ThrowIfCancellationRequested, Log))
                        {
                            string reason;
                            if (!ReceiptReview.Find(store, wire, item, cancel.Token, 14000,
                                _ => { }, out reason, manual?.Stamp)) return Summary(store, reason, manual != null);
                            cancel.Token.ThrowIfCancellationRequested();
                            store.ConfirmLocal(item, reason);
                            Log("local-id=" + item.LocalId + " phase=LocalConfirmed source=read-only-recheck detail=" + reason);
                            return Summary(store, "已核查到本地新出站气泡。可重新连接后点击「开始回复」。", manual != null);
                        }
                    }
                }, cancel.Token);
                SetConnection("已完成核查", message);
                developer.Report(message);
            }
            catch (OperationCanceledException) { status.Text = "已取消核查，原任务已保留。"; developer.Report(status.Text); }
            catch (Exception ex) { status.Text = "核查暂停 · " + ModelConfigForm.DisplayError(ex); developer.Report(status.Text); }
            finally { discovery = null; connecting = false; Finished(); }
        }
    }

    private void ConfirmPeerReceipt()
    {
        if (run != null || connecting || enrollment != null || !developer.IsUnlocked) return;
        try
        {
            var manual = confirmedManual;
            var items = PendingReceipts(folder, null);
            if (manual != null) items = items.Concat(PendingReceipts(manual.JournalFolder(folder), manual)).ToArray();
            if (items.Length == 0)
            {
                developer.Report("没有可登记的待确认任务。手工核验任务需要先连接原私聊。");
                return;
            }
            using var dialog = new ReceiptChoiceDialog(items);
            if (dialog.ShowDialog(this) != DialogResult.OK || dialog.Chosen == null) return;
            var chosen = dialog.Chosen;
            using (var store = new PrivateStore(chosen.Journal))
            {
                var item = store.State.Events.Single(row => row.LocalId == chosen.Id);
                if (item.BindingVersion != chosen.BindingVersion || (store.State.Binding?.RouteStamp()) != chosen.ProofStamp)
                    throw new InvalidOperationException("任务的会话记录已经变化，请重新选择。");
                ReadLegacySubmissionTime(item);
                store.ConfirmPeer(item, chosen.ManualRoute);
                Log("local-id=" + item.LocalId + " receipt=peer-confirmed source=" + item.PeerReceiptSource);
                status.Text = Summary(store, "已登记人工收件。", chosen.ManualRoute != null);
                developer.Report("已登记选中的一条人工收件记录。");
            }
        }
        catch (Exception ex) { developer.Report("收件登记未完成 · " + ModelConfigForm.DisplayError(ex)); }
    }

    private ReceiptChoice[] PendingReceipts(string journal, ManualPrivateRoute manual)
    {
        if (!File.Exists(Path.Combine(journal, "private-state.dpapi"))) return Array.Empty<ReceiptChoice>();
        using var store = new PrivateStore(journal);
        var proof = store.State.Binding;
        if (manual == null && proof == null) return Array.Empty<ReceiptChoice>();
        string[] secrets = null;
        try
        {
            secrets = ModelCatalogFile.Load(folder).Profiles
                .SelectMany(profile => new[] { profile.Settings.ApiKey, profile.Settings.ProxyPassword })
                .Where(value => !String.IsNullOrEmpty(value)).Distinct().OrderByDescending(value => value.Length).ToArray();
        }
        catch (Exception) { }
        return store.State.Events.Where(item => PrivateStore.IsPending(item) && !String.IsNullOrEmpty(item.Reply) &&
            (manual != null ? item.BindingVersion == manual.Stamp : item.BotQq == proof.BotQq && item.PeerQq == proof.PeerQq))
            .Select(item => {
                ReadLegacySubmissionTime(item);
                var preview = item.Reply.Trim().Replace('\r', ' ').Replace('\n', ' ');
                if (secrets == null) preview = "配置无法读取，摘要已隐藏";
                else foreach (var secret in secrets) preview = preview.Replace(secret, "••••");
                if (preview.Length > 160) preview = preview.Substring(0, 160) + "…";
                return new ReceiptChoice(journal, item.LocalId, item.BindingVersion, proof?.RouteStamp(),
                    manual?.Stamp, ReceiptDescription(manual?.Conversation.Name ?? proof.PeerDisplay, item), preview);
            }).ToArray();
    }
    private void RefreshModelSummary()
    {
        try
        {
            var current = ModelCatalogFile.Load(folder).Active;
            modelSummary.Text = current == null ? "尚未选择当前模型配置。" :
                current.Name + " · " + (ModelCapabilities.Preset(current.Settings.Provider) == null ? current.Settings.Provider :
                    ModelCapabilities.Preset(current.Settings.Provider).Label) + " · " + current.Settings.Model +
                "\r\n思考 " + ModelCapabilities.DescribeThinking(current.Settings) + " · " + current.Availability() +
                (String.IsNullOrEmpty(current.Settings.ApiKey) ? " · 无密钥" : " · 密钥 ••••••••");
            if (runningModel) modelSummary.Text += "\r\n当前配置对下一次模型请求生效。";
            roleSummary.Text = current == null ? "尚未选择当前配置。" :
                current.Name + " · " + (current.Settings.UsesIce(IceAccess.IsUnlocked(folder)) ? "冰上模式" : "自定义模式") +
                " · 近期上下文 " + ModelReplyContext.DisplayTurns(current.Settings.ContextTurns);
        }
        catch (Exception)
        {
            modelSummary.Text = "模型配置无法解密或读取。请检查「模型与密钥」。";
            roleSummary.Text = "角色配置暂不可读。";
        }
    }

    private void ChangeModelContext(PrivateModelProfile profile, bool newThread)
    {
        if (run != null || enrollment != null || connecting)
            throw new InvalidOperationException("请先停止回复或核验。");
        if (manualModeSelected && confirmedManual == null)
            throw new InvalidOperationException("请先选择要处理上下文的 QQ 私聊。");
        using var store = new PrivateStore(confirmedManual?.JournalFolder(folder) ?? folder);
        var scope = RolePrompt.ScopeFor(profile, IceAccess.IsUnlocked(folder));
        if (newThread) store.NewModelContext(scope);
        else store.ClearModelContext(store.CurrentContextKey(scope));
    }

    private string DescribeMemoryForDeveloper() => lastModelContext == null ? "暂无模型请求。" :
        "本次发送 " + lastModelContext.SentTurns + " 轮 · 预算省略 " + lastModelContext.BudgetOmitted + " 轮\r\n" +
        lastModelContext.Memory;

    private void UpdateModelContextReport(ModelContextReport report)
    {
        if (IsDisposed || !IsHandleCreated) return;
        BeginInvoke(new Action(() => {
            lastModelContext = report;
            roleBudgetNotice.Text = (report.BudgetOmitted > 0 ? "部分早期对话未带入。本地记录已保留。 " : "") +
                (report.MemoryTrimmed ? "请求空间有限，部分记忆未带入。 " : "");
            roleBudgetNotice.Visible = roleBudgetNotice.Text.Length > 0;
            developer.RefreshSnapshot();
        }));
    }
    private void UpdateButtons()
    {
        var idle = run == null && enrollment == null && !connecting;
        mechanical.Enabled = bind.Enabled = start.Enabled = attested.Enabled = mode.Enabled = idle;
        configure.Enabled = !connecting && enrollment == null;
        roleSettings.Enabled = configure.Enabled;
        foreach (var field in fields) field.Enabled = idle;
        connectQq.Enabled = prepareQq.Enabled = idle;
        findQq.Enabled = manualConnect.Enabled = pickQq.Enabled = sideQq.Enabled = idle;
        recheckReceipt.Enabled = markPeerReceipt.Enabled = idle;
        showQq.Enabled = restoreQq.Enabled = !connecting && enrollment == null;
        showCover.Enabled = trayCover.Enabled = showQq.Enabled && !coverTransition;
        pause.Enabled = run != null && !run.Token.IsCancellationRequested;
        stop.Enabled = !idle;
    }
    private void RequestStop()
    {
        if (enrollment != null)
        {
            regenerateEnrollment = false;
            bindPrompt.End();
            enrollment.Cancel();
        }
        if (discovery != null) discovery.Cancel();
        if (run != null) run.Stop();
        SetConnection("正在停止", "正在停止。未提交的回复将取消，已提交的回复继续保留核查记录。");
        UpdateButtons();
    }
    private void Report(string text, string state = null)
    {
        if (IsHandleCreated && !IsDisposed) BeginInvoke(new Action(() => {
            if (run != null && !run.Token.IsCancellationRequested || enrollment != null)
            {
                if (state != null) SetConnection(state, text);
                else
                {
                    if (text.StartsWith("正在请求模型", StringComparison.Ordinal)) runStage.Text = "运行阶段 · 请求模型中";
                    else if (text.StartsWith("已提交", StringComparison.Ordinal)) runStage.Text = "运行阶段 · 发送待确认";
                    else if (text.StartsWith("准备", StringComparison.Ordinal)) runStage.Text = "运行阶段 · 发送前复核";
                    if (run != null && run.Paused) runStage.Text = "运行阶段 · 暂停";
                    var taskSuffix = text.IndexOf(" · ", StringComparison.Ordinal);
                    status.Text = taskSuffix >= 0 ? text.Substring(0, taskSuffix) : text;
                }
                if (run != null && run.Paused) pause.Text = "恢复";
            }
        }));
    }
    private void Log(string text)
    {
        capture.Observe(text);
        Directory.CreateDirectory(folder);
        lock (logGate)
            File.AppendAllText(Path.Combine(folder, "app.log"), PrivateStore.Stamp() + " " + text + Environment.NewLine);
    }
    private void Finished() { UpdateButtons(); if (closePending) Close(); }

    private async Task Enroll()
    {
        var a = fields.Select(x => x.Text.Trim()).ToArray();
        var chosen = selectedCandidate;
        if (!QqConnection.IsRunning()) { await LaunchCompatibleQq(); return; }
        if (!attested.Checked)
        {
            SetConnection("需要核验", "请核对两张 QQ 资料卡，再勾选确认。无需输入窗口句柄。");
            return;
        }
        do
        {
            regenerateEnrollment = false;
            using (var pending = new CancellationTokenSource())
            {
                enrollment = pending;
                SetConnection("核验中", "正在检查账号、窗口及会话，并建立本轮消息基线…");
                UpdateButtons();
                bool issued = false;
                try
                {
                    var verified = await Task.Run(() => {
                        QqPrivateTransport.CheckNumbers(a[0], a[1]);
                        using (var store = new PrivateStore(folder))
                        {
                            var prior = store.State.Binding;
                            if (prior != null && (prior.BotQq != a[0] || prior.PeerQq != a[1]))
                                throw new PrivateRouteLostException("此状态目录只允许原核验账号对");
                            var candidates = QqConnection.Collect(prior, pending.Token.ThrowIfCancellationRequested, Log)
                                .Where(candidate => candidate.CanVerify(a[2], a[3]) && (chosen == null || candidate.Epoch == chosen.Epoch)).ToArray();
                            if (candidates.Length != 1)
                                throw new PrivateRouteLostException(candidates.Length > 1 ?
                                    "请先使用「选择 QQ 窗口」，确认登录显示名与目标私聊" :
                                    "没有找到符合资料卡核对条件且草稿为空的窗口，请打开自动回复账号的原私聊");

                            var previousStamp = prior == null ? null : prior.RouteStamp();
                            var next = QqPrivateTransport.EnrollNumeric(candidates[0].Window, a[0], a[1], a[2], a[3], store,
                                pending.Token, Log, challenge => PostEnrollment(pending, () => {
                                    issued = true;
                                    bindPrompt.ShowCode(challenge, a[2], a[0], a[3], a[1]);
                                    dashboardScroll.ScrollControlIntoView(bindPrompt);
                                    status.Text = "等待来自当前私聊的新验证码。";
                                }), failures => PostEnrollment(pending, () => bindPrompt.RecordFailure(failures)));
                            return Tuple.Create(next, previousStamp);
                        }
                    });
                    pending.Token.ThrowIfCancellationRequested();
                    using (var store = new PrivateStore(folder))
                    {
                        var prior = store.State.Binding;
                        if ((prior == null ? null : prior.RouteStamp()) != verified.Item2)
                            throw new PrivateRouteLostException("核验记录同时发生变化，请重新核验");
                        store.ReplaceBinding(verified.Item1);
                    }
                    Log("numeric enrollment complete");
                    selectedCandidate = null;
                    fields[4].Text = verified.Item1.Window.ToString();
                    DisplayBinding(verified.Item1, true);
                    bindPrompt.End();
                    SetConnection("已就绪", "机械核验完成。点击「开始回复」后开始监听新消息。");
                }
                catch (OperationCanceledException)
                {
                    if (!regenerateEnrollment) { bindPrompt.End(); SetConnection("需要核验", "已取消本次核验。"); }
                }
                catch (Exception ex)
                {
                    bindPrompt.End(issued ? "请点击「重新生成」以重试。" : null);
                    SetConnection("需要核验", "核验暂停。" + ModelConfigForm.DisplayError(ex));
                }
                finally { enrollment = null; }
            }
        } while (regenerateEnrollment && !closePending);
        Finished();
    }

    private void PostEnrollment(CancellationTokenSource attempt, Action update)
    {
        BeginInvoke(new Action(() => {
            if (ReferenceEquals(enrollment, attempt) && !attempt.IsCancellationRequested) update();
        }));
    }

    private async Task StartCore()
    {
        var manual = confirmedManual;
        if (manualModeSelected && manual == null)
        {
            SetConnection("暂停（需重新选择）", "请通过「手工核验（用户确认）」重新选定私聊。");
            return;
        }
        var useModel = mode.SelectedIndex == 1;
        if (useModel)
        {
            try
            {
                var selected = ModelCatalogFile.Load(folder).Active;
                if (selected == null) throw new ModelReplyException("profile", "请先在「模型与密钥」中设为当前配置");
                selected.Settings.Validate();
            }
            catch (Exception ex) { SetConnection("模型配置待检查", ModelConfigForm.DisplayError(ex)); return; }
        }
        var connected = manual == null ? await LocateQq() : null;
        if ((connected == null && manual == null) || closePending || IsDisposed) return;
        Target target = null;
        QqCompatibilityLaunch.ProcessInfo launchInfo = null;
        using (var pending = new CancellationTokenSource())
        {
            discovery = pending;
            connecting = true;
            UpdateButtons();
            try
            {
                target = manual?.Target ?? QqConnection.Pinned(connected);
                launchInfo = await Task.Run(() => CheckSelectedQq(target), pending.Token);
                pending.Token.ThrowIfCancellationRequested();
            }
            catch (OperationCanceledException) { SetConnection("已停止", "已取消启动回复。"); return; }
            catch (Exception ex) { SetConnection("暂停（需重新选择）", ModelConfigForm.DisplayError(ex)); return; }
            finally { discovery = null; connecting = false; Finished(); }
        }
        if (closePending || IsDisposed) return;
         using (var active = new PrivateRunControl())
        {
            liveProof = connected;
            liveManual = manual;
            run = active;
            runningModel = useModel;
            RefreshModelSummary();
            pause.Text = "暂停";
            SetConnection("已就绪", "正在重新建立消息基线…");
            UpdateButtons();
            try
            {
                using var locator = new RetainedRendererLocator(target);
                active.Token.ThrowIfCancellationRequested();
                ShowCompatibility(target, launchInfo);
                var ending = await Task.Run(() => Watch(connected, manual, useModel, active, locator));
                if (manual != null && (ending.Item1 == "暂停（需重新选择）" || ending.Item1 == "聊天对象已变化"))
                {
                    confirmedManual = null;
                    boundChat.Text = "当前聊天对象 · 待手工核验";
                }
                SetConnection(ending.Item1, ending.Item2);
            }
            catch (OperationCanceledException)
            {
                SetConnection("已停止", "点击「开始回复」可复核当前私聊后继续。");
            }
            catch (PrivateRouteLostException ex) when (manual != null)
            {
                confirmedManual = null;
                boundChat.Text = "当前聊天对象 · 待手工核验";
                SetConnection("暂停（需重新选择）", ex.Message);
            }
            catch (QqCaptureUnavailableException)
            {
                SetConnection("正在重新连接", "暂时无法读取 QQ。请确认原私聊已展开，再点「开始回复」。");
            }
            catch (Exception ex) { SetConnection("未连接", "启动已停止。" + ModelConfigForm.DisplayError(ex)); }
            finally
            {
                run = null;
                liveProof = null;
                liveManual = null;
                runningModel = false;
                RefreshModelSummary();
                Finished();
            }
        }
        if (restoreAfterStop)
        {
            restoreAfterStop = false;
            if (manual == null && !closePending && !IsDisposed) await ArrangeQq("restore");
        }
    }
    private Tuple<string, string> Watch(PrivateBindingProof connected, ManualPrivateRoute manual, bool useModel,
        PrivateRunControl active, RetainedRendererLocator locator)
    {
        using (var store = new PrivateStore(manual == null ? folder : manual.JournalFolder(folder)))
        {
            var proof = store.State.Binding;
            if (manual == null && (proof == null || proof.RouteStamp() != connected.RouteStamp()))
                throw new PrivateRouteLostException("连接后核验记录已变更，请重新连接原私聊");
            Func<string, string> summary = head => Summary(store, head, manual != null);
            using (var transport = manual == null ? new QqPrivateTransport(proof, active.Token.ThrowIfCancellationRequested, Log, capture: capture, rendererLocator: locator) :
                new QqPrivateTransport(manual, active.Token.ThrowIfCancellationRequested, Log, capture, locator))
            {
                IPrivateReplyProvider reply = useModel
                    ? new ConfiguredPrivateReply(() => ModelCatalogFile.Load(folder).Active, store, Log,
                        iceUnlocked: () => IceAccess.IsUnlocked(folder), report: UpdateModelContextReport)
                    : new FixedPrivateReply(item => "已收到，谢谢。");
                var core = new PrivateReplyCore(store, transport, reply, active, acceptIncoming, Log,
                    progress: text => Report(text), manualRoute: manual?.Stamp);
                core.Start(proof?.BotQq, proof?.PeerQq);
                if (core.RecoveryBlocked) return Tuple.Create("已提交待确认", summary("回复已提交，结果待确认。"));
                Log("qq-connect stage=receive-baseline result=waiting");
                Report(summary("正在等待消息"), "运行中");
                int captureRetries = 0, editorRetries = 0;
                try
                {
                    while (!active.Token.WaitHandle.WaitOne(400))
                    {
                        if (active.Paused) { captureRetries = editorRetries = 0; continue; }
                        try
                        {
                            core.Tick();
                            captureRetries = editorRetries = 0;
                            if (!active.Paused) Report(summary("正在等待消息"), "运行中");
                        }
                        catch (OperationCanceledException) { throw; }
                        catch (QqCaptureUnavailableException)
                        {
                            if (++captureRetries == 1)
                                Report("聊天页面正在刷新，正在重新连接。", "正在重新连接");
                            if (captureRetries >= 6)
                            {
                                active.Pause();
                                Report("暂时无法读取原私聊。请确认窗口仍展开，然后点击「恢复」。", "暂停");
                            }
                            if (active.Token.WaitHandle.WaitOne(800)) break;
                        }
                        catch (QqEditorUnavailableException ex)
                        {
                            bool draft = ex.Message == "qq-draft-present";
                            if (++editorRetries >= (draft ? 24 : 6))
                            {
                                active.Pause();
                                Report(draft ? "请处理未发送内容，再点击「恢复」。" :
                                    "暂时无法使用输入框。请确认原私聊已展开，再点击「恢复」。", "暂停");
                            }
                            else if (editorRetries == 1)
                                Report(draft ? "输入框有未发送内容，等待处理。" : "聊天页面正在刷新，等待输入框可用。",
                                    draft ? "等待草稿处理" : "等待输入框");
                            if (active.Token.WaitHandle.WaitOne(2000)) break;
                        }
                        catch (Exception ex)
                        {
                            var reason = ModelConfigForm.DisplayError(ex);
                            Log("halt " + reason);
                            if (core.RecoveryBlocked) return Tuple.Create("已提交待确认", summary("回复已提交，结果待确认。"));
                            if (core.BindingInvalidated)
                            {
                                BeginInvoke(new Action(() => pictureCover.Close()));
                                if (reason.StartsWith("聊天对象已变化", StringComparison.Ordinal))
                                    return Tuple.Create("聊天对象已变化", summary(reason));
                                return manual == null ? Tuple.Create("需要重新核验", summary("旧绑定的未提交任务已取消 · " + reason)) :
                                    Tuple.Create("暂停（需重新选择）", summary(reason + " 未提交任务已取消。"));
                            }
                            active.Pause();
                            Report(summary("已暂停 · " + reason), ex is ModelReplyException ? "网络或模型错误" : "暂停");
                        }
                    }
                }
                catch (OperationCanceledException) { }
                finally { core.StopUnsubmitted(); }
                return Tuple.Create("已停止", summary("已停止"));
            }
        }
    }
}
