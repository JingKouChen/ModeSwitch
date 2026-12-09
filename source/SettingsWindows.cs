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
        { return new Font("Microsoft YaHei UI", size, style, GraphicsUnit.Point); }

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
            var confirm = Style.Button("保存", save, true);
            var cancel = Style.Button("取消", delegate { DialogResult = DialogResult.Cancel; });
            Style.Wide(table, Style.Buttons(confirm, cancel));
            AcceptButton = confirm;
            CancelButton = cancel;
        }

        protected void Error(string message)
        { MessageBox.Show(this, message, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning); }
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
            string[] options = rule ? new[] { "沿用所选模式", "保持当前状态", "开启", "关闭" } : new[] { "保持当前状态", "开启", "关闭" };
            stats = Style.List(options);
            replay = Style.List(options);
            stats.SelectedIndex = !rule && profile.Statistics == Setting.Inherit ? 0 : (int)profile.Statistics - (rule ? 0 : 1);
            replay.SelectedIndex = !rule && profile.Replay == Setting.Inherit ? 0 : (int)profile.Replay - (rule ? 0 : 1);
            Style.Field(table, "音频输出", output);
            Style.Field(table, "麦克风输入", input);
            Style.Field(table, "NVIDIA 数据统计", stats);
            Style.Field(table, "NVIDIA 即时重放", replay);
            var refresh = Style.Button("刷新音频设备", delegate { FillDevices(Choice(output), Choice(input)); });
            var check = Style.Button("检测 NVIDIA 连接", null);
            check.Click += async delegate {
                check.Enabled = false;
                string result = await NvidiaOverlay.Check();
                if (check.IsDisposed) return;
                check.Enabled = true;
                MessageBox.Show(check.FindForm(), result, "NVIDIA 连接", MessageBoxButtons.OK, MessageBoxIcon.Information);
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
                status.Text = "音频设备同时应用到普通声音和默认通信设备。";
            }
            catch (COMException)
            {
                Fill(output, new List<DeviceChoice>(), speaker);
                Fill(input, new List<DeviceChoice>(), microphone);
                status.Text = "Windows 音频设备暂时不可用，可以刷新重试。";
            }
        }

        private void Fill(ComboBox combo, List<DeviceChoice> devices, DeviceChoice selected)
        {
            combo.Items.Clear();
            combo.Items.Add(new AudioOption(rule ? "沿用所选模式" : "保持当前设备", null));
            if (rule) combo.Items.Add(new AudioOption("保持当前设备", new DeviceChoice { Id = "" }));
            foreach (DeviceChoice device in devices) combo.Items.Add(new AudioOption(device.Name, device));
            int index = 0;
            if (selected != null)
            {
                index = combo.Items.Cast<AudioOption>().ToList().FindIndex(item => item.Value != null &&
                    String.Equals(item.Value.Id, selected.Id, StringComparison.OrdinalIgnoreCase));
                if (index < 0) index = combo.Items.Add(new AudioOption(selected + "（未连接）", selected));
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
        internal ProfileWindow(string mode, WindowsAudio audio, Profile current) : base("配置" + mode, new Size(560, 327))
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

        internal RuleWindow(WindowsAudio audio, ProgramRule current) : base("编辑进程规则", new Size(660, 535))
        {
            var table = Style.Fields();
            Controls.Add(table);
            var process = Style.List();
            process.DropDownStyle = ComboBoxStyle.DropDown;
            try { process.Items.AddRange(WindowsProcesses.RunningNames()); }
            catch (Win32Exception) { }
            process.Text = current.Executable ?? "";
            var processRow = new TableLayoutPanel { ColumnCount = 2, AutoSize = true, Dock = DockStyle.Fill, Margin = Padding.Empty };
            processRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            processRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            processRow.Controls.Add(process, 0, 0);
            var browse = Style.Button("选取 .exe", delegate {
                using (var picker = new OpenFileDialog { Filter = "Windows 程序 (*.exe)|*.exe", CheckFileExists = true })
                    if (picker.ShowDialog(this) == DialogResult.OK) process.Text = Path.GetFileName(picker.FileName);
            });
            browse.Margin = new Padding(8, 0, 0, 0);
            processRow.Controls.Add(browse, 1, 0);
            var name = new TextBox { Text = current.Name ?? "", BackColor = Style.Surface, ForeColor = Style.Text, Dock = DockStyle.Fill,
                BorderStyle = BorderStyle.FixedSingle, MaxLength = 72, Margin = new Padding(0, 4, 0, 4) };
            var trigger = Style.List("程序运行时", "程序窗口在前台时");
            trigger.SelectedIndex = (int)current.Trigger;
            var basis = Style.List("上一次手动选择的模式", "游戏模式", "日常模式");
            basis.SelectedIndex = (int)current.Source;
            var enabled = new CheckBox { Text = "启用此规则", Checked = current.Enabled, AutoSize = true, Margin = new Padding(0, 5, 0, 5) };
            var onExit = Style.List("沿用全局设置", "恢复默认模式（见设置）", "保留当时的状态");
            onExit.SelectedIndex = (int)current.OnExit;
            Style.Field(table, "进程名称", processRow);
            Style.Field(table, "规则名称（可选）", name);
            Style.Field(table, "触发条件", trigger);
            Style.Field(table, "基础模式", basis);
            Style.Field(table, "进程退出后", onExit);
            Style.Wide(table, enabled);
            var fields = new ProfileFields(table, audio, current.Overrides, true);
            AddDialogButtons(table, delegate {
                string executable = process.Text.Trim().Trim('"');
                if (executable.Length == 0 || executable.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
                { Error("请选择正在运行的程序，或输入文件名，例如 Game.exe。"); return; }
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

        internal RulesWindow(WindowsAudio audio, List<ProgramRule> current) : base("进程规则", new Size(680, 445))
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
            table.Controls.Add(Style.Label("同时命中时，优先使用排在最上方的规则。", true), 0, 0);
            table.Controls.Add(list, 0, 1);
            var edit = Style.Button("编辑", delegate { Edit(false); });
            var remove = Style.Button("删除", delegate {
                int i = list.SelectedIndex;
                if (i < 0 || MessageBox.Show(this, "删除规则「" + rules[i].Name + "」？", Text,
                    MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
                rules.RemoveAt(i);
                RefreshList(i);
            });
            var up = Style.Button("上移", delegate { Reorder(-1); });
            var down = Style.Button("下移", delegate { Reorder(1); });
            table.Controls.Add(Style.Buttons(Style.Button("新增", delegate { Edit(true); }), edit, remove, up, down), 0, 2);
            var import = Style.Button("导入规则", delegate { ImportRules(); });
            var export = Style.Button("导出规则", delegate {
                TransferDialog.Export(this, "导出规则", "ModeSwitch-Rules.json", path => ConfigurationTransfer.WriteRules(path, rules));
            });
            table.Controls.Add(Style.Buttons(import, export), 0, 3);
            var save = Style.Button("保存规则", delegate { DialogResult = DialogResult.OK; }, true);
            var cancel = Style.Button("取消", delegate { DialogResult = DialogResult.Cancel; });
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
            var incoming = TransferDialog.Import(this, "导入规则", ConfigurationTransfer.ReadRules);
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
                string basis = rule.Source == ModeSource.Game ? "游戏模式" : rule.Source == ModeSource.Daily ? "日常模式" : "手动模式";
                string name = String.Equals(rule.Name, rule.Executable, StringComparison.OrdinalIgnoreCase) ? rule.Executable : rule.Name + "（" + rule.Executable + "）";
                list.Items.Add((rule.Enabled ? "" : "[已停用] ") + name + "   ·   " + (rule.Trigger == Trigger.Running ? "运行时" : "前台时") + "   →   " + basis);
            }
            if (rules.Count > 0) list.SelectedIndex = Math.Min(selected, rules.Count - 1);
        }
    }

    internal sealed class RuleImportWindow : DialogWindow
    {
        internal bool Replace { get; private set; }

        internal RuleImportWindow(int imported, int existing) : base("确认导入规则", new Size(585, 218))
        {
            var table = Style.Fields();
            Controls.Add(table);
            Style.Wide(table, Style.Label("文件内有 " + imported + " 条规则，当前列表有 " + existing + " 条。"));
            Style.Wide(table, Style.Label("合并时，同一规则会更新，新规则会添加到末尾。", true));
            Style.Wide(table, Style.Label("替换时，规则列表只保留文件里的规则。回到列表后点「保存规则」才会生效。", true));
            var merge = Style.Button("合并规则", delegate { DialogResult = DialogResult.OK; }, true);
            var replace = Style.Button("替换全部规则", delegate { Replace = true; DialogResult = DialogResult.OK; });
            var cancel = Style.Button("取消", delegate { DialogResult = DialogResult.Cancel; });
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
        internal Configuration ImportedConfiguration { get; private set; }

        internal GeneralWindow(Configuration configuration) : base("设置", new Size(625, 465))
        {
            var table = Style.Fields();
            Controls.Add(table);
            var exit = Style.List("回到上一次手动选择的模式", "切换到日常模式", "切换到游戏模式", "保留当时的音频和 NVIDIA 状态");
            exit.SelectedIndex = (int)configuration.AfterRules;
            var auto = new CheckBox { Text = "启用进程规则", AutoSize = true, Checked = configuration.AutoSwitch };
            var notifications = new CheckBox { Text = "自动切换时显示结果", AutoSize = true, Checked = configuration.ShowRuleNotifications };
            var corner = Style.List("右上角", "左上角", "右下角", "左下角");
            corner.SelectedIndex = (int)configuration.NotificationCorner;
            corner.Enabled = notifications.Checked;
            notifications.CheckedChanged += delegate { corner.Enabled = notifications.Checked; };
            bool wasEnabled = Startup.Enabled();
            var startup = new CheckBox { Text = "登录 Windows 后自动启动并留在托盘", AutoSize = true, Checked = wasEnabled };
            Style.Field(table, "无规则命中后", exit);
            Style.Field(table, "屏幕提示位置", corner);
            Style.Wide(table, auto);
            Style.Wide(table, notifications);
            Style.Wide(table, startup);
            var discover = new CheckBox { Text = "发现未配置的游戏时询问", AutoSize = true, Checked = configuration.DiscoverGames };
            Style.Wide(table, discover);
            var reset = Style.Button("清空已忽略游戏（" + configuration.IgnoredGames.Count + "）", null);
            reset.Enabled = configuration.IgnoredGames.Count > 0;
            reset.Click += delegate { ResetIgnored = true; reset.Text = "保存后清空忽略列表"; reset.Enabled = false; };
            Style.Wide(table, reset);
            var import = Style.Button("导入配置", delegate {
                var value = TransferDialog.Import(this, "导入配置", ConfigurationTransfer.ReadConfiguration);
                if (value == null) return;
                string message = "导入将替换游戏模式、日常模式、全局设置和 " + configuration.Rules.Count +
                    " 条现有规则。文件中有 " + value.Rules.Count + " 条规则。\r\n\r\n确定应用这份配置？";
                if (MessageBox.Show(this, message, "确认导入配置", MessageBoxButtons.YesNo, MessageBoxIcon.Warning,
                    MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
                ImportedConfiguration = value;
                DialogResult = DialogResult.Retry;
            });
            var export = Style.Button("导出配置", delegate {
                TransferDialog.Export(this, "导出当前配置", "ModeSwitch-Configuration.json",
                    path => ConfigurationTransfer.WriteConfiguration(path, configuration));
            });
            Style.Wide(table, Style.Buttons(import, export));
            var version = typeof(GeneralWindow).Assembly.GetName().Version;
            Style.Wide(table, Style.Label("ModeSwitch " + version.ToString(3), true));
            AddDialogButtons(table, delegate {
                try { if (startup.Checked != wasEnabled) Startup.Set(startup.Checked); }
                catch (Exception ex) { Error("无法更新开机启动。\r\n" + ex.Message); return; }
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
