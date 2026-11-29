using System.Drawing;
using System.Windows.Forms;

internal sealed record ReceiptChoice(string Journal, string Id, string BindingVersion, string ProofStamp,
    string ManualRoute, string Title, string Preview)
{
    public override string ToString() => Title;
}

internal sealed class ReceiptChoiceDialog : Form
{
    private readonly ListBox tasks = new ListBox { Dock = DockStyle.Fill, HorizontalScrollbar = true,
        AccessibleName = "待确认消息" };
    internal ReceiptChoice Chosen => DialogResult == DialogResult.OK ? tasks.SelectedItem as ReceiptChoice : null;

    internal ReceiptChoiceDialog(ReceiptChoice[] choices)
    {
        Text = "人工确认对端收件";
        Font = LabTheme.Font();
        StartPosition = FormStartPosition.CenterParent;
        AutoScaleDimensions = new SizeF(96, 96);
        AutoScaleMode = AutoScaleMode.Dpi;
        ClientSize = new Size(620, 310);
        MinimumSize = new Size(375, 280);
        Padding = new Padding(12);
        var instruction = new Label { Dock = DockStyle.Top, AutoSize = true,
            Text = "请选中你已在对方 QQ 客户端看到的那一条回复。", Margin = Padding.Empty };
        var preview = new TextBox { Dock = DockStyle.Bottom, Multiline = true, ReadOnly = true,
            ScrollBars = ScrollBars.Vertical, Height = 72, AccessibleName = "所选回复摘要" };
        var confirm = new Button { Text = "登记人工收件", DialogResult = DialogResult.OK, Enabled = false };
        var cancel = new Button { Text = "取消", DialogResult = DialogResult.Cancel };
        LabTheme.StyleButton(confirm, LabTheme.Green);
        LabTheme.StyleButton(cancel);
        var actions = LabTheme.Row(confirm, cancel);
        actions.Dock = DockStyle.Bottom;
        tasks.Items.AddRange(choices);
        tasks.SelectedIndexChanged += (_, _) => {
            var selected = tasks.SelectedItem as ReceiptChoice;
            confirm.Enabled = selected != null;
            preview.Text = selected == null ? "" : "回复摘要 · " + selected.Preview +
                "\r\n本操作只登记人工收件，不会发送或重发消息。";
        };
        Controls.Add(tasks);
        Controls.Add(preview);
        Controls.Add(actions);
        Controls.Add(instruction);
        CancelButton = cancel;
    }
}
