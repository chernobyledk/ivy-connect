using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Reflection;
using System.Windows.Forms;

internal static class RolePageChecks
{
    [STAThread]
    private static void Main(string[] args)
    {
        Application.SetHighDpiMode(args.Contains("--baseline-dpi") ? HighDpiMode.DpiUnaware : HighDpiMode.PerMonitorV2);
        Application.EnableVisualStyles();
        var root = args[0];
        using (var page = Open(root))
        {
            var ice = Find<RadioButton>(page, "冰上模式");
            var invite = Controls(page).OfType<TextBox>().Single(box => box.AccessibleName == "邀请码");
            var link = Find<LinkLabel>(page, "有邀请码？");
            Assert(!ice.Visible && !invite.Visible && link.Visible, "locked page exposes only the invitation link");
            Assert(Controls(page).OfType<Label>().Count(label => label.Text == "未添加" && label.Height >= label.Font.Height) == 3,
                "empty file status labels have space to render");
            Activate(link);
            Assert(invite.Visible, "invitation link expands the input");
            invite.Text = "wrong";
            Find<Button>(page, "确认").PerformClick();
            Assert(invite.Visible && !ice.Visible && Find<Label>(page, "邀请码不正确。").Visible, "wrong invite stays local and locked");
            Activate(link);
            Assert(!invite.Visible && invite.Text == "", "collapse clears the input and error");
            Activate(link);
            invite.Text = " iVy ";
            Find<Button>(page, "确认").PerformClick();
            Assert(ice.Visible && ice.Checked && !link.Visible && !invite.Visible, "valid invite reveals and selects ice");
            var scroll = page.Controls.OfType<Panel>().Single(panel => panel.GetType() == typeof(Panel) && panel.AutoScroll);
            var fifty = Find<Button>(page, "50 轮");
            scroll.ScrollControlIntoView(fifty);
            fifty.Select();
            Application.DoEvents();
            fifty.PerformClick();
            Assert(ModelCatalogFile.Load(root).Active.Settings.ContextTurns == 50, "wheel selection persisted");
            var limited = Find<Button>(page, "50 轮 · 当前");
            var unlimited = Find<Button>(page, "不设轮数上限");
            Assert(SystemInformation.HighContrast || (limited.FlatAppearance.BorderColor == Color.Goldenrod &&
                unlimited.FlatAppearance.BorderColor == LabTheme.Danger), "yellow and red borders retained");

            foreach (var width in new[] { 680, 540, 420 })
            {
                page.ClientSize = new Size((int)(width * page.DeviceDpi / 96.0), page.ClientSize.Height);
                Application.DoEvents();
                Assert(!scroll.HorizontalScroll.Visible && Find<Button>(page, "关闭").Visible, "width " + width + " logical at " + page.DeviceDpi + " DPI");
            }
        }
        using var reopened = Open(root);
        Assert(Find<RadioButton>(reopened, "冰上模式").Checked && Find<Button>(reopened, "50 轮 · 当前").Visible,
            "reopened page retains unlocked mode and context");
    }

    private static RoleSettingsForm Open(string folder)
    {
        var page = new RoleSettingsForm(folder, true, (_, _) => { });
        page.Show();
        Application.DoEvents();
        return page;
    }

    private static IEnumerable<Control> Controls(Control root) =>
        root.Controls.Cast<Control>().SelectMany(child => new[] { child }.Concat(Controls(child)));

    private static T Find<T>(Control root, string text) where T : Control =>
        Controls(root).OfType<T>().Single(control => control.Text == text);

    private static void Activate(LinkLabel label)
    {
        typeof(LinkLabel).GetMethod("OnLinkClicked", BindingFlags.Instance | BindingFlags.NonPublic)
            .Invoke(label, new object[] { new LinkLabelLinkClickedEventArgs(label.Links[0]) });
        Application.DoEvents();
    }

    private static void Assert(bool condition, string name)
    {
        if (!condition) throw new InvalidOperationException(name);
        Console.WriteLine("PASS " + name);
    }
}
