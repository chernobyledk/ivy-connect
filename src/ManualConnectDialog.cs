using System;
using System.Drawing;
using System.Windows.Forms;

internal sealed class ManualConnectDialog : Form
{
    internal const string Confirmation = "请在电脑端登录用于自动回复的 QQ 账号，并打开与指定聊天对象的聊天页面。确认右侧聊天对象正确后，点击『确认并连接』。";
    internal const string Notice = "本方式由你确认窗口和聊天对象。";
    private readonly ListBox windows = new ListBox { Dock = DockStyle.Fill, HorizontalScrollbar = true };
    private readonly Label instructions = new Label { Dock = DockStyle.Fill, Visible = false };
    private readonly Button next = new Button { Text = "继续", AutoSize = true };
    private readonly Button confirm = new Button { Text = "确认并连接", AutoSize = true, Visible = false };
    private readonly Button back = new Button { Text = "返回选择", AutoSize = true, Visible = false };
    internal int WindowIndex { get { return DialogResult == DialogResult.OK ? windows.SelectedIndex : -1; } }

    internal ManualConnectDialog(string[] choices)
    {
        Text = "手工核验（用户确认）";
        StartPosition = FormStartPosition.CenterParent;
        ClientSize = new Size(705, 345);
        MinimumSize = new Size(460, 320);
        AutoScaleMode = AutoScaleMode.Dpi;
        Font = LabTheme.Font();
        var heading = new Label { Text = "请选择要使用的 QQ 窗口", Dock = DockStyle.Top, Height = 42, Padding = new Padding(0, 10, 0, 0) };
        var cancel = new Button { Text = "取消", AutoSize = true, DialogResult = DialogResult.Cancel };
        var actions = LabTheme.Row(next, confirm, back, cancel);
        actions.Dock = DockStyle.Bottom;
        actions.Padding = new Padding(0, 10, 0, 0);
        foreach (var button in new[] { next, confirm, back, cancel }) LabTheme.StyleButton(button);
        LabTheme.StyleButton(confirm, LabTheme.Green);
        var stage = new Panel { Dock = DockStyle.Fill };
        stage.Controls.Add(instructions);
        stage.Controls.Add(windows);
        Padding = new Padding(14, 5, 14, 10);
        Controls.Add(stage);
        Controls.Add(actions);
        Controls.Add(heading);
        windows.AccessibleName = "可选 QQ 窗口";
        windows.Items.AddRange(choices);
        windows.SelectedIndexChanged += (s, e) => next.Enabled = windows.SelectedIndex >= 0;
        next.Enabled = false;
        next.Click += (s, e) => {
            if (windows.SelectedIndex < 0) return;
            heading.Text = "请确认当前私聊";
            instructions.Text = "所选窗口（当前可读信息）\r\n" + windows.SelectedItem + "\r\n\r\n" + Confirmation + "\r\n\r\n" + Notice;
            windows.Visible = next.Visible = false;
            instructions.Visible = back.Visible = confirm.Visible = true;
            AcceptButton = confirm;
            back.Focus();
        };
        back.Click += (s, e) => {
            heading.Text = "请选择要使用的 QQ 窗口";
            instructions.Visible = back.Visible = confirm.Visible = false;
            windows.Visible = next.Visible = true;
            AcceptButton = next;
            windows.Focus();
        };
        confirm.Click += (s, e) => {
            if (!confirm.Visible || windows.SelectedIndex < 0) return;
            DialogResult = DialogResult.OK;
            Close();
        };
        AcceptButton = next;
        CancelButton = cancel;
    }
}
