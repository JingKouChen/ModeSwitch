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
    internal sealed partial class MainWindow : Form
    {
        private readonly WindowsAudio audio = new WindowsAudio();
        private readonly WindowsProcesses processes = new WindowsProcesses();
        private RuleEngine engine = new RuleEngine();
        private Configuration config;
        private readonly Timer timer = new Timer { Interval = 750 };
        private readonly NotifyIcon tray;
        private RuleToast toast;
        private Screen toastScreen;
        private string toastCause, toastSignature;
        private bool toastReading;
        private readonly Icon icon;
        private readonly Label current = Style.Label("", true), notice = Style.Label("", true);
        private readonly Label output = StatusLabel(), input = StatusLabel(), stats = StatusLabel(), replay = StatusLabel();
        private Button game, daily;
        private Selection last;
        private ProgramRule candidate;
        private int candidateTicks, generation;
        private bool confirming, exiting, nvidiaBusy, released;
        private AudioResult outputResult, inputResult;
        private NvidiaResult statsResult, replayResult;
        private Profile target;
        private DateTime nextAudio, nextNvidia;
        private string configNotice, monitorNotice;

        internal MainWindow(bool startInTray)
        {
            config = ConfigFile.Load(out configNotice);
            UpdatePackage.CleanOld();
            Text = "模式切换";
            StartPosition = FormStartPosition.CenterScreen;
            ClientSize = new Size(684, 440);
            MinimumSize = new Size(620, 465);
            AutoScaleDimensions = new SizeF(96, 96);
            AutoScaleMode = AutoScaleMode.Dpi;
            Padding = new Padding(24);
            Font = Style.Font(10);
            BackColor = Style.Background;
            ForeColor = Style.Text;
            icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
            Icon = icon;
            Build();

            var context = new ContextMenuStrip();
            context.Items.Add("打开模式切换", null, delegate { OpenWindow(); });
            context.Items.Add("游戏模式", null, delegate { OpenWindow(); Manual(Mode.Game); });
            context.Items.Add("日常模式", null, delegate { OpenWindow(); Manual(Mode.Daily); });
            context.Items.Add(new ToolStripSeparator());
            var auto = new ToolStripMenuItem("自动进程规则") { Checked = config.AutoSwitch };
            context.Opening += delegate { auto.Checked = config.AutoSwitch; };
            auto.Click += delegate { config.AutoSwitch = !config.AutoSwitch; Save(); Sync(true); };
            context.Items.Add(auto);
            context.Items.Add("退出", null, delegate { UpdateAtExit(); exiting = true; Close(); });
            tray = new NotifyIcon { Icon = icon ?? SystemIcons.Application, Text = Text, ContextMenuStrip = context };
            tray.DoubleClick += delegate { OpenWindow(); };

            if (startInTray) Opacity = 0;
            Shown += delegate {
                tray.Visible = true;
                Sync(true);
                timer.Start();
                if (startInTray) { Hide(); Opacity = 1; }
            };
            timer.Tick += delegate {
                if (!confirming) Sync(false);
                if (DateTime.UtcNow >= nextAudio) UpdateAudio(false);
                TryNvidia();
                UpdateRuleToast();
                ScanGames();
                CheckUpdates();
            };
            FormClosing += delegate(object sender, FormClosingEventArgs args) {
                if (exiting || args.CloseReason != CloseReason.UserClosing) return;
                args.Cancel = true;
                Hide();
            };
        }

        internal void OpenWindow()
        {
            Show();
            if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
            Activate();
        }

        private void Build()
        {
            var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 6, Margin = Padding.Empty };
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 43));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 39));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 135));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 34));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 113));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            Controls.Add(layout);

            var header = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, Margin = Padding.Empty };
            header.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            header.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            var title = Style.Label("模式切换");
            title.Margin = Padding.Empty;
            title.Font = Style.Font(21, FontStyle.Bold);
            header.Controls.Add(title, 0, 0);
            var navigation = Style.Buttons(Style.Button("进程规则", OpenRules), Style.Button("设置", OpenSettings), Style.Button("软件更新", OpenUpdates));
            navigation.Margin = new Padding(0, 4, 0, 0);
            header.Controls.Add(navigation, 1, 0);
            layout.Controls.Add(header, 0, 0);

            current.Dock = DockStyle.Fill;
            current.AutoSize = false;
            current.AutoEllipsis = true;
            current.Margin = new Padding(0, 4, 0, 9);
            layout.Controls.Add(current, 0, 1);

            var modes = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, Margin = Padding.Empty };
            modes.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
            modes.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
            modes.Controls.Add(ModeCard(Mode.Game, out game, new Padding(0, 0, 8, 0)), 0, 0);
            modes.Controls.Add(ModeCard(Mode.Daily, out daily, new Padding(8, 0, 0, 0)), 1, 0);
            layout.Controls.Add(modes, 0, 2);

            var detailTitle = Style.Label("本次应用");
            detailTitle.Font = Style.Font(10, FontStyle.Bold);
            detailTitle.Margin = new Padding(0, 13, 0, 0);
            layout.Controls.Add(detailTitle, 0, 3);
            var detail = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 4, BackColor = Style.Surface,
                Margin = Padding.Empty, Padding = new Padding(12, 6, 12, 6) };
            detail.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 126));
            detail.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            string[] names = { "音频输出", "麦克风输入", "NVIDIA 数据统计", "NVIDIA 即时重放" };
            Label[] values = { output, input, stats, replay };
            for (int i = 0; i < names.Length; i++)
            {
                detail.RowStyles.Add(new RowStyle(SizeType.Percent, 25));
                var label = StatusLabel();
                label.Text = names[i];
                label.ForeColor = Style.Muted;
                detail.Controls.Add(label, 0, i);
                detail.Controls.Add(values[i], 1, i);
            }
            layout.Controls.Add(detail, 0, 4);
            notice.Dock = DockStyle.Fill;
            notice.AutoSize = false;
            notice.AutoEllipsis = true;
            notice.Margin = new Padding(0, 5, 0, 0);
            layout.Controls.Add(notice, 0, 5);
        }

        private TableLayoutPanel ModeCard(Mode mode, out Button button, Padding margin)
        {
            var card = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2, BackColor = Style.Surface,
                Padding = new Padding(10), Margin = margin };
            card.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            card.RowStyles.Add(new RowStyle(SizeType.Absolute, 32));
            button = Style.Button(NameOf(mode), delegate { Manual(mode); });
            button.Font = Style.Font(21, FontStyle.Bold);
            button.AutoSize = false;
            button.Dock = DockStyle.Fill;
            button.Margin = new Padding(0, 0, 0, 7);
            card.Controls.Add(button, 0, 0);
            var settings = Style.Button("配置" + NameOf(mode), delegate { OpenProfile(mode); });
            settings.Dock = DockStyle.Fill;
            settings.Margin = Padding.Empty;
            card.Controls.Add(settings, 0, 1);
            return card;
        }

        private static Label StatusLabel()
        {
            return new Label { Dock = DockStyle.Fill, AutoEllipsis = true, TextAlign = ContentAlignment.MiddleLeft,
                Margin = Padding.Empty, ForeColor = Style.Text, UseMnemonic = false };
        }

        private void Manual(Mode mode)
        {
            if (engine.Current != null && engine.Current.Rule != null)
            {
                confirming = true;
                try
                {
                    var answer = MessageBox.Show(this, "「" + engine.Current.Rule.Name + "」正在自动应用。\r\n\r\n确定切换到「" + NameOf(mode) +
                        "」？当前规则解除或命中另一条规则后，自动切换会恢复。", "确认手动切换", MessageBoxButtons.YesNo,
                        MessageBoxIcon.Question, MessageBoxDefaultButton.Button2);
                    if (answer != DialogResult.Yes) return;
                }
                finally { confirming = false; }
            }
            engine.SelectManually(config, mode);
            Save();
            ShowSelection(true);
        }

        private void OpenProfile(Mode mode)
        {
            using (var dialog = new ProfileWindow(NameOf(mode), audio, config.For(mode)))
            {
                if (dialog.ShowDialog(this) != DialogResult.OK) return;
                if (mode == Mode.Game) config.Game = dialog.Value;
                else config.Daily = dialog.Value;
                Save();
                Sync(true);
            }
        }

        private void OpenRules(object sender, EventArgs args)
        {
            using (var dialog = new RulesWindow(audio, config.Rules))
            {
                if (dialog.ShowDialog(this) != DialogResult.OK) return;
                config.Rules = dialog.Value;
                Save();
                Sync(true);
            }
        }

        private void OpenSettings(object sender, EventArgs args)
        {
            using (var dialog = new GeneralWindow(config))
            {
                var result = dialog.ShowDialog(this);
                if (result == DialogResult.Retry)
                {
                    ApplyImportedConfiguration(dialog.ImportedConfiguration);
                    return;
                }
                if (result != DialogResult.OK) return;
                config.DiscoverGames = dialog.DiscoverGames;
                if (dialog.ResetIgnored) { config.IgnoredGames.Clear(); asked.Clear(); }
                config.AfterRules = dialog.AfterRules;
                config.AutoSwitch = dialog.AutoSwitch;
                config.ShowRuleNotifications = dialog.ShowRuleNotifications;
                config.NotificationCorner = dialog.NotificationCorner;
                if (!config.ShowRuleNotifications) ClearRuleToast();
                Save();
                Sync(true);
            }
        }

        private void ApplyImportedConfiguration(Configuration imported)
        {
            imported.AutoUpdate = config.AutoUpdate;
            try { ConfigFile.Save(imported); }
            catch (Exception ex)
            {
                if (!(ex is IOException) && !(ex is UnauthorizedAccessException) && !(ex is System.Security.SecurityException)) throw;
                MessageBox.Show(this, "无法写入配置。当前使用的设置仍可继续使用。\r\n" + ex.Message,
                    "导入配置", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            if (prompt != null) prompt.Close();
            asked.Clear();
            config = imported;
            configNotice = null;
            engine = new RuleEngine();
            candidate = null;
            candidateTicks = 0;
            last = null;
            ClearRuleToast();
            Sync(true);
            MessageBox.Show(this, "已导入配置和 " + config.Rules.Count + " 条进程规则。", "导入配置",
                MessageBoxButtons.OK, MessageBoxIcon.Information);
        }

        private void Save()
        {
            try { ConfigFile.Save(config); configNotice = null; }
            catch (Exception ex)
            {
                if (!(ex is IOException) && !(ex is UnauthorizedAccessException)) throw;
                configNotice = "设置保存失败，本次运行仍可使用。";
            }
        }

        private void Sync(bool refresh)
        {
            try
            {
                ISet<string> running;
                ProgramRule match = processes.Match(config, out running);
                if (RuleId(match) != RuleId(candidate)) { candidate = match; candidateTicks = 1; }
                else if (candidateTicks < 2) candidateTicks++;
                if (refresh || candidateTicks >= 2) engine.SetMatch(config, match, running);
                monitorNotice = null;
            }
            catch (Win32Exception) { monitorNotice = "Windows 进程列表暂时不可用，稍后重试。"; }
            if (engine.Current == null) engine.Resolve(config);
            ShowSelection(false);
        }

        private void ShowSelection(bool alwaysApply)
        {
            var selected = engine.Current;
            bool changed = last == null || last.Mode != selected.Mode || last.Retained != selected.Retained ||
                RuleId(last.Rule) != RuleId(selected.Rule) || DeviceId(last.Profile.Output) != DeviceId(selected.Profile.Output) ||
                DeviceId(last.Profile.Input) != DeviceId(selected.Profile.Input) || last.Profile.Statistics != selected.Profile.Statistics ||
                last.Profile.Replay != selected.Profile.Replay;
            ProgramRule previousRule = last == null ? null : last.Rule;
            last = selected;
            if (changed || alwaysApply)
            {
                generation++;
                ClearRuleToast();
                if (!alwaysApply && config.ShowRuleNotifications && (selected.Rule != null || previousRule != null))
                {
                    toastCause = selected.Rule != null ? "命中规则 · " + RuleName(selected.Rule) : "规则解除 · " + RuleName(previousRule);
                    toastScreen = Screen.FromHandle(WindowsProcesses.ActiveWindow());
                    toastReading = true;
                }
                target = selected.Retained ? new Profile() : selected.Profile;
                statsResult = replayResult = null;
                nextNvidia = DateTime.MinValue;
                UpdateAudio(true);
                UpdateRuleToast();
                TryNvidia();
            }
            string reason = selected.Rule != null ? (engine.WaitingForExit ? "等待进程退出 · " : "进程规则 · ") + selected.Rule.Name : selected.Retained ? "已保留上一条规则的状态" :
                engine.Match != null ? "手动覆盖 · " + engine.Match.Name : config.AutoSwitch ? "自动规则已启用" : "自动规则已暂停";
            current.Text = "当前：" + NameOf(selected.Mode) + "   |   " + reason;
            UpdateButton(game, selected.Mode == Mode.Game, Style.Game);
            UpdateButton(daily, selected.Mode == Mode.Daily, Style.Daily);
            notice.Text = configNotice ?? monitorNotice ?? "关闭窗口后，软件仍会在系统托盘运行。";
        }

        private static string DeviceId(DeviceChoice device) { return device == null ? null : device.Id; }
        private static string RuleId(ProgramRule rule) { return rule == null ? null : rule.Id; }
        private static string RuleName(ProgramRule rule) { return String.IsNullOrWhiteSpace(rule.Name) ? rule.Executable : rule.Name; }
        private static string NameOf(Mode mode) { return mode == Mode.Game ? "游戏模式" : "日常模式"; }

        private static void UpdateButton(Button button, bool active, Color accent)
        {
            button.BackColor = active ? accent : Style.Raised;
            button.ForeColor = active ? Style.Background : accent;
        }

        private void UpdateAudio(bool force)
        {
            if (target == null) return;
            nextAudio = DateTime.UtcNow.AddSeconds(3);
            outputResult = RefreshAudio(AudioFlow.Playback, target.Output, outputResult, force);
            inputResult = RefreshAudio(AudioFlow.Recording, target.Input, inputResult, force);
            output.Text = outputResult.Text;
            input.Text = inputResult.Text;
        }

        private AudioResult RefreshAudio(AudioFlow flow, DeviceChoice device, AudioResult previous, bool force)
        {
            if (force || previous == null || previous.Retry) return audio.Apply(flow, device);
            try
            {
                if (device != null && !String.IsNullOrEmpty(device.Id) && !audio.Devices(flow).Any(item =>
                    String.Equals(item.Id, device.Id, StringComparison.OrdinalIgnoreCase)))
                    return new AudioResult("等待连接 · " + device, true);
            }
            catch (COMException) { return new AudioResult("音频服务暂时不可用，正在重试", true); }
            return previous;
        }

        private async void TryNvidia()
        {
            if (target == null || exiting || IsDisposed) return;
            stats.Text = OverlayText(target.Statistics, statsResult);
            replay.Text = OverlayText(target.Replay, replayResult);
            if (nvidiaBusy || DateTime.UtcNow < nextNvidia) return;
            Setting statistics = Waiting(target.Statistics, statsResult) ? target.Statistics : Setting.Keep;
            Setting instantReplay = Waiting(target.Replay, replayResult) ? target.Replay : Setting.Keep;
            if (!toastReading && !NvidiaOverlay.IsTarget(statistics) && !NvidiaOverlay.IsTarget(instantReplay)) return;

            int revision = generation;
            nvidiaBusy = true;
            try
            {
                var result = await NvidiaOverlay.Apply(statistics, instantReplay, toastCause != null, delegate { return revision == generation && !exiting; });
                if (revision == generation && !exiting && !IsDisposed)
                {
                    if (result[0] != null && (NvidiaOverlay.IsTarget(statistics) || !NvidiaOverlay.IsTarget(target.Statistics))) statsResult = result[0];
                    if (result[1] != null && (NvidiaOverlay.IsTarget(instantReplay) || !NvidiaOverlay.IsTarget(target.Replay))) replayResult = result[1];
                    toastReading = false;
                    nextNvidia = DateTime.UtcNow.AddSeconds(12);
                    UpdateRuleToast();
                }
            }
            finally { nvidiaBusy = false; }
            TryNvidia();
        }

        private static bool Waiting(Setting setting, NvidiaResult result)
        { return NvidiaOverlay.IsTarget(setting) && (result == null || result.Retry); }

        private static string OverlayText(Setting setting, NvidiaResult result)
        { return !NvidiaOverlay.IsTarget(setting) ? "保持不变" : result == null ? "正在联系 NVIDIA App…" : result.Text; }

        private void ClearRuleToast()
        {
            toastCause = toastSignature = null;
            toastReading = false;
            if (toast != null) toast.Dismiss();
        }

        private void UpdateRuleToast()
        {
            if (toastCause == null || exiting || IsDisposed) return;
            bool outputRequested = !String.IsNullOrEmpty(DeviceId(target.Output));
            bool inputRequested = !String.IsNullOrEmpty(DeviceId(target.Input));
            int failed = (outputRequested && !outputResult.Applied ? 1 : 0) + (inputRequested && !inputResult.Applied ? 1 : 0);
            int applied = (outputRequested && outputResult.Applied ? 1 : 0) + (inputRequested && inputResult.Applied ? 1 : 0);
            int uncertain = 0;
            CountOverlay(target.Statistics, statsResult, ref failed, ref applied, ref uncertain);
            CountOverlay(target.Replay, replayResult, ref failed, ref applied, ref uncertain);
            string outcome = toastReading ? (last.Retained ? "正在读取保留状态" : "正在确认切换") : last.Retained ? "已保留状态" :
                failed > 0 ? (applied > 0 ? "部分切换成功" : uncertain > 0 ? "切换未完成" : "切换未成功") :
                uncertain > 0 ? "部分状态未确认" : "切换成功";
            string title = outcome + " · " + NameOf(last.Mode);
            string[] steps = { outputResult.Text, inputResult.Text, ToastOverlay(target.Statistics, statsResult), ToastOverlay(target.Replay, replayResult) };
            string signature = title + "\n" + String.Join("\n", steps);
            if (signature == toastSignature) return;
            toastSignature = signature;

            steps[0] = ToastAudio(AudioFlow.Playback, outputRequested, outputResult);
            steps[1] = ToastAudio(AudioFlow.Recording, inputRequested, inputResult);
            if (toast == null) toast = new RuleToast();
            toast.Present(toastScreen, config.NotificationCorner, title, toastCause, steps, toastReading, failed > 0 || uncertain > 0);
        }

        private string ToastAudio(AudioFlow flow, bool requested, AudioResult result)
        {
            if (requested && result.Applied) return result.Text;
            string actual = audio.DescribeDefault(flow);
            if (!requested) return actual + " · 保持不变";
            return result.Text + " · 当前 " + actual;
        }

        private static void CountOverlay(Setting setting, NvidiaResult result, ref int failed, ref int applied, ref int uncertain)
        {
            if (!NvidiaOverlay.IsTarget(setting)) return;
            if (result == null) { uncertain++; return; }
            if (result.Enabled == (setting == Setting.On)) applied++;
            else if (!result.Accepted || result.Enabled.HasValue) failed++;
            else uncertain++;
        }

        private string ToastOverlay(Setting setting, NvidiaResult result)
        {
            if (result == null && toastReading) return "正在读取 NVIDIA 状态…";
            string state = result != null && result.Enabled.HasValue ? (result.Enabled.Value ? "开启" : "关闭") : "状态未读取";
            if (!NvidiaOverlay.IsTarget(setting)) return "保持不变 · " + state;
            if (result == null) return state;
            return result.Enabled == (setting == Setting.On) ? state : state + " · " + result.Text;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && !released)
            {
                released = true;
                exiting = true;
                timer.Dispose();
                if (prompt != null) prompt.Dispose();
                if (pendingUpdate != null) pendingUpdate.Dispose();
                tray.Visible = false;
                tray.ContextMenuStrip.Dispose();
                tray.Dispose();
                if (toast != null) toast.Dispose();
                audio.Dispose();
                if (icon != null) icon.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
