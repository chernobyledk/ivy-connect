using System;
using System.Drawing;
using System.IO;
using System.Text;
using System.Windows.Forms;

internal sealed class DeveloperPanel : Panel
{
    private readonly TextBox pin = new TextBox { Width = 125, UseSystemPasswordChar = true, MaxLength = 6,
        AccessibleName = "开发者模式口令" };
    private readonly Label notice = new Label { AutoSize = true, UseMnemonic = false };
    private readonly TextBox detail = ReadOnlyText("脱敏运行诊断");
    private readonly TextBox connectionDetail = ReadOnlyText("QQ 窗口和进程");
    private readonly TextBox memoryDetail = ReadOnlyText("记忆检索结果");
    private readonly FlowLayoutPanel windowCommands = LabTheme.Row();
    private readonly FlowLayoutPanel messageCommands = LabTheme.Row();
    private readonly FlowLayoutPanel dataCommands = LabTheme.Row();
    private readonly Control locked;
    private readonly TabControl unlocked = new TabControl { Dock = DockStyle.Fill, Visible = false };
    private readonly Func<string> summary;
    private readonly Func<string> connection;
    private readonly Func<string> memory;
    private readonly Func<bool> defaultMode;
    private readonly CheckBox fallback = new CheckBox { AutoSize = true, Text = "本次允许使用 QQ 原启动方式" };
    internal bool IsUnlocked { get; private set; }

    internal DeveloperPanel(Func<string> summary, string folder, Func<bool> defaultMode,
        Func<bool, bool> changeMode, Action prepareQq, Func<string> connection = null, Func<string> memory = null)
    {
        this.summary = summary;
        this.connection = connection ?? (() => "暂无已连接窗口。");
        this.memory = memory ?? (() => "暂无模型请求。");
        this.defaultMode = defaultMode;
        Dock = DockStyle.Fill;
        Padding = new Padding(9);
        Visible = false;
        Font = LabTheme.Font(9);
        if (!SystemInformation.HighContrast) BackColor = Color.White;
        var title = LabTheme.Section("开发者模式");
        title.Dock = DockStyle.Top;
        var paths = "版本 · " + Application.ProductVersion +
            "\r\n程序 · " + Environment.ProcessPath +
            "\r\n配置与状态 · " + folder +
            "\r\n本机运行日志 · " + Path.Combine(folder, "app.log");
        var commands = LabTheme.Row(Button("复制诊断", () => Copy(summary())), Button("导出脱敏日志", () => Export(summary())));
        commands.Dock = DockStyle.Bottom;
        var windows = new TabPage("连接与窗口");
        windowCommands.Controls.Add(Button("复制窗口信息", () => Copy(connectionDetail.Text)));
        windowCommands.Dock = DockStyle.Bottom;
        windows.Controls.Add(connectionDetail);
        windows.Controls.Add(windowCommands);
        var messages = new TabPage("消息与发送");
        var messageHelp = new Label { Dock = DockStyle.Top, AutoSize = true, UseMnemonic = false,
            Text = "核查只读取出站记录。人工确认只登记你在对端看到的指定回复，已提交的任务不会自动重发。",
            Padding = new Padding(6) };
        messages.Controls.Add(messageCommands);
        messages.Controls.Add(messageHelp);
        messages.Resize += (_, _) => messageHelp.MaximumSize = new Size(Math.Max(150, messages.ClientSize.Width - 10), 0);
        var diagnostics = new TabPage("日志与诊断");
        diagnostics.Controls.Add(detail);
        diagnostics.Controls.Add(commands);
        var locations = new TabPage("本机数据");
        var locationText = ReadOnlyText("程序与数据位置");
        locationText.Text = paths;
        dataCommands.Dock = DockStyle.Bottom;
        dataCommands.Controls.Add(Button("复制路径", () => Copy(paths)));
        locations.Controls.Add(locationText);
        locations.Controls.Add(dataCommands);
        var startup = new TabPage("高级设置") { AutoScroll = true };
        var choices = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 1, Padding = new Padding(6) };
        var startupHelp = new Label { Text = "连接时默认检查 QQ 的后台设置。回退只在本次 Ivy 运行期间有效。", AutoSize = true };
        choices.Controls.Add(startupHelp);
        startup.Resize += (_, _) => startupHelp.MaximumSize = new Size(Math.Max(150, startup.ClientSize.Width - 20), 0);
        choices.Controls.Add(fallback);
        choices.Controls.Add(Button("准备 QQ 启动", prepareQq));
        startup.Controls.Add(choices);
        fallback.Click += (_, _) => {
            if (!changeMode(fallback.Checked)) notice.Text = "请先停止当前连接或回复，再切换启动方式";
            fallback.Checked = defaultMode();
        };
        var memories = new TabPage("记忆检索");
        memories.Controls.Add(memoryDetail);
        unlocked.TabPages.AddRange(new[] { windows, messages, diagnostics, locations, startup, memories });
        unlocked.SelectedIndexChanged += (_, _) => RefreshSnapshot();
        locked = LabTheme.Row(new Label { Text = "输入口令查看技术信息", AutoSize = true }, pin,
            Button("解锁", () => TryUnlock(pin.Text)));
        locked.Dock = DockStyle.Top;
        notice.Dock = DockStyle.Bottom;
        notice.Padding = new Padding(4);
        pin.KeyDown += (sender, args) => {
            if (args.KeyCode != Keys.Enter) return;
            args.SuppressKeyPress = true;
            TryUnlock(pin.Text);
        };
        Controls.Add(unlocked);
        Controls.Add(locked);
        Controls.Add(notice);
        Controls.Add(title);
    }

    internal void AddCommands(Control[] windows, Control[] messages, Control[] data)
    {
        windowCommands.Controls.AddRange(windows);
        messageCommands.Controls.AddRange(messages);
        dataCommands.Controls.AddRange(data);
    }

    internal void Report(string text)
    {
        if (IsUnlocked) notice.Text = text;
    }

    private static TextBox ReadOnlyText(string name) => new TextBox { Dock = DockStyle.Fill, Multiline = true,
        ReadOnly = true, ScrollBars = ScrollBars.Vertical, WordWrap = true, AccessibleName = name };

    private static Button Button(string text, Action action)
    {
        var button = new Button { Text = text, AutoSize = true };
        LabTheme.StyleButton(button);
        button.Click += (sender, args) => action();
        return button;
    }

    private void Copy(string text)
    {
        try { Clipboard.SetText(text); notice.Text = "已复制脱敏诊断"; }
        catch (System.Runtime.InteropServices.ExternalException) { notice.Text = "剪贴板暂不可用"; }
    }

    private void Export(string text)
    {
        using var dialog = new SaveFileDialog { Filter = "文本文件 (*.txt)|*.txt", FileName = "Ivy-connect-diagnostics.txt" };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        try { File.WriteAllText(dialog.FileName, text, Encoding.UTF8); notice.Text = "已导出脱敏诊断"; }
        catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
        { notice.Text = "无法写入该位置，请选择其他文件夹"; }
    }

    internal bool TryUnlock(string value)
    {
        if (IsUnlocked) return true;
        if (value != "123456")
        {
            notice.Text = "口令不正确";
            pin.SelectAll();
            return false;
        }
        IsUnlocked = true;
        pin.Clear();
        notice.Text = "";
        locked.Hide();
        unlocked.Show();
        fallback.Checked = defaultMode();
        RefreshSnapshot();
        return true;
    }

    internal void Open()
    {
        notice.Text = "";
        Show();
        pin.Select();
    }

    internal void ClosePanel()
    {
        Hide();
        IsUnlocked = false;
        locked.Show();
        unlocked.Hide();
        pin.Clear();
        detail.Clear();
        connectionDetail.Clear();
        memoryDetail.Clear();
    }

    internal void RefreshSnapshot()
    {
        if (!Visible || !IsUnlocked) return;
        if (unlocked.SelectedIndex == 0)
            UpdateText(connectionDetail, connection());
        if (unlocked.SelectedIndex == 2)
            UpdateText(detail, summary());
        if (unlocked.SelectedIndex == 5)
            UpdateText(memoryDetail, memory());
    }

    private static void UpdateText(TextBox box, string text)
    {
        if (box.Text == text || (box.Focused && box.TextLength != 0)) return;
        box.Text = text;
    }
}
