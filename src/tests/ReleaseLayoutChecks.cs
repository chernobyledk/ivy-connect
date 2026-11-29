using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows.Forms;

internal static class ReleaseLayoutChecks
{
    [DllImport("user32.dll")]
    private static extern bool PrintWindow(IntPtr hwnd, IntPtr dc, uint flags);

    [STAThread]
    private static int Main(string[] args)
    {
        try
        {
#if NET10_0_OR_GREATER
            Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
#else
            Native.SetProcessDpiAwarenessContext(new IntPtr(-4));
#endif
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            var output = Path.GetFullPath(args[0]);
            Directory.CreateDirectory(output);
            if (args.Length == 2 && args[1] == "mask-window")
            {
                CheckCoverWindow(output);
                return 0;
            }
            CheckDefaultProfile(Path.Combine(output, "profiles"));
            CheckExplicitReceipt(Path.Combine(output, "receipt-choice"));
            var fixture = Path.Combine(output, "visual-fixture-" + Guid.NewGuid().ToString("N"), "profile");
            Seed(fixture);
            bool prior = args.Length == 2 && args[1] == "prior";
            using (var control = new PrivateCoreForm(fixture))
            using (var settings = new ModelConfigForm(fixture, _ => { }))
            {
                control.Show();
                Application.DoEvents();
                Capture(control, Path.Combine(output, prior ? "01_稳定版主界面.png" : "03_实验版主界面.png"));
                if (!prior)
                {
                    var allButtons = All(control).OfType<Button>().ToArray();
                    Assert(allButtons.Where(b => new[] { "开始回复", "停止", "连接 QQ", "机械核验（验证码）", "手工核验（用户确认）", "开发者模式" }.Contains(b.Text))
                        .All(b => Inside(control, b) && b.Parent.ClientRectangle.Contains(b.Bounds)),
                        "start, stop, window selection, manual mode and diagnostics fit at startup");
                    var launch = allButtons.Single(b => b.Text == "开发者模式");
                    var maintenance = new[] { "核查本地发送", "确认对方已收到", "打开数据目录", "备份本机数据", "恢复原位置", "清空上下文" };
                    Assert(allButtons.Where(b => maintenance.Contains(b.Text)).Count() == maintenance.Length &&
                        allButtons.Where(b => maintenance.Contains(b.Text)).All(b => !b.Visible),
                        "diagnosis and maintenance stay off the normal dashboard");
                    Assert(allButtons.Count(b => b.Text == "显示遮罩" || b.Text == "关闭遮罩") == 1,
                        "the normal dashboard exposes one mask toggle");
                    var scroller = (Panel)typeof(PrivateCoreForm).GetField("dashboardScroll", BindingFlags.Instance |
                        BindingFlags.NonPublic).GetValue(control);
                    var mask = allButtons.Single(b => b.Text == "显示遮罩");
                    Assert(Inside(scroller, mask), "mask toggle is reachable without scrolling at the default window size");
                    launch.PerformClick();
                    var diagnostics = All(control).OfType<DeveloperPanel>().Single();
                    Assert(diagnostics.Visible && !diagnostics.TryUnlock("111111") && diagnostics.TryUnlock("123456"), "developer drawer validates the access code");
                    Assert(All(diagnostics).OfType<TabControl>().Single().TabPages.Count == 5, "five developer groups");
                    Assert(All(control).OfType<Button>().Single(b => b.Text == "停止").Visible,
                        "stop remains available on the developer view");
                    var info = new QqCompatibilityLaunch.ProcessInfo(1, DateTime.Now, "QQ.exe", false, 0);
                    Assert(QqCompatibilityLaunch.Evaluate(info, false) == QqCompatibilityLaunch.Readiness.NeedsRestart &&
                        QqCompatibilityLaunch.Evaluate(info, true) == QqCompatibilityLaunch.Readiness.Ready &&
                        QqCompatibilityLaunch.Evaluate(null, true) == QqCompatibilityLaunch.Readiness.Unverified &&
                        QqCompatibilityLaunch.Evaluate(info with { HasParameter = null }, false) == QqCompatibilityLaunch.Readiness.Unverified &&
                        QqCompatibilityLaunch.Evaluate(info with { HasParameter = true }, false) == QqCompatibilityLaunch.Readiness.Ready,
                        "restart, unknown compatibility and ready are independent assessments");
                    Application.DoEvents();
                    Capture(control, Path.Combine(output, "07_开发诊断.png"));
                    launch.PerformClick();
                    Assert(!diagnostics.Visible && !diagnostics.IsUnlocked, "closing drawer returns to main view and locks diagnostics");
                }
                settings.Show(control);
                Application.DoEvents();
                Capture(settings, Path.Combine(output, prior ? "02_稳定版模型设置.png" : "04_实验版模型设置.png"));
                if (!prior)
                {
                    var tabs = All(settings).OfType<TabControl>().Single();
                    Assert(tabs.TabPages.Count == 4 && tabs.TabPages[0].Text == "服务与模型", "service with key, network, generation and role tabs");
                    tabs.SelectedIndex = 1;
                    Application.DoEvents();
                    Capture(settings, Path.Combine(output, "05_实验版网络设置.png"));
                    settings.Hide();
                    VerifyLayouts(control, settings);
                    var prompt = All(control).OfType<BindingPromptPanel>().Single();
                    prompt.ShowCode(new NumericChallenge("57391"), "演示机器人", "100000001", "演示对象", "100000002");
                    typeof(PrivateCoreForm).GetField("dashboardScroll", BindingFlags.NonPublic | BindingFlags.Instance)
                        .GetValue(control).AsPanel().ScrollControlIntoView(prompt);
                    Application.DoEvents();
                    Assert(All(prompt).OfType<Label>().Any(l => l.Text.Contains("演示对象") && l.Text.Contains("演示机器人")),
                        "code panel names both sending and receiving accounts");
                    Capture(control, Path.Combine(output, "06_实验版验证码.png"));
                    prompt.End();
                    var tray = (NotifyIcon)typeof(PrivateCoreForm).GetField("tray", BindingFlags.NonPublic | BindingFlags.Instance)
                        .GetValue(control);
                    control.WindowState = FormWindowState.Minimized;
                    Application.DoEvents();
                    Assert(tray.Visible && !control.Visible, "minimized control hands off to the system tray");
                    typeof(PrivateCoreForm).GetMethod("ShowControl", BindingFlags.NonPublic | BindingFlags.Instance)
                        .Invoke(control, null);
                    Application.DoEvents();
                    Assert(control.Visible && control.WindowState == FormWindowState.Normal && !tray.Visible,
                        "the tray restore action opens the original window");
                }
            }
            return 0;
        }
        catch (Exception ex) { Console.WriteLine("FAIL " + ex.GetType().Name + ": " + ex.Message); return 1; }
    }

    private static Panel AsPanel(this object target) { return (Panel)target; }

    private static void Seed(string folder)
    {
        using (var store = new PrivateStore(folder))
            store.ReplaceBinding(new PrivateBindingProof { BotQq = "100000001", PeerQq = "100000002",
                BotDisplay = "演示机器人", PeerDisplay = "演示对象", Version = "visual-only" });
        var sample = PrivateModelProfile.New("演示配置", new PrivateModelSettings {
            ApiKey = "fixture-only-key-not-an-api-credential", RoleName = "演示角色", ContextTurns = 3
        });
        var catalog = new PrivateModelCatalog { Profiles = new[] { sample }, ActiveId = sample.Id };
        ModelCatalogFile.Save(folder, catalog);
    }

    private static void CheckDefaultProfile(string folder)
    {
        var path = Path.Combine(folder, "fresh");
        var fresh = ModelCatalogFile.Load(path);
        Assert(fresh.Default?.Id == fresh.ActiveId && fresh.Profiles.Length == 1 &&
            File.Exists(Path.Combine(path, ModelCatalogFile.FileName)), "fresh profile is permanent and selected");
        using (var form = new ModelConfigForm(path, _ => { }))
        {
            var name = (TextBox)typeof(ModelConfigForm).GetField("name", BindingFlags.Instance | BindingFlags.NonPublic)
                .GetValue(form);
            Assert(name.ReadOnly && name.Text == PrivateModelCatalog.DefaultName &&
                !All(form).OfType<Button>().Single(b => b.Text == "删除…").Enabled, "the default editor cannot rename or delete the profile");
            var key = (TextBox)typeof(ModelConfigForm).GetField("key", BindingFlags.Instance | BindingFlags.NonPublic)
                .GetValue(form);
            key.Text = "test-key-not-a-credential";
            typeof(ModelConfigForm).GetMethod("Save", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(form, null);
        }
        var after = ModelCatalogFile.Load(path);
        Assert(after.ActiveId == fresh.ActiveId && after.Default.Settings.ApiKey == "test-key-not-a-credential",
            "the default editor saves a new key and survives reopening");
        var existingPath = Path.Combine(folder, "existing");
        var first = PrivateModelProfile.New("已有一", new PrivateModelSettings { ApiKey = "fixture-key-one" });
        var second = PrivateModelProfile.New("已有二", new PrivateModelSettings { ApiKey = "fixture-key-two" });
        ModelCatalogFile.Save(existingPath, new PrivateModelCatalog { Profiles = new[] { first, second }, ActiveId = second.Id });
        var migrated = ModelCatalogFile.Load(existingPath);
        var repeated = ModelCatalogFile.Load(existingPath);
        Assert(migrated.Profiles.Length == 3 && repeated.Default.Id == migrated.Default.Id &&
            repeated.ActiveId == second.Id && repeated.Profiles.Single(x => x.Id == first.Id).Settings.ApiKey == first.Settings.ApiKey &&
            repeated.Active.Settings.ApiKey == second.Settings.ApiKey, "upgrading multiple profiles keeps keys and active selection");
        var previousDefault = PrivateModelProfile.New(PrivateModelCatalog.DefaultName, new PrivateModelSettings { ApiKey = "fixture-existing-default" });
        var definedPath = Path.Combine(folder, "existing-default");
        ModelCatalogFile.Save(definedPath, new PrivateModelCatalog { Profiles = new[] { previousDefault, first }, ActiveId = first.Id });
        var defined = ModelCatalogFile.Load(definedPath);
        Assert(defined.Profiles.Length == 2 && defined.Default.Id == previousDefault.Id &&
            defined.Default.Settings.ApiKey == previousDefault.Settings.ApiKey && defined.ActiveId == first.Id,
            "upgrading reuses the saved default without overwriting it");
    }

    private static void CheckCoverWindow(string folder)
    {
        using var fixture = new Form { Text = "遮罩窗口测试夹具", ClientSize = new Size(250, 240) };
        fixture.Show();
        using var process = System.Diagnostics.Process.GetCurrentProcess();
        var target = (Target)Activator.CreateInstance(typeof(Target),
            BindingFlags.Instance | BindingFlags.NonPublic, null, new object[] { fixture.Handle, process }, null);
        var route = (ManualPrivateRoute)Activator.CreateInstance(typeof(ManualPrivateRoute),
            BindingFlags.Instance | BindingFlags.NonPublic, null, new object[] { target,
                new ManualConversation("示例私聊", "fixture-header", null, null), Array.Empty<ReplyRow>() }, null);
        using var form = new PrivateCoreForm(folder, _ => false);
        typeof(PrivateCoreForm).GetField("confirmedManual", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(form, route);
        var cover = (PictureCoverController)typeof(PrivateCoreForm).GetField("pictureCover",
            BindingFlags.Instance | BindingFlags.NonPublic).GetValue(form);
        var toggle = All(form).OfType<Button>().Single(button => button.Text == "显示遮罩");
        form.Show();
        Application.DoEvents();
        var foreground = Native.GetForegroundWindow();
        toggle.PerformClick();
        Assert(cover.IsOpen && Native.IsWindow(cover.Window) && toggle.Text == "关闭遮罩", "real system mask opens from the button");
        var window = cover.Window;
        cover.Show(target);
        Assert(cover.Window == window && Native.GetForegroundWindow() == foreground, "the same cover is reused without changing focus");
        toggle.PerformClick();
        Assert(!cover.IsOpen && !Native.IsWindow(window) && toggle.Text == "显示遮罩", "the same button closes the actual cover");
        toggle.PerformClick();
        cover.Close();
        Assert(!cover.IsOpen && toggle.Text == "显示遮罩", "closing the mask through another path updates the button");
        toggle.PerformClick();
        fixture.Hide();
        var until = DateTime.UtcNow.AddSeconds(2);
        while (cover.IsOpen && DateTime.UtcNow < until)
        {
            System.Threading.Thread.Sleep(20);
            Application.DoEvents();
        }
        Assert(!cover.IsOpen && toggle.Text == "显示遮罩", "target disappearing automatically closes and resets the mask");
    }

    private static void CheckExplicitReceipt(string folder)
    {
        var a = new PrivateEvent { LocalId = "first", BindingVersion = "confirmed-route", Reply = "first reply", Phase = PrivatePhase.Uncertain };
        var b = new PrivateEvent { LocalId = "second", BindingVersion = "confirmed-route", Reply = "second reply", Phase = PrivatePhase.Uncertain };
        using var store = new PrivateStore(folder);
        store.State.Events = new[] { a, b };
        store.Save();
        using var dialog = new ReceiptChoiceDialog(new[] {
            new ReceiptChoice(folder, a.LocalId, "confirmed-route", null, "confirmed-route", "first", a.Reply),
            new ReceiptChoice(folder, b.LocalId, "confirmed-route", null, "confirmed-route", "second", b.Reply)
        });
        var list = All(dialog).OfType<ListBox>().Single();
        var action = All(dialog).OfType<Button>().Single(button => button.Text == "登记人工收件");
        Assert(list.SelectedIndex == -1 && !action.Enabled && dialog.Chosen == null, "manual receipts require a specific choice");
        list.SelectedIndex = 1;
        dialog.DialogResult = DialogResult.OK;
        Assert(dialog.Chosen.Id == b.LocalId, "the exact selected task is resolved");
        store.ConfirmPeer(b, dialog.Chosen.ManualRoute);
        Assert(PrivateStore.IsPending(a) && !PrivateStore.IsPending(b) && b.Phase == PrivatePhase.Uncertain &&
            b.LocalConfirmedUtc == null && b.PeerReceiptSource == "operator-reported-peer-client",
            "manual receipt only marks the chosen task and preserves evidence provenance");
    }

    private static void VerifyLayouts(Form main, Form settings)
    {
        var buttons = All(main).OfType<Button>().ToArray();
        var stop = buttons.Single(b => b.Text == "停止");
        var go = buttons.Single(b => b.Text == "开始回复");
        var model = buttons.Single(b => b.Text == "模型与密钥");
        var dpi = main.DeviceDpi;
        foreach (var scale in new[] { 1f, 1.25f, 1.5f })
        {
            main.ClientSize = new Size((int)(780 * scale), (int)(590 * scale));
            main.PerformLayout();
            Application.DoEvents();
            Assert(Inside(main, stop) && Inside(main, go) && Inside(main, model),
                "key buttons in viewport at candidate " + scale * 100 + "% viewport; live DPI=" + dpi);
        }
        main.ActiveControl = null;
        var visited = new HashSet<Control>();
        Control current = null;
        for (int i = 0; i < 45; i++)
        {
            if (!main.SelectNextControl(current, true, true, true, true)) break;
            current = ActiveLeaf(main);
            if (current != null) visited.Add(current);
        }
        Assert(visited.Contains(model) && visited.Contains(go) &&
            buttons.Where(b => b.Text == "连接 QQ" || b.Text == "手工核验（用户确认）" || b.Text == "机械核验（验证码）")
                .All(b => visited.Contains(b)), "keyboard Tab reaches both verification modes, QQ setup and start");
        Assert(All(main).OfType<TextBox>().Count(t => t.Visible && t.AccessibleName?.Contains(" QQ 号") == true) == 0,
            "mechanical account inputs are hidden at startup");
        Console.WriteLine("INFO physical monitor scale=" + (dpi * 100 / 96) +
            "%; other candidate viewport sizes do not change Windows DPI");
    }

    private static bool Inside(Control main, Control child)
    {
        var box = main.RectangleToClient(child.RectangleToScreen(child.ClientRectangle));
        return main.ClientRectangle.Contains(box) && box.Width > 0 && box.Height > 0;
    }

    private static Control ActiveLeaf(ContainerControl owner)
    {
        var current = owner.ActiveControl;
        while (current is ContainerControl && ((ContainerControl)current).ActiveControl != null)
            current = ((ContainerControl)current).ActiveControl;
        return current;
    }

    private static IEnumerable<Control> All(Control root)
    {
        foreach (Control child in root.Controls)
        {
            yield return child;
            foreach (var nested in All(child)) yield return nested;
        }
    }

    private static void Capture(Form form, string output)
    {
        using (var picture = new Bitmap(form.Width, form.Height))
        using (var target = Graphics.FromImage(picture))
        {
            var dc = target.GetHdc();
            bool ok;
            try { ok = PrintWindow(form.Handle, dc, 2); }
            finally { target.ReleaseHdc(dc); }
            if (!ok) form.DrawToBitmap(picture, new Rectangle(Point.Empty, picture.Size));
            picture.Save(output, ImageFormat.Png);
        }
    }

    private static void Assert(bool success, string name)
    { if (!success) throw new InvalidOperationException(name); Console.WriteLine("PASS " + name); }
}
