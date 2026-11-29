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
    private readonly Control locked;
    private readonly TabControl unlocked = new TabControl { Dock = DockStyle.Fill, Visible = false };
    private readonly Func<string> summary;
    private readonly Func<bool> defaultMode;
    private readonly CheckBox fallback = new CheckBox { AutoSize = true, Text = "本次允许使用 QQ 原启动方式" };
    internal bool IsUnlocked { get; private set; }
    internal event Action Closed;

    internal DeveloperPanel(Func<string> summary, string folder, Func<bool> defaultMode,
        Func<bool, bool> changeMode, Action prepareQq)
    {
        this.summary = summary;
        this.defaultMode = defaultMode;
        Dock = DockStyle.Right;
        Width = 350;
        Padding = new Padding(9);
        Visible = false;
        Font = LabTheme.Font(9);
        if (!SystemInformation.HighContrast) BackColor = Color.White;
        var title = LabTheme.Row(LabTheme.Section("开发者模式"), Button("关闭", () => Closed?.Invoke()));
        title.Dock = DockStyle.Top;
        var paths = "版本 · " + Application.ProductVersion +
            "\r\n程序 · " + Environment.ProcessPath +
            "\r\n配置与状态 · " + folder +
            "\r\n本机运行日志 · " + Path.Combine(folder, "app.log");
        var commands = LabTheme.Row(Button("复制", () => Copy(summary())), Button("导出脱敏日志", () => Export(summary())));
        commands.Dock = DockStyle.Bottom;
        var diagnostics = new TabPage("运行诊断");
        diagnostics.Controls.Add(detail);
        diagnostics.Controls.Add(commands);
        var locations = new TabPage("版本与路径");
        var locationText = ReadOnlyText("程序与数据位置");
        locationText.Text = paths;
        locations.Controls.Add(locationText);
        var startup = new TabPage("QQ 启动");
        var choices = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 1 };
        choices.Controls.Add(new Label { Text = "默认核对所选 QQ 窗口的后台收发设置。回退只在本次 Ivy 运行期间有效。", AutoSize = true, MaximumSize = new Size(250, 0) });
        choices.Controls.Add(fallback);
        choices.Controls.Add(Button("准备 QQ 启动", prepareQq));
        startup.Controls.Add(choices);
        fallback.Click += (_, _) => {
            if (!changeMode(fallback.Checked)) notice.Text = "请先停止当前连接或回复，再切换启动方式";
            fallback.Checked = defaultMode();
        };
        unlocked.TabPages.AddRange(new[] { diagnostics, locations, startup });
        locked = LabTheme.Row(new Label { Text = "输入口令查看技术信息", AutoSize = true }, pin,
            Button("解锁", () => TryUnlock(pin.Text)));
        locked.Dock = DockStyle.Top;
        notice.Dock = DockStyle.Bottom;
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
    }

    internal void RefreshSnapshot()
    {
        if (!Visible || !IsUnlocked) return;
        var text = summary();
        if (detail.Text != text) detail.Text = text;
    }
}
