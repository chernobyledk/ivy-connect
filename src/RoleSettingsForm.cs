using System;
using System.Drawing;
using System.IO;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Forms;
using System.Xml;

internal sealed class RoleSettingsForm : Form
{
    private readonly string folder;
    private readonly ComboBox profiles = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 270, AccessibleName = "编辑的配置" };
    private readonly RadioButton ice = new RadioButton { Text = "冰上模式", AutoSize = true };
    private readonly RadioButton custom = new RadioButton { Text = "自定义模式", AutoSize = true };
    private readonly Label feedback = new Label { AutoSize = true, UseMnemonic = false };
    private readonly ToolTip fileTips = new ToolTip();
    private readonly Label[] descriptions = new Label[3];
    private readonly Button[] clear = new Button[3], import = new Button[3], edit = new Button[3];
    private readonly LinkLabel inviteLink = Link("有邀请码？");
    private readonly TextBox invitation = new TextBox { Width = 145, AccessibleName = "邀请码" };
    private readonly Label inviteFeedback = Note("");
    private readonly Control inviteFields, modeChoices, advancedOptions;
    private readonly Label contextLabel = Note("");
    private readonly Label memoryHint = Note("");
    private readonly Dictionary<int, Button> turnOptions = new Dictionary<int, Button>();
    private readonly CheckBox fullMemory = new CheckBox { Text = "完整记忆（高级回退）", AutoSize = true };
    private readonly Icon icon;
    private bool updating, unlocked;

    internal RoleSettingsForm(string folder, bool allowContextChanges, Action<PrivateModelProfile, bool> changeContext)
    {
        this.folder = folder;
        Text = "Ivy connect · 角色与上下文";
        icon = PresentationAssets.ReadIcon();
        Icon = icon;
        AutoScaleDimensions = new SizeF(96, 96);
        AutoScaleMode = AutoScaleMode.Dpi;
        Font = LabTheme.Font();
        if (!SystemInformation.HighContrast) { BackColor = LabTheme.Surface; ForeColor = LabTheme.Ink; }
        StartPosition = FormStartPosition.CenterParent;
        ClientSize = new Size(680, 650);
        MinimumSize = new Size(420, 390);
        var scroll = new Panel { Dock = DockStyle.Fill, AutoScroll = true };
        var page = Stack();
        page.Padding = new Padding(14, 0, 14, 10);
        scroll.Controls.Add(page);
        Controls.Add(scroll);
        var foot = LabTheme.Row(Command("关闭", Close), feedback);
        foot.Dock = DockStyle.Bottom;
        Controls.Add(foot);
        page.Controls.Add(LabTheme.Row(LabTheme.Section("编辑的配置"), profiles));
        page.Controls.Add(LabTheme.Section("角色资料"));
        page.Controls.Add(Note("三项均可选，留空也能聊天。启用的资料和匹配片段会随下一次请求发给模型服务商。"));
        modeChoices = LabTheme.Row(custom, ice, Command("查看内置资料", PreviewIce));
        page.Controls.Add(modeChoices);
        var unlock = Command("确认", UnlockIce);
        inviteFields = LabTheme.Row(invitation, unlock, inviteFeedback);
        inviteFields.Visible = false;
        inviteLink.LinkClicked += (_, _) => ShowInvitation(!inviteFields.Visible);
        invitation.KeyDown += (_, keys) => {
            if (keys.KeyCode != Keys.Enter && keys.KeyCode != Keys.Escape) return;
            keys.SuppressKeyPress = true;
            if (keys.KeyCode == Keys.Enter) UnlockIce();
            else ShowInvitation(false);
        };
        var titles = new[] { "回复规则（Skill）", "原有记忆", "新增记忆" };
        var purposes = new[] { "语气和回复方式", "长期背景和设定", "之后手动补充的资料" };
        for (int i = 0; i < RolePrompt.Slots.Length; i++)
        {
            int slot = i;
            page.Controls.Add(LabTheme.Section(titles[i] + " · " + purposes[i]));
            descriptions[i] = Note("");
            descriptions[i].Margin = new Padding(3, 0, 3, 1);
            page.Controls.Add(descriptions[i]);
            import[i] = Command("导入 MD", () => Import(slot));
            edit[i] = Command("编辑", () => EditDocument(slot));
            clear[i] = Command("清除", () => Save(s => RolePrompt.SetCustom(s, slot, null)));
            foreach (var button in new[] { import[i], edit[i], clear[i] }) button.AccessibleName = titles[i] + " · " + button.Text;
            page.Controls.Add(LabTheme.Row(import[i], edit[i], clear[i]));
        }
        page.Controls.Add(inviteLink);
        page.Controls.Add(inviteFields);
        page.Controls.Add(LabTheme.Section("聊天上下文"));
        page.Controls.Add(contextLabel);
        foreach (var value in new[] { 3, 10, 50, -1 })
        {
            var turns = value;
            var button = Command(ModelReplyContext.DisplayTurns(turns), () => Save(s => s.ContextTurns = turns));
            if (!SystemInformation.HighContrast && (turns == 50 || turns == -1))
            {
                button.FlatAppearance.BorderSize = 2;
                button.FlatAppearance.BorderColor = turns == 50 ? Color.Goldenrod : LabTheme.Danger;
            }
            turnOptions.Add(turns, button);
        }
        page.Controls.Add(LabTheme.Row(turnOptions.Values.ToArray()));
        page.Controls.Add(Note("50 轮可能增加费用和等待时间。不设轮数上限会持续增长，仍受模型和请求大小限制。"));
        page.Controls.Add(LabTheme.Row(Command("开启新对话", () => ChangeContext(true)),
            Command("清空当前上下文", () => ChangeContext(false))));
        var advanced = Link("高级设置");
        page.Controls.Add(advanced);
        var options = Stack();
        options.Controls.Add(Command("编辑自定义核心人设", EditRole));
        options.Controls.Add(fullMemory);
        options.Controls.Add(Note("默认按需检索，找不到关联资料时可尝试完整记忆。"));
        options.Controls.Add(memoryHint);
        options.Controls.Add(Command("停用近期上下文（单轮兼容）", () => Save(s => s.ContextTurns = 0)));
        advancedOptions = options;
        page.Controls.Add(options);
        options.Hide();
        advanced.LinkClicked += (_, _) => {
            advancedOptions.Visible = !advancedOptions.Visible;
            advanced.Text = advancedOptions.Visible ? "收起高级设置" : "高级设置";
            if (advancedOptions.Visible) scroll.ScrollControlIntoView(advancedOptions);
        };
        void FitPage()
        {
            var width = Math.Max(120, scroll.ClientSize.Width - SystemInformation.VerticalScrollBarWidth - page.Padding.Horizontal);
            page.ColumnStyles[0].Width = width;
            options.ColumnStyles[0].Width = width;
            foreach (var label in page.Controls.OfType<Label>().Concat(options.Controls.OfType<Label>()))
                label.MaximumSize = new Size(width - label.Margin.Horizontal, 0);
            feedback.MaximumSize = new Size(Math.Max(120, ClientSize.Width - 100), 0);
        }
        scroll.SizeChanged += (_, _) => FitPage();
        DpiChanged += (_, _) => BeginInvoke((Action)FitPage);
        Shown += (_, _) => FitPage();
        fullMemory.CheckedChanged += (_, _) => { if (!updating) Save(s => s.FullMemory = fullMemory.Checked); };
        var catalog = ModelCatalogFile.Load(folder);
        profiles.Items.AddRange(catalog.Profiles);
        profiles.SelectedItem = catalog.Active ?? catalog.Default;
        profiles.SelectedIndexChanged += (_, _) => {
            if (!updating && Profile != null) { feedback.Text = ""; RefreshRole(); }
        };
        ice.CheckedChanged += (_, _) => { if (!updating && ice.Checked && unlocked) Save(s => s.RoleMode = "ice"); };
        custom.CheckedChanged += (_, _) => { if (!updating && custom.Checked) Save(s => s.RoleMode = "custom"); };
        RefreshRole();

        void ChangeContext(bool newThread)
        {
            if (!allowContextChanges)
            { feedback.Text = "请先停止回复，再开始新对话或清空上下文。"; return; }
            if (!newThread && MessageBox.Show(this, "清空所选配置、当前模式的近期上下文？角色资料与发送记录保留。",
                "清空上下文", MessageBoxButtons.OKCancel, MessageBoxIcon.Question,
                MessageBoxDefaultButton.Button2) != DialogResult.OK) return;
            try
            {
                changeContext(Profile, newThread);
                feedback.Text = newThread ? "已开启新对话，原上下文保留。" : "已清空当前上下文，角色资料保留。";
            }
            catch (Exception error) { feedback.Text = "操作未完成 · " + ModelConfigForm.DisplayError(error); }
        }
    }

    private PrivateModelProfile Profile => (PrivateModelProfile)profiles.SelectedItem;

    private void RefreshRole()
    {
        var settings = Profile.Settings;
        unlocked = IceAccess.IsUnlocked(folder);
        updating = true;
        ice.Checked = settings.UsesIce(unlocked);
        custom.Checked = !ice.Checked;
        modeChoices.Visible = unlocked;
        inviteLink.Visible = !unlocked;
        if (unlocked) inviteFields.Hide();
        fullMemory.Checked = settings.FullMemory;
        updating = false;
        for (var i = 0; i < descriptions.Length; i++)
        {
            var document = RolePrompt.Custom(settings, i);
            var chars = document?.Text.Length ?? 0;
            var effective = !ice.Checked && chars > 0 && !String.IsNullOrWhiteSpace(document.Text);
            var fileName = Path.GetFileName(document?.FileName) ?? "";
            var displayName = fileName.Length > 36 ? fileName.Substring(0, 35) + "…" : fileName;
            descriptions[i].Text = document == null ? "未添加" : displayName + (effective ? " · 已启用" : " · 已保存");
            fileTips.SetToolTip(descriptions[i], fileName);
            edit[i].Text = document == null ? "新建" : "预览 / 编辑";
            edit[i].AccessibleName = (i == 0 ? "回复规则（Skill）" : RolePrompt.Slots[i]) + " · " + edit[i].Text;
            clear[i].Enabled = document != null;
        }
        foreach (var option in turnOptions)
            option.Value.Text = ModelReplyContext.DisplayTurns(option.Key) + (option.Key == settings.ContextTurns ? " · 当前" : "");
        contextLabel.Text = (turnOptions.ContainsKey(settings.ContextTurns) ? "当前" : "当前自定义值") +
            " · " + ModelReplyContext.DisplayTurns(settings.ContextTurns);
        memoryHint.Text = String.Join(" · ", RolePrompt.Slots.Select((slot, index) =>
            slot + " " + (RolePrompt.Get(settings, index, unlocked)?.Text.Length ?? 0) + " 字符"));
    }

    private bool Save(Action<PrivateModelSettings> change, Action<string> onError = null)
    {
        try
        {
            var catalog = ModelCatalogFile.Load(folder);
            var profile = catalog.Profiles.Single(item => item.Id == Profile.Id);
            change(profile.Settings);
            profile.Settings.Validate(false);
            ModelCatalogFile.Save(folder, catalog);
            RolePrompt.Warm(profile, IceAccess.IsUnlocked(folder));
            var index = profiles.SelectedIndex;
            updating = true;
            try { profiles.Items[index] = profile; profiles.SelectedIndex = index; }
            finally { updating = false; }
            feedback.Text = "已保存，从下一次模型请求生效。";
        }
        catch (Exception error)
        {
            feedback.Text = "未保存 · " + ModelConfigForm.DisplayError(error);
            onError?.Invoke(feedback.Text);
            RefreshRole();
            return false;
        }
        RefreshRole();
        return true;
    }

    private void ShowInvitation(bool expanded)
    {
        if (unlocked) return;
        inviteFields.Visible = expanded;
        inviteLink.Text = expanded ? "收起邀请码" : "有邀请码？";
        inviteFeedback.Text = "";
        if (expanded) invitation.Select();
        else { invitation.Clear(); inviteLink.Select(); }
    }

    private void UnlockIce()
    {
        try
        {
            if (!IceAccess.Unlock(folder, invitation.Text))
            { inviteFeedback.Text = "邀请码不正确。"; invitation.Select(); invitation.SelectAll(); return; }
            invitation.Clear();
            inviteFeedback.Text = "";
            if (Save(s => s.RoleMode = "ice")) feedback.Text = "已解锁并切换到冰上模式。";
        }
        catch (Exception) { inviteFeedback.Text = "无法保存解锁记录。请检查本机数据目录。"; }
    }

    private void PreviewIce()
    {
        if (!IceAccess.IsUnlocked(folder)) { feedback.Text = "解锁后可查看冰上模式资料。"; return; }
        using var dialog = Editor("冰上模式 · 内置资料", out var bar);
        var tabs = new TabControl { Dock = DockStyle.Fill };
        tabs.TabPages.Add(new TabPage("核心人设"));
        tabs.TabPages[0].Controls.Add(ReadOnlyPreview(RolePrompt.IceCore(true)));
        var settings = new PrivateModelSettings { RoleMode = "ice" };
        for (int i = 0; i < RolePrompt.Slots.Length; i++)
        {
            var page = new TabPage(RolePrompt.Slots[i]);
            page.Controls.Add(ReadOnlyPreview(RolePrompt.Get(settings, i, true).Text));
            tabs.TabPages.Add(page);
        }
        dialog.Controls.Add(tabs);
        tabs.BringToFront();
        var copy = Command("将所选资料复制到自定义…", () => {
            var slot = tabs.SelectedIndex - 1;
            if (slot < 0 || MessageBox.Show(dialog, "复制会替换本配置中这一项的自定义副本，并切换到自定义模式。",
                "复制资料", MessageBoxButtons.OKCancel, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.OK) return;
            if (Save(value => RolePrompt.SetCustom(value, slot, RolePrompt.Get(settings, slot, true))))
                dialog.Close();
        });
        copy.Enabled = false;
        tabs.SelectedIndexChanged += (_, _) => copy.Enabled = tabs.SelectedIndex > 0;
        bar.Controls.Add(copy);
        dialog.ShowDialog(this);
    }

    private static TextBox ReadOnlyPreview(string text) => new TextBox { Text = text, ReadOnly = true,
        Dock = DockStyle.Fill, Multiline = true, ScrollBars = ScrollBars.Vertical };

    private void Import(int slot)
    {
        using var file = new OpenFileDialog { Title = "导入" + RolePrompt.Slots[slot], Filter = "Markdown (*.md)|*.md", CheckFileExists = true };
        if (file.ShowDialog(this) != DialogResult.OK) return;
        try
        {
            var document = PrivateRoleDocument.ReadMarkdown(file.FileName);
            Save(settings => RolePrompt.SetCustom(settings, slot, document));
        }
        catch (Exception)
        { feedback.Text = "未导入。请检查文件是否可读，并用 UTF-8 或 UTF-8 BOM 保存。已有资料已保留。"; }
    }

    private void EditDocument(int slot)
    {
        var document = RolePrompt.Custom(Profile.Settings, slot);
        using var dialog = Editor(RolePrompt.Slots[slot], out var bar);
        var field = new TextBox { Multiline = true, Dock = DockStyle.Fill, ScrollBars = ScrollBars.Vertical,
            MaxLength = Int32.MaxValue, Text = document?.Text ?? "", AccessibleName = RolePrompt.Slots[slot] };
        dialog.Controls.Add(field);
        field.BringToFront();
        AddEditorSave(dialog, bar, new[] { field }, error => Save(settings => RolePrompt.SetCustom(settings, slot,
            PrivateRoleDocument.FromText(document?.FileName ?? RolePrompt.Slots[slot] + ".md", field.Text)), error));
        dialog.ShowDialog(this);
    }

    private void EditRole()
    {
        var settings = Profile.Settings;
        using var dialog = Editor("自定义角色名称与设定", out var bar);
        var name = new TextBox { Dock = DockStyle.Top, MaxLength = 60, Text = settings.RoleName, AccessibleName = "角色名称" };
        var prompt = new TextBox { Multiline = true, Dock = DockStyle.Fill, MaxLength = Int32.MaxValue, ScrollBars = ScrollBars.Vertical,
            Text = settings.RolePrompt, AccessibleName = "角色设定" };
        dialog.Controls.Add(prompt);
        dialog.Controls.Add(name);
        prompt.BringToFront();
        AddEditorSave(dialog, bar, new[] { name, prompt }, error => Save(value => {
            value.RoleName = XmlConvert.VerifyXmlChars(name.Text);
            value.RolePrompt = XmlConvert.VerifyXmlChars(prompt.Text);
            value.RoleMode = "custom";
        }, error));
        dialog.ShowDialog(this);
    }

    private static void AddEditorSave(Form dialog, FlowLayoutPanel bar, TextBox[] fields, Func<Action<string>, bool> saveChanges)
    {
        var initial = fields.Select(field => field.Text).ToArray();
        var status = Note("修改后可保存。");
        var saved = false;
        bool IsDirty() => fields.Where((field, index) => field.Text != initial[index]).Any();
        var save = Command("保存", () => {
            if (!saveChanges(error => status.Text = error)) return;
            saved = true;
            dialog.DialogResult = DialogResult.OK;
        });
        save.Enabled = false;
        foreach (var field in fields) field.TextChanged += (_, _) => {
            save.Enabled = IsDirty();
            status.Text = save.Enabled ? "有未保存的修改" : "修改后可保存。";
        };
        dialog.FormClosing += (_, e) => {
            if (e.CloseReason == CloseReason.WindowsShutDown || saved || !IsDirty()) return;
            e.Cancel = MessageBox.Show(dialog, "放弃本次未保存的修改？", "未保存的修改",
                MessageBoxButtons.OKCancel, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.OK;
        };
        bar.Controls.Add(save);
        bar.Controls.Add(status);
    }

    private static TableLayoutPanel Stack()
    {
        var table = new TableLayoutPanel { Dock = DockStyle.Top, ColumnCount = 1, AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink, Margin = Padding.Empty };
        table.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 500));
        return table;
    }

    private static LinkLabel Link(string title)
    {
        var link = new LinkLabel { Text = title, AutoSize = true, UseMnemonic = false, Margin = new Padding(3, 8, 3, 5) };
        if (!SystemInformation.HighContrast) link.LinkColor = link.VisitedLinkColor = LabTheme.Green;
        return link;
    }

    private Form Editor(string title, out FlowLayoutPanel bar)
    {
        var editor = new Form { Text = "Ivy connect · " + title, Icon = icon, Font = Font,
            AutoScaleMode = AutoScaleMode.Dpi, AutoScaleDimensions = new SizeF(96, 96),
            StartPosition = FormStartPosition.CenterParent, ClientSize = new Size(620, 385), MinimumSize = new Size(350, 245) };
        var cancel = Command("取消", () => editor.DialogResult = DialogResult.Cancel);
        editor.CancelButton = cancel;
        bar = LabTheme.Row(cancel);
        bar.Dock = DockStyle.Bottom;
        editor.Controls.Add(bar);
        return editor;
    }

    private static Button Command(string title, Action action)
    {
        var button = new Button { Text = title };
        LabTheme.StyleButton(button);
        button.Click += (_, _) => action();
        return button;
    }

    private static Label Note(string text) => new Label { Text = text, AutoSize = true, UseMnemonic = false };

    protected override void Dispose(bool disposing)
    {
        if (disposing) { icon?.Dispose(); fileTips.Dispose(); }
        base.Dispose(disposing);
    }
}
