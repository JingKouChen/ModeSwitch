using Microsoft.Win32;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace ModeSwitch
{
    internal static class Style
    {
        internal static readonly Color Background = Color.FromArgb(19, 23, 33);
        internal static readonly Color Surface = Color.FromArgb(30, 37, 52);
        internal static readonly Color Raised = Color.FromArgb(43, 53, 73);
        internal static readonly Color Text = Color.FromArgb(241, 245, 255);
        internal static readonly Color Muted = Color.FromArgb(177, 190, 212);
        internal static readonly Color Game = Color.FromArgb(187, 178, 255);
        internal static readonly Color Daily = Color.FromArgb(145, 228, 206);

        internal static Font Font(float size, FontStyle style = FontStyle.Regular)
        { return new Font(L.English?"Segoe UI":"Microsoft YaHei UI", size, style, GraphicsUnit.Point); }

        internal static Label Label(string text, bool subdued = false)
        {
            return new Label { Text = text, AutoSize = true, UseMnemonic = false, ForeColor = subdued ? Muted : Text, Margin = new Padding(0, 5, 0, 5) };
        }

        internal static Button Button(string text, EventHandler click, bool primary = false)
        {
            var button = new Button { Text = text, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
                FlatStyle = FlatStyle.Flat, ForeColor = primary ? Background : Text, BackColor = primary ? Daily : Raised,
                MinimumSize = new Size(72, 32), Padding = new Padding(9, 0, 9, 0), Margin = new Padding(0, 0, 8, 0), Cursor = Cursors.Hand };
            button.FlatAppearance.BorderSize = 0;
            if (click != null) button.Click += click;
            return button;
        }

        internal static ComboBox List(params string[] values)
        {
            var combo = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, BackColor = Surface, ForeColor = Text,
                FlatStyle = FlatStyle.Flat, DrawMode = DrawMode.OwnerDrawFixed, Dock = DockStyle.Fill, Margin = new Padding(0, 4, 0, 4) };
            combo.DrawItem += delegate(object sender, DrawItemEventArgs args) {
                bool edit = (args.State & DrawItemState.ComboBoxEdit) != 0;
                bool selected = (args.State & DrawItemState.Selected) != 0;
                using (var brush = new SolidBrush(!edit && selected ? Raised : Surface)) args.Graphics.FillRectangle(brush, args.Bounds);
                if (args.Index < 0) return;
                var bounds = Rectangle.Inflate(args.Bounds, -4, 0);
                TextRenderer.DrawText(args.Graphics, combo.GetItemText(combo.Items[args.Index]), args.Font, bounds, Text,
                    TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
                if (selected && !edit) args.DrawFocusRectangle();
            };
            combo.FontChanged += delegate { combo.ItemHeight = combo.Font.Height + 5; };
            if (values.Length > 0) combo.Items.AddRange(values);
            return combo;
        }

        internal static FlowLayoutPanel Buttons(params Control[] buttons)
        {
            var flow = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Dock = DockStyle.Fill,
                Margin = new Padding(0, 12, 0, 0), FlowDirection = FlowDirection.LeftToRight };
            flow.Controls.AddRange(buttons);
            return flow;
        }

        internal static TableLayoutPanel Fields()
        {
            var table = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
                ColumnCount = 2, Margin = Padding.Empty, Padding = Padding.Empty };
            table.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 155));
            table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            return table;
        }

        internal static void Field(TableLayoutPanel table, string name, Control control)
        {
            int row = table.RowCount++;
            table.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            var label = Label(name, true);
            label.Anchor = AnchorStyles.Left;
            table.Controls.Add(label, 0, row);
            table.Controls.Add(control, 1, row);
        }

        internal static void Wide(TableLayoutPanel table, Control control)
        {
            int row = table.RowCount++;
            table.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            table.Controls.Add(control, 0, row);
            table.SetColumnSpan(control, 2);
        }
    }

    internal abstract class DialogWindow : Form
    {
        protected DialogWindow(string title, Size size)
        {
            Text = title;
            StartPosition = FormStartPosition.CenterParent;
            ClientSize = size;
            AutoScaleDimensions = new SizeF(96, 96);
            AutoScaleMode = AutoScaleMode.Dpi;
            Padding = new Padding(22);
            Font = Style.Font(10);
            BackColor = Style.Background;
            ForeColor = Style.Text;
            MinimizeBox = false;
            MaximizeBox = false;
            ShowInTaskbar = false;
            FormBorderStyle = FormBorderStyle.FixedDialog;
        }

        protected void AddDialogButtons(TableLayoutPanel table, EventHandler save)
        {
            var confirm = Style.Button(L.T("保存", "Save"), save, true);
            var cancel = Style.Button(L.T("取消", "Cancel"), delegate { DialogResult = DialogResult.Cancel; });
            Style.Wide(table, Style.Buttons(confirm, cancel));
            AcceptButton = confirm;
            CancelButton = cancel;
        }

        protected void Error(string message)
        { Notices.Report(this,NoticeKind.Error,Text,message); }
    }

    internal sealed class ProfileFields
    {
        private readonly WindowsAudio audio;
        private readonly bool rule;
        private readonly ComboBox output = Style.List(), input = Style.List(), stats, replay;
        private readonly Label status = Style.Label("", true);

        internal ProfileFields(TableLayoutPanel table, WindowsAudio audio, Profile profile, bool rule)
        {
            this.audio = audio;
            this.rule = rule;
            string[] options = rule ? new[] { L.T("沿用所选模式", "Use the selected mode"), L.T("保持当前状态", "Keep current state"), L.T("开启", "On"), L.T("关闭", "Off") } : new[] { L.T("保持当前状态", "Keep current state"), L.T("开启", "On"), L.T("关闭", "Off") };
            stats = Style.List(options);
            replay = Style.List(options);
            stats.SelectedIndex = !rule && profile.Statistics == Setting.Inherit ? 0 : (int)profile.Statistics - (rule ? 0 : 1);
            replay.SelectedIndex = !rule && profile.Replay == Setting.Inherit ? 0 : (int)profile.Replay - (rule ? 0 : 1);
            Style.Field(table, L.T("音频输出", "Audio output"), output);
            Style.Field(table, L.T("麦克风输入", "Microphone"), input);
            Style.Field(table, L.T("NVIDIA 数据统计", "NVIDIA statistics"), stats);
            Style.Field(table, L.T("NVIDIA 即时重放", "NVIDIA Instant Replay"), replay);
            var refresh = Style.Button(L.T("刷新音频设备", "Refresh audio devices"), delegate { FillDevices(Choice(output), Choice(input)); });
            var check = Style.Button(L.T("检测 NVIDIA 连接", "Check NVIDIA connection"), null);
            check.Click += async delegate {
                check.Enabled = false;
                string result = await NvidiaOverlay.Check();
                if (check.IsDisposed) return;
                check.Enabled = true;
                Notices.Report(check.FindForm(),NoticeKind.Information,L.T("NVIDIA 连接","NVIDIA connection"),result);
            };
            Style.Wide(table, Style.Buttons(refresh, check));
            Style.Wide(table, status);
            FillDevices(profile.Output, profile.Input);
        }

        internal Profile Value()
        {
            return new Profile { Output = Choice(output), Input = Choice(input),
                Statistics = (Setting)(stats.SelectedIndex + (rule ? 0 : 1)), Replay = (Setting)(replay.SelectedIndex + (rule ? 0 : 1)) };
        }

        private static DeviceChoice Choice(ComboBox combo)
        {
            var item = combo.SelectedItem as AudioOption;
            return item == null ? null : item.Value;
        }

        private void FillDevices(DeviceChoice speaker, DeviceChoice microphone)
        {
            try
            {
                Fill(output, audio.Devices(AudioFlow.Playback), speaker);
                Fill(input, audio.Devices(AudioFlow.Recording), microphone);
                status.Text = L.T("音频设备同时应用到普通声音和默认通信设备。", "Audio selections apply to the normal and communications defaults.");
            }
            catch (COMException)
            {
                Fill(output, new List<DeviceChoice>(), speaker);
                Fill(input, new List<DeviceChoice>(), microphone);
                status.Text = L.T("Windows 音频设备暂时不可用，可以刷新重试。", "Windows audio devices are unavailable. Refresh to try again.");
            }
        }

        private void Fill(ComboBox combo, List<DeviceChoice> devices, DeviceChoice selected)
        {
            combo.Items.Clear();
            combo.Items.Add(new AudioOption(rule ? L.T("沿用所选模式", "Use the selected mode") : L.T("保持当前设备", "Keep current device"), null));
            if (rule) combo.Items.Add(new AudioOption(L.T("保持当前设备", "Keep current device"), new DeviceChoice { Id = "" }));
            foreach (DeviceChoice device in devices) combo.Items.Add(new AudioOption(device.Name, device));
            int index = 0;
            if (selected != null)
            {
                index = combo.Items.Cast<AudioOption>().ToList().FindIndex(item => item.Value != null &&
                    String.Equals(item.Value.Id, selected.Id, StringComparison.OrdinalIgnoreCase));
                if (index < 0) index = combo.Items.Add(new AudioOption(selected + L.T("（未连接）", " (disconnected)"), selected));
            }
            combo.SelectedIndex = index;
        }

        private sealed class AudioOption
        {
            private readonly string label;
            internal readonly DeviceChoice Value;
            internal AudioOption(string label, DeviceChoice value) { this.label = label; Value = value; }
            public override string ToString() { return label; }
        }
    }

    internal sealed class ProfileWindow : DialogWindow
    {
        internal Profile Value { get; private set; }
        internal ProfileWindow(string mode, WindowsAudio audio, Profile current) : base(L.T("配置", "Configure ") + mode, new Size(560, 327))
        {
            var table = Style.Fields();
            Controls.Add(table);
            var fields = new ProfileFields(table, audio, current, false);
            AddDialogButtons(table, delegate { Value = fields.Value(); DialogResult = DialogResult.OK; });
        }
    }

    internal sealed class RuleWindow : DialogWindow
    {
        internal ProgramRule Value { get; private set; }

        internal RuleWindow(WindowsAudio audio, ProgramRule current, bool fixedExecutable=false) : base(L.T("编辑进程规则", "Edit process rule"), new Size(716, 555))
        {
            var table = Style.Fields();
            Controls.Add(table);
            var process = Style.List();
            process.DropDownStyle = ComboBoxStyle.DropDown;
            try { process.Items.AddRange(WindowsProcesses.RunningNames()); }
            catch (Win32Exception) { }
            process.Text = current.Executable ?? "";
            process.Enabled = !fixedExecutable;
            var processRow = new TableLayoutPanel { ColumnCount = 2, AutoSize = true, Dock = DockStyle.Fill, Margin = Padding.Empty };
            processRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            processRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            processRow.Controls.Add(process, 0, 0);
            var browse = Style.Button(L.T("选取 .exe", "Browse for EXE"), delegate {
                using (var picker = new OpenFileDialog { Filter = L.T("Windows 程序 (*.exe)|*.exe", "Windows programs (*.exe)|*.exe"), CheckFileExists = true })
                    if (picker.ShowDialog(this) == DialogResult.OK) process.Text = Path.GetFileName(picker.FileName);
            });
            browse.Margin = new Padding(8, 0, 0, 0);
            if (!fixedExecutable) processRow.Controls.Add(browse, 1, 0);
            else browse.Dispose();
            var name = new TextBox { Text = current.Name ?? "", BackColor = Style.Surface, ForeColor = Style.Text, Dock = DockStyle.Fill,
                BorderStyle = BorderStyle.FixedSingle, MaxLength = 72, Margin = new Padding(0, 4, 0, 4) };
            var trigger = Style.List(L.T("程序运行时", "While program is running"), L.T("程序窗口在前台时", "While program is in foreground"));
            trigger.SelectedIndex = (int)current.Trigger;
            var basis = Style.List(L.T("上一次手动选择的模式", "Last manually selected mode"), L.T("游戏模式", "Gaming mode"), L.T("日常模式", "Daily mode"));
            basis.SelectedIndex = (int)current.Source;
            var enabled = new CheckBox { Text = L.T("启用此规则", "Enable this rule"), Checked = current.Enabled, AutoSize = true, Margin = new Padding(0, 5, 0, 5) };
            var onExit = Style.List(L.T("沿用全局设置", "Use global setting"), L.T("恢复默认模式（见设置）", "Restore default mode (see Settings)"), L.T("保留当时的状态", "Keep applied state"));
            onExit.SelectedIndex = (int)current.OnExit;
            Style.Field(table, L.T("进程名称", "Executable"), processRow);
            Style.Field(table, L.T("规则名称（可选）", "Rule name (optional)"), name);
            Style.Field(table, L.T("触发条件", "Trigger"), trigger);
            Style.Field(table, L.T("基础模式", "Base mode"), basis);
            Style.Field(table, L.T("进程退出后", "On process exit"), onExit);
            Style.Wide(table, enabled);
            var fields = new ProfileFields(table, audio, current.Overrides, true);
            AddDialogButtons(table, delegate {
                string executable = process.Text.Trim().Trim('"');
                if (executable.Length == 0 || executable.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
                { Error(L.T("请选择正在运行的程序，或输入文件名，例如 Game.exe。", "Choose a running program or enter a filename such as Game.exe.")); return; }
                if (!executable.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) executable += ".exe";
                Value = new ProgramRule { Id = current.Id, Name = String.IsNullOrWhiteSpace(name.Text) ? executable : name.Text.Trim(),
                    Executable = executable, Enabled = enabled.Checked, Trigger = (Trigger)trigger.SelectedIndex,
                    Source = (ModeSource)basis.SelectedIndex, OnExit = (ProcessExit)onExit.SelectedIndex, Overrides = fields.Value() };
                DialogResult = DialogResult.OK;
            });
        }
    }

    internal sealed class RulesWindow : DialogWindow
    {
        private readonly WindowsAudio audio;
        private readonly ListBox list = new ListBox { BackColor = Style.Surface, ForeColor = Style.Text, Dock = DockStyle.Fill,
            IntegralHeight = false, BorderStyle = BorderStyle.FixedSingle, Margin = Padding.Empty };
        private readonly List<ProgramRule> rules;
        internal List<ProgramRule> Value { get { return rules; } }

        internal RulesWindow(WindowsAudio audio, List<ProgramRule> current) : base(L.T("进程规则", "Process rules"), new Size(680, 445))
        {
            this.audio = audio;
            rules = new List<ProgramRule>(current);
            var table = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 5, Margin = Padding.Empty };
            table.RowStyles.Add(new RowStyle(SizeType.Absolute, 34));
            table.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            table.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            table.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            table.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            Controls.Add(table);
            table.Controls.Add(Style.Label(L.T("同时命中时，优先使用排在最上方的规则。", "When multiple rules match, the topmost rule wins."), true), 0, 0);
            table.Controls.Add(list, 0, 1);
            var edit = Style.Button(L.T("编辑", "Edit"), delegate { Edit(false); });
            var remove = Style.Button(L.T("删除", "Delete"), delegate {
                int i = list.SelectedIndex;
                if(i<0) return;
                var rule=rules[i];
                Notices.Confirm(this,NoticeKind.EditConfirmation,L.T("删除规则","Delete rule"),
                    String.Format(L.T("删除规则「{0}」？","Delete the rule “{0}”?"),rule.Name),delegate {
                        rules.Remove(rule); RefreshList(i);
                    });
            });
            var up = Style.Button(L.T("上移", "Move up"), delegate { Reorder(-1); });
            var down = Style.Button(L.T("下移", "Move down"), delegate { Reorder(1); });
            table.Controls.Add(Style.Buttons(Style.Button(L.T("新增", "New"), delegate { Edit(true); }), edit, remove, up, down), 0, 2);
            var import = Style.Button(L.T("导入规则", "Import rules"), delegate { ImportRules(); });
            var export = Style.Button(L.T("导出规则", "Export rules"), delegate {
                TransferDialog.Export(this, L.T("导出规则", "Export rules"), "ModeSwitch-Rules.json", path => ConfigurationTransfer.WriteRules(path, rules));
            });
            table.Controls.Add(Style.Buttons(import, export), 0, 3);
            var save = Style.Button(L.T("保存规则", "Save rules"), delegate { DialogResult = DialogResult.OK; }, true);
            var cancel = Style.Button(L.T("取消", "Cancel"), delegate { DialogResult = DialogResult.Cancel; });
            table.Controls.Add(Style.Buttons(save, cancel), 0, 4);
            AcceptButton = save;
            CancelButton = cancel;
            list.DoubleClick += delegate { Edit(false); };
            list.SelectedIndexChanged += delegate {
                edit.Enabled = remove.Enabled = list.SelectedIndex >= 0;
                up.Enabled = list.SelectedIndex > 0;
                down.Enabled = list.SelectedIndex >= 0 && list.SelectedIndex + 1 < rules.Count;
            };
            edit.Enabled = remove.Enabled = up.Enabled = down.Enabled = false;
            RefreshList(0);
        }

        private void ImportRules()
        {
            var incoming = TransferDialog.Import(this, L.T("导入规则", "Import rules"), ConfigurationTransfer.ReadRules);
            if (incoming == null) return;
            using (var choice = new RuleImportWindow(incoming.Count, rules.Count))
            {
                if (choice.ShowDialog(this) != DialogResult.OK) return;
                var result = choice.Replace ? incoming : ConfigurationTransfer.MergeRules(rules, incoming);
                rules.Clear();
                rules.AddRange(result);
                RefreshList(0);
            }
        }

        private void Edit(bool add)
        {
            int i = list.SelectedIndex;
            if (!add && i < 0) return;
            using (var dialog = new RuleWindow(audio, add ? ProgramRule.Create() : rules[i]))
            {
                if (dialog.ShowDialog(this) != DialogResult.OK) return;
                if (add) { i = rules.Count; rules.Add(dialog.Value); }
                else rules[i] = dialog.Value;
                RefreshList(i);
            }
        }

        private void Reorder(int offset)
        {
            int i = list.SelectedIndex, target = i + offset;
            if (i < 0 || target < 0 || target >= rules.Count) return;
            ProgramRule rule = rules[i];
            rules.RemoveAt(i);
            rules.Insert(target, rule);
            RefreshList(target);
        }

        private void RefreshList(int selected)
        {
            list.Items.Clear();
            foreach (ProgramRule rule in rules)
            {
                string basis = rule.Source == ModeSource.Game ? L.T("游戏模式", "Gaming mode") : rule.Source == ModeSource.Daily ? L.T("日常模式", "Daily mode") : L.T("手动模式", "Manual mode");
                string name = String.Equals(rule.Name, rule.Executable, StringComparison.OrdinalIgnoreCase) ? rule.Executable : rule.Name + "（" + rule.Executable + "）";
                list.Items.Add((rule.Enabled ? "" : L.T("[已停用] ", "[Disabled] ")) + name + "   ·   " + (rule.Trigger == Trigger.Running ? L.T("运行时", "Running") : L.T("前台时", "Foreground")) + "   →   " + basis);
            }
            if (rules.Count > 0) list.SelectedIndex = Math.Min(selected, rules.Count - 1);
        }
    }

    internal sealed class RuleImportWindow : DialogWindow
    {
        internal bool Replace { get; private set; }

        internal RuleImportWindow(int imported, int existing) : base(L.T("确认导入规则", "Confirm rule import"), new Size(585, 218))
        {
            var table = Style.Fields();
            Controls.Add(table);
            Style.Wide(table, Style.Label(L.T("文件内有 ", "The file has ") + imported + L.T(" 条规则，当前列表有 ", " rules. The current list has ") + existing + L.T(" 条。", " rules.")));
            Style.Wide(table, Style.Label(L.T("合并时，同一规则会更新，新规则会添加到末尾。", "Merging updates matching rules and appends new rules."), true));
            Style.Wide(table, Style.Label(L.T("替换时，规则列表只保留文件里的规则。回到列表后点「保存规则」才会生效。", "Replacing keeps only rules in the file. Click Save rules in the list to apply."), true));
            var merge = Style.Button(L.T("合并规则", "Merge rules"), delegate { DialogResult = DialogResult.OK; }, true);
            var replace = Style.Button(L.T("替换全部规则", "Replace all rules"), delegate { Replace = true; DialogResult = DialogResult.OK; });
            var cancel = Style.Button(L.T("取消", "Cancel"), delegate { DialogResult = DialogResult.Cancel; });
            Style.Wide(table, Style.Buttons(merge, replace, cancel));
            CancelButton = cancel;
        }
    }

    internal static class Startup
    {
        private const string Key = @"Software\Microsoft\Windows\CurrentVersion\Run";
        private const string Name = "ModeSwitch";
        private static string Command { get { return "\"" + Application.ExecutablePath + "\" --startup"; } }

        internal static bool Enabled()
        {
            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(Key))
                    return key != null && key.GetValue(Name) is string;
            }
            catch (System.Security.SecurityException) { return false; }
            catch (UnauthorizedAccessException) { return false; }
        }

        internal static void Set(bool enabled)
        {
            using (RegistryKey key = Registry.CurrentUser.CreateSubKey(Key))
            {
                if (enabled) key.SetValue(Name, Command, RegistryValueKind.String);
                else key.DeleteValue(Name, false);
            }
        }
    }

    internal sealed class GeneralWindow : DialogWindow
    {
        internal ExitAction AfterRules { get; private set; }
        internal bool AutoSwitch { get; private set; }
        internal bool ShowRuleNotifications { get; private set; }
        internal ToastCorner NotificationCorner { get; private set; }
        internal bool DiscoverGames { get; private set; }
        internal bool ResetIgnored { get; private set; }
        internal DisplayLanguage Language { get; private set; }
        private readonly CheckBox allPopups, discoveryPopup, manualPopup, updatePopup, errorPopup, informationPopup;

        internal void ApplyPopupSettings(Configuration value)
        {
            value.ShowPopups=allPopups.Checked;
            value.ShowDiscoveryPopup=discoveryPopup.Checked;
            value.ShowManualPopup=manualPopup.Checked;
            value.ShowUpdatePopup=updatePopup.Checked;
            value.ShowErrorPopup=errorPopup.Checked;
            value.ShowInformationPopup=informationPopup.Checked;
        }

        private static CheckBox Toggle(string text,bool value)
        { return new CheckBox {Text=text,AutoSize=true,Checked=value,Margin=new Padding(0,5,0,5)}; }
        internal Configuration ImportedConfiguration { get; private set; }

        internal GeneralWindow(Configuration configuration) : base(L.T("设置", "Settings"), new Size(704, 565))
        {
            var shell=new TableLayoutPanel {Dock=DockStyle.Top,AutoSize=true,ColumnCount=1};
            Controls.Add(shell);
            var tabs=new TabControl { Dock=DockStyle.Top,Height=430,Margin=Padding.Empty };
            var generalPage=new TabPage(L.T("常规","General")) { BackColor=Style.Background, Padding=new Padding(14) };
            var popupPage=new TabPage(L.T("弹窗","Pop-ups")) { BackColor=Style.Background, Padding=new Padding(14) };
            tabs.TabPages.Add(generalPage);
            tabs.TabPages.Add(popupPage);
            Style.Wide(shell,tabs);
            var table = Style.Fields();
            var popupTable = Style.Fields();
            generalPage.Controls.Add(table);
            popupPage.Controls.Add(popupTable);
            var language=Style.List(L.T("跟随系统","Follow system"),"简体中文","English");
            language.SelectedIndex=(int)configuration.Language;
            Style.Field(table,L.T("界面语言","Display language"),language);
            var exit = Style.List(L.T("回到上一次手动选择的模式", "Return to the last manual mode"), L.T("切换到日常模式", "Switch to daily mode"), L.T("切换到游戏模式", "Switch to gaming mode"), L.T("保留当时的音频和 NVIDIA 状态", "Keep the current audio and NVIDIA state"));
            exit.SelectedIndex = (int)configuration.AfterRules;
            var auto = new CheckBox { Text = L.T("启用进程规则", "Enable process rules"), AutoSize = true, Checked = configuration.AutoSwitch };
            var notifications = new CheckBox { Text = L.T("自动切换时显示结果", "Show rule switch results"), AutoSize = true, Checked = configuration.ShowRuleNotifications };
            var corner = Style.List(L.T("右上角", "Top right"), L.T("左上角", "Top left"), L.T("右下角", "Bottom right"), L.T("左下角", "Bottom left"));
            corner.SelectedIndex = (int)configuration.NotificationCorner;
            allPopups=Toggle(L.T("显示弹窗","Show pop-ups"),configuration.ShowPopups);
            discoveryPopup=Toggle(L.T("发现新游戏","New game suggestions"),configuration.ShowDiscoveryPopup);
            manualPopup=Toggle(L.T("手动切换确认","Manual switch confirmation"),configuration.ShowManualPopup);
            updatePopup=Toggle(L.T("软件更新确认","Software update confirmation"),configuration.ShowUpdatePopup);
            errorPopup=Toggle(L.T("错误提示","Error messages"),configuration.ShowErrorPopup);
            informationPopup=Toggle(L.T("操作结果与其他确认","Action results and other confirmations"),configuration.ShowInformationPopup);
            var categories=new[]{discoveryPopup,notifications,manualPopup,updatePopup,errorPopup,informationPopup};
            Action updateControls=delegate {
                foreach(var category in categories) category.Enabled=allPopups.Checked;
                corner.Enabled=allPopups.Checked && notifications.Checked;
            };
            allPopups.CheckedChanged+=delegate {updateControls();};
            notifications.CheckedChanged+=delegate {updateControls();};
            updateControls();
            Style.Wide(popupTable,allPopups);
            foreach(var category in categories) Style.Wide(popupTable,category);
            Style.Field(popupTable,L.T("屏幕提示位置","Notification position"),corner);
            var explanation=Style.Label(L.T("关闭弹窗时，需要确认的操作仍会显示在窗口内。",
                "When pop-ups are off, actions that need confirmation still appear inside the window."),true);
            explanation.MaximumSize=new Size(575,0);
            Style.Wide(popupTable,explanation);
            bool wasEnabled=Startup.Enabled();
            var startup = new CheckBox { Text = L.T("登录 Windows 后自动启动并留在托盘", "Launch at Windows sign-in and stay in tray"), AutoSize = true, Checked = wasEnabled };
            Style.Field(table, L.T("无规则命中后", "When no rule matches"), exit);
            Style.Wide(table, auto);
            Style.Wide(table, startup);
            var discover = new CheckBox { Text = L.T("发现未配置的游戏时询问", "Automatically discover unconfigured games"), AutoSize = true, Checked = configuration.DiscoverGames };
            Style.Wide(table, discover);
            var reset = Style.Button(L.T("清空已忽略游戏（", "Clear ignored games (") + configuration.IgnoredGames.Count + L.T("）",")"), null);
            reset.Enabled = configuration.IgnoredGames.Count > 0;
            reset.Click += delegate { ResetIgnored = true; reset.Text = L.T("保存后清空忽略列表", "Clear ignored games on save"); reset.Enabled = false; };
            Style.Wide(table, reset);
            var import = Style.Button(L.T("导入配置", "Import settings"), delegate {
                var value = TransferDialog.Import(this, L.T("导入配置", "Import settings"), ConfigurationTransfer.ReadConfiguration);
                if (value == null) return;
                string message = L.T("导入将替换游戏模式、日常模式、全局设置和 ", "Import will replace the profiles, global settings and ") + configuration.Rules.Count +
                    L.T(" 条现有规则。文件中有 ", " existing rules. The file contains ") + value.Rules.Count + L.T(" 条规则。\r\n\r\n确定应用这份配置？", " rules.\r\n\r\nApply these settings?");
                Notices.Confirm(this,NoticeKind.EditConfirmation,L.T("确认导入配置","Confirm settings import"),message,delegate {
                    ImportedConfiguration=value;
                    DialogResult=DialogResult.Retry;
                });
            });
            var export = Style.Button(L.T("导出配置", "Export settings"), delegate {
                TransferDialog.Export(this, L.T("导出当前配置", "Export current settings"), "ModeSwitch-Configuration.json",
                    path => ConfigurationTransfer.WriteConfiguration(path, configuration));
            });
            Style.Wide(table, Style.Buttons(import, export));
            var version = typeof(GeneralWindow).Assembly.GetName().Version;
            Style.Wide(table, Style.Label("ModeSwitch " + version.ToString(3), true));
            AddDialogButtons(shell, delegate {
                try { if (startup.Checked != wasEnabled) Startup.Set(startup.Checked); }
                catch (Exception ex) { Error(L.T("无法更新开机启动。\r\n", "Could not update startup settings.\r\n") + ex.Message); return; }
                Language=(DisplayLanguage)language.SelectedIndex;
                AfterRules = (ExitAction)exit.SelectedIndex;
                AutoSwitch = auto.Checked;
                DiscoverGames = discover.Checked;
                ShowRuleNotifications = notifications.Checked;
                NotificationCorner = (ToastCorner)corner.SelectedIndex;
                DialogResult = DialogResult.OK;
            });
        }
    }
}
