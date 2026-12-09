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
        private readonly string configPath;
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

        internal MainWindow(bool startInTray, string configPath=null)
        {
            this.configPath=configPath;
            config = ConfigFile.Load(out configNotice,configPath);
            L.Use(config.Language);
            Notices.Preferences=config;
            UpdatePackage.CleanOld();
            Text = L.T("模式切换", "ModeSwitch");
            StartPosition = FormStartPosition.CenterScreen;
            ClientSize = new Size(870, 465);
            MinimumSize = new Size(790, 501);
            AutoScaleDimensions = new SizeF(96, 96);
            AutoScaleMode = AutoScaleMode.Dpi;
            Padding = new Padding(24);
            Font = Style.Font(10);
            BackColor = Style.Background;
            ForeColor = Style.Text;
            icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
            Icon = icon;
            Build();

            tray = new NotifyIcon { Icon = icon ?? SystemIcons.Application, Text = Text, ContextMenuStrip = TrayMenu() };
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

        private ContextMenuStrip TrayMenu()
        {
            var context = new ContextMenuStrip();
            context.Items.Add(L.T("打开模式切换", "Open ModeSwitch"), null, delegate { OpenWindow(); });
            context.Items.Add(L.T("游戏模式", "Gaming mode"), null, delegate { OpenWindow(); Manual(Mode.Game); });
            context.Items.Add(L.T("日常模式", "Daily mode"), null, delegate { OpenWindow(); Manual(Mode.Daily); });
            context.Items.Add(new ToolStripSeparator());
            var auto = new ToolStripMenuItem(L.T("自动进程规则", "Automatic process rules")) { Checked = config.AutoSwitch };
            context.Opening += delegate { auto.Checked = config.AutoSwitch; };
            auto.Click += delegate { config.AutoSwitch = !config.AutoSwitch; Save(); Sync(true); };
            context.Items.Add(auto);
            context.Items.Add(L.T("退出", "Exit"), null, delegate { if(UpdateAtExit()) { exiting = true; Close(); } });
            return context;
        }

        private void ApplyLanguage()
        {
            bool before=L.English;
            L.Use(config.Language);
            if(before==L.English) return;
            Notices.Clear(this);
            if(prompt!=null) { asked.Remove(prompt.Game.Key); prompt.Close(); }
            ClearRuleToast();
            Text=L.T("模式切换", "ModeSwitch");
            tray.Text=Text;
            var previous=tray.ContextMenuStrip;
            tray.ContextMenuStrip=TrayMenu();
            previous.Dispose();
            updateStatus=L.T("可拖入本地更新包，也可检查 GitHub 正式版。","Drop a local update or check GitHub for a stable release.");
            foreach(var label in new[]{current,notice,output,input,stats,replay}) label.Parent.Controls.Remove(label);
            foreach(Control child in Controls.Cast<Control>().ToArray()) child.Dispose();
            Build();
            // Keep the controller and current rule; refresh the localized readings.
            outputResult=inputResult=null;
            nextAudio=DateTime.MinValue;
            if(engine.Current!=null) ShowSelection(true);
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
            var title = Style.Label(L.T("模式切换", "ModeSwitch"));
            title.Margin = Padding.Empty;
            title.Font = Style.Font(21, FontStyle.Bold);
            header.Controls.Add(title, 0, 0);
            var navigation = Style.Buttons(Style.Button(L.T("运行中的程序","Running programs"), OpenRunningPrograms),
                Style.Button(L.T("进程规则", "Process rules"), OpenRules), Style.Button(L.T("设置", "Settings"), OpenSettings), Style.Button(L.T("软件更新", "Software update"), OpenUpdates));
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

            var detailTitle = Style.Label(L.T("本次应用", "Applied settings"));
            detailTitle.Font = Style.Font(10, FontStyle.Bold);
            detailTitle.Margin = new Padding(0, 13, 0, 0);
            layout.Controls.Add(detailTitle, 0, 3);
            var detail = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 4, BackColor = Style.Surface,
                Margin = Padding.Empty, Padding = new Padding(12, 6, 12, 6) };
            detail.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 126));
            detail.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            string[] names = { L.T("音频输出", "Audio output"), L.T("麦克风输入", "Microphone"), L.T("NVIDIA 数据统计", "NVIDIA statistics"), L.T("NVIDIA 即时重放", "NVIDIA Instant Replay") };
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
            var settings = Style.Button(L.T("配置", "Configure ") + NameOf(mode), delegate { OpenProfile(mode); });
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
                var message=String.Format(L.T("「{0}」正在自动应用。\r\n\r\n确定切换到「{1}」？命中规则改变后会恢复自动切换。",
                    "“{0}” is active.\r\n\r\nSwitch to “{1}”? Automatic switching resumes after the match changes."), engine.Current.Rule.Name,NameOf(mode));
                confirming=Notices.PopUp(NoticeKind.Manual);
                try { Notices.Confirm(this,NoticeKind.Manual,L.T("确认手动切换","Confirm manual switch"),message,()=>SetManualMode(mode)); }
                finally { confirming=false; }
                return;
            }
            SetManualMode(mode);
        }

        private void SetManualMode(Mode mode)
        {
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
                config.Language = dialog.Language;
                dialog.ApplyPopupSettings(config);
                ApplyLanguage();
                if(!config.ShowPopups || !config.ShowDiscoveryPopup)
                    if(prompt!=null) { asked.Remove(prompt.Game.Key); prompt.Close(); }
                config.NotificationCorner = dialog.NotificationCorner;
                if (!Notices.PopUp(NoticeKind.Result)) ClearRuleToast();
                Save();
                Sync(true);
            }
        }

        private void ApplyImportedConfiguration(Configuration imported)
        {
            imported.AutoUpdate = config.AutoUpdate;
            try { ConfigFile.Save(imported,configPath); }
            catch (Exception ex)
            {
                if (!(ex is IOException) && !(ex is UnauthorizedAccessException) && !(ex is System.Security.SecurityException)) throw;
                Notices.Report(this,NoticeKind.Error,L.T("导入配置","Import settings"),
                    L.T("无法写入配置。当前使用的设置仍可继续使用。\r\n","Could not save the imported settings. The current settings are still active.\r\n")+ex.Message);
                return;
            }
            if (prompt != null) prompt.Close();
            asked.Clear();
            config = imported;
            Notices.Preferences=config;
            configNotice = null;
            engine = new RuleEngine();
            ApplyLanguage();
            candidate = null;
            candidateTicks = 0;
            last = null;
            ClearRuleToast();
            Sync(true);
            Notices.Report(this,NoticeKind.Information,L.T("导入配置","Import settings"),String.Format(
                L.T("已导入配置和 {0} 条进程规则。","Imported settings and {0} process rules."),config.Rules.Count));
        }

        private void Save()
        {
            try { ConfigFile.Save(config,configPath); configNotice = null; }
            catch (Exception ex)
            {
                if (!(ex is IOException) && !(ex is UnauthorizedAccessException)) throw;
                configNotice = L.T("设置保存失败，本次运行仍可使用。", "Could not save settings. Changes apply for this session.");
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
            catch (Win32Exception) { monitorNotice = L.T("Windows 进程列表暂时不可用，稍后重试。", "The Windows process list is temporarily unavailable. Try again shortly."); }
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
                if (!alwaysApply && Notices.PopUp(NoticeKind.Result) && (selected.Rule != null || previousRule != null))
                {
                    toastCause = selected.Rule != null ? L.T("命中规则 · ", "Rule matched · ") + RuleName(selected.Rule) : L.T("规则解除 · ", "Rule ended · ") + RuleName(previousRule);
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
            string reason = selected.Rule != null ? (engine.WaitingForExit ? L.T("等待进程退出 · ", "Waiting for process exit · ") : L.T("进程规则 · ", "Process rule · ")) + selected.Rule.Name : selected.Retained ? L.T("已保留上一条规则的状态", "Previous rule state kept") :
                engine.Match != null ? L.T("手动覆盖 · ", "Manual override · ") + engine.Match.Name : config.AutoSwitch ? L.T("自动规则已启用", "Automatic rules enabled") : L.T("自动规则已暂停", "Automatic rules paused");
            current.Text = L.T("当前：", "Current: ") + NameOf(selected.Mode) + "   |   " + reason;
            UpdateButton(game, selected.Mode == Mode.Game, Style.Game);
            UpdateButton(daily, selected.Mode == Mode.Daily, Style.Daily);
            notice.Text = configNotice ?? monitorNotice ?? (DateTime.UtcNow<ruleSaveStatusUntil?ruleSaveStatus:null) ?? L.T("关闭窗口后，软件仍会在系统托盘运行。", "Closing the window keeps ModeSwitch in the system tray.");
        }

        private static string DeviceId(DeviceChoice device) { return device == null ? null : device.Id; }
        private static string RuleId(ProgramRule rule) { return rule == null ? null : rule.Id; }
        private static string RuleName(ProgramRule rule) { return String.IsNullOrWhiteSpace(rule.Name) ? rule.Executable : rule.Name; }
        private static string NameOf(Mode mode) { return mode == Mode.Game ? L.T("游戏模式", "Gaming mode") : L.T("日常模式", "Daily mode"); }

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
                    return new AudioResult(L.T("等待连接 · ", "Waiting for device · ") + device, true);
            }
            catch (COMException) { return new AudioResult(L.T("音频服务暂时不可用，正在重试", "Audio service unavailable; retrying"), true); }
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
        { return !NvidiaOverlay.IsTarget(setting) ? L.T("保持不变", "Keep current") : result == null ? L.T("正在联系 NVIDIA App…", "Contacting the NVIDIA app…") : result.Text; }

        private void ClearRuleToast()
        {
            toastCause = toastSignature = null;
            toastReading = false;
            if (toast != null) toast.Dismiss();
        }

        private void UpdateRuleToast()
        {
            if (toastCause == null || exiting || IsDisposed || !Notices.PopUp(NoticeKind.Result)) return;
            bool outputRequested = !String.IsNullOrEmpty(DeviceId(target.Output));
            bool inputRequested = !String.IsNullOrEmpty(DeviceId(target.Input));
            int failed = (outputRequested && !outputResult.Applied ? 1 : 0) + (inputRequested && !inputResult.Applied ? 1 : 0);
            int applied = (outputRequested && outputResult.Applied ? 1 : 0) + (inputRequested && inputResult.Applied ? 1 : 0);
            int uncertain = 0;
            CountOverlay(target.Statistics, statsResult, ref failed, ref applied, ref uncertain);
            CountOverlay(target.Replay, replayResult, ref failed, ref applied, ref uncertain);
            string outcome = toastReading ? (last.Retained ? L.T("正在读取保留状态", "Reading preserved state") : L.T("正在确认切换", "Verifying switch")) : last.Retained ? L.T("已保留状态", "State kept") :
                failed > 0 ? (applied > 0 ? L.T("部分切换成功", "Switch partially applied") : uncertain > 0 ? L.T("切换未完成", "Switch incomplete") : L.T("切换未成功", "Switch failed")) :
                uncertain > 0 ? L.T("部分状态未确认", "Some settings unverified") : L.T("切换成功", "Switch complete");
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
            if (!requested) return actual + L.T(" · 保持不变", " · unchanged");
            return result.Text + L.T(" · 当前 ", " · current: ") + actual;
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
            if (result == null && toastReading) return L.T("正在读取 NVIDIA 状态…", "Reading NVIDIA status…");
            string state = result != null && result.Enabled.HasValue ? (result.Enabled.Value ? L.T("开启", "On") : L.T("关闭", "Off")) : L.T("状态未读取", "State unavailable");
            if (!NvidiaOverlay.IsTarget(setting)) return L.T("保持不变 · ", "Unchanged · ") + state;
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
