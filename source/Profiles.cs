using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Web.Script.Serialization;

namespace ModeSwitch
{
    internal enum Mode { Daily, Game }
    internal enum ModeSource { Manual, Game, Daily }
    internal enum ExitAction { Manual, Daily, Game, Keep }
    internal enum ProcessExit { FollowGlobal, RestoreDefault, Keep }
    internal enum ToastCorner { TopRight, TopLeft, BottomRight, BottomLeft }
    internal enum Trigger { Running, Foreground }
    internal enum Setting { Inherit, Keep, On, Off }

    internal sealed class DeviceChoice
    {
        public string Id { get; set; }
        public string Name { get; set; }
        public override string ToString() { return Name ?? Id ?? ""; }
    }

    internal sealed class Profile
    {
        public DeviceChoice Output { get; set; }
        public DeviceChoice Input { get; set; }
        public Setting Statistics { get; set; }
        public Setting Replay { get; set; }
    }

    internal sealed class ProgramRule
    {
        public string Id { get; set; }
        public string Name { get; set; }
        public string Executable { get; set; }
        public bool Enabled { get; set; }
        public Trigger Trigger { get; set; }
        public ModeSource Source { get; set; }
        public Profile Overrides { get; set; }
        public ProcessExit OnExit { get; set; }

        internal static ProgramRule Create()
        {
            return new ProgramRule { Id = Guid.NewGuid().ToString("N"), Enabled = true, Source = ModeSource.Game, Overrides = new Profile() };
        }
    }

    internal sealed class Configuration
    {
        public Mode ManualMode { get; set; }
        public ExitAction AfterRules { get; set; }
        public bool AutoSwitch { get; set; }
        public bool ShowRuleNotifications { get; set; }
        public DisplayLanguage Language { get; set; }
        public bool ShowPopups { get; set; }
        public bool ShowDiscoveryPopup { get; set; }
        public bool ShowManualPopup { get; set; }
        public bool ShowUpdatePopup { get; set; }
        public bool ShowErrorPopup { get; set; }
        public bool ShowInformationPopup { get; set; }
        public ToastCorner NotificationCorner { get; set; }
        public bool AutoUpdate { get; set; }
        public bool DiscoverGames { get; set; }
        public List<string> IgnoredGames { get; set; }
        public Profile Daily { get; set; }
        public Profile Game { get; set; }
        public List<ProgramRule> Rules { get; set; }

        public Configuration()
        {
            AutoSwitch = true;
            DiscoverGames = true;
            IgnoredGames = new List<string>();
            ShowRuleNotifications = true;
            ShowPopups = ShowDiscoveryPopup = ShowManualPopup = ShowUpdatePopup = ShowErrorPopup = ShowInformationPopup = true;
            Daily = new Profile();
            Game = new Profile();
            Rules = new List<ProgramRule>();
        }

        internal Profile For(Mode mode) { return mode == Mode.Game ? Game : Daily; }
    }

    internal static class ConfigFile
    {
        internal static readonly string Location = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ModeSwitch", "settings.json");

        internal static Configuration Load(out string notice, string path=null)
        {
            path=path??Location;
            notice = null;
            if (!File.Exists(path)) return new Configuration();
            try
            {
                return Read(path);
            }
            catch (Exception ex)
            {
                if (!IsConfigurationError(ex)) throw;
                try
                {
                    Configuration backup = Read(path + ".bak");
                    notice = L.T("配置文件无法读取，已加载上次保存的副本。", "Could not read settings. Loaded the last saved backup.");
                    return backup;
                }
                catch (Exception backupError)
                {
                    if (!IsConfigurationError(backupError)) throw;
                    notice = L.T("配置文件无法读取，已加载初始设置。", "Could not read settings. Loaded defaults.");
                    return new Configuration();
                }
            }
        }

        private static bool IsConfigurationError(Exception ex)
        {
            return ex is IOException || ex is InvalidDataException || ex is UnauthorizedAccessException ||
                ex is InvalidOperationException || ex is ArgumentException;
        }

        private static Configuration Read(string path)
        {
            var data = new JavaScriptSerializer().Deserialize<Configuration>(File.ReadAllText(path));
            Validate(data);
            return data;
        }

        internal static void Validate(Configuration data)
        {
            if (data == null || !Valid(data.Daily) || !Valid(data.Game) || data.Rules == null ||
                !Enum.IsDefined(typeof(Mode), data.ManualMode) || !Enum.IsDefined(typeof(ExitAction), data.AfterRules) ||
                !Enum.IsDefined(typeof(ToastCorner), data.NotificationCorner) || !Enum.IsDefined(typeof(DisplayLanguage),data.Language))
                throw new InvalidDataException(L.T("模式或全局设置无效。", "Invalid profile or global settings."));
            if (data.IgnoredGames == null) data.IgnoredGames = new List<string>();
            data.IgnoredGames = data.IgnoredGames.Where(x => !String.IsNullOrWhiteSpace(x)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            ValidateRules(data.Rules);
        }

        internal static void ValidateRules(List<ProgramRule> rules)
        {
            if (rules == null) throw new InvalidDataException(L.T("文件缺少规则列表。", "The file has no rule list."));
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (ProgramRule rule in rules)
            {
                if (rule == null || !Valid(rule.Overrides) || String.IsNullOrWhiteSpace(rule.Id) || !seen.Add(rule.Id) ||
                    String.IsNullOrWhiteSpace(rule.Executable) || rule.Executable.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 ||
                    !rule.Executable.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) || !Enum.IsDefined(typeof(Trigger), rule.Trigger) ||
                    !Enum.IsDefined(typeof(ModeSource), rule.Source) || !Enum.IsDefined(typeof(ProcessExit), rule.OnExit))
                    throw new InvalidDataException(L.T("规则无效或包含重复的规则标识。", "Invalid rules or duplicate rule IDs."));
            }
        }

        private static bool Valid(Profile profile)
        { return profile != null && Enum.IsDefined(typeof(Setting), profile.Statistics) && Enum.IsDefined(typeof(Setting), profile.Replay); }

        internal static void Save(Configuration configuration, string path=null)
        {
            path=path??Location;
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            string temporary = path + ".tmp";
            File.WriteAllText(temporary, new JavaScriptSerializer().Serialize(configuration), new UTF8Encoding(false));
            if (File.Exists(path)) File.Replace(temporary, path, path + ".bak");
            else File.Move(temporary, path);
        }
    }

    internal sealed class Selection
    {
        internal readonly Mode Mode;
        internal readonly Profile Profile;
        internal readonly ProgramRule Rule;
        internal readonly bool Retained;

        internal Selection(Mode mode, Profile profile, ProgramRule rule, bool retained = false)
        {
            Mode = mode;
            Profile = profile;
            Rule = rule;
            Retained = retained;
        }
    }

    internal sealed class RuleEngine
    {
        internal ProgramRule Match { get; private set; }
        internal Selection Current { get; private set; }
        internal bool WaitingForExit { get; private set; }
        private string suppressed;
        private ProgramRule appliedRule;
        private bool restingAfterRule;
        private ProcessExit exitPolicy;

        internal void ResumeEditedRule(string id)
        {
            if(suppressed==id) suppressed=null;
        }

        internal void SetMatch(Configuration config, ProgramRule match, ISet<string> running)
        {
            ProgramRule previous = Match;
            if ((previous == null ? null : previous.Id) != (match == null ? null : match.Id))
                suppressed = null;
            Match = match;
            WaitingForExit = false;

            if (match != null)
            {
                restingAfterRule = false;
            }
            else if (appliedRule != null || previous != null)
            {
                ProgramRule rule = config.AutoSwitch && appliedRule != null
                    ? config.Rules.FirstOrDefault(item => item.Enabled && item.Id == appliedRule.Id &&
                        String.Equals(item.Executable, appliedRule.Executable, StringComparison.OrdinalIgnoreCase))
                    : null;
                exitPolicy = rule == null ? ProcessExit.FollowGlobal : rule.OnExit;
                if (exitPolicy != ProcessExit.FollowGlobal && running.Contains(rule.Executable))
                {
                    WaitingForExit = true;
                    return;
                }
                restingAfterRule = true;
                appliedRule = null;
            }
            Resolve(config);
        }

        internal void SelectManually(Configuration config, Mode mode)
        {
            config.ManualMode = mode;
            suppressed = Match == null ? null : Match.Id;
            WaitingForExit = false;
            appliedRule = null;
            restingAfterRule = false;
            Resolve(config);
        }

        internal void Resolve(Configuration config)
        {
            if (Match != null && Match.Id != suppressed)
            {
                appliedRule = Match;
                Mode mode = Match.Source == ModeSource.Manual ? config.ManualMode :
                    Match.Source == ModeSource.Game ? Mode.Game : Mode.Daily;
                Profile basis = config.For(mode);
                Profile o = Match.Overrides;
                Current = new Selection(mode, new Profile {
                    Output = ResolveDevice(o.Output, basis.Output),
                    Input = ResolveDevice(o.Input, basis.Input),
                    Statistics = o.Statistics == Setting.Inherit ? basis.Statistics : o.Statistics,
                    Replay = o.Replay == Setting.Inherit ? basis.Replay : o.Replay
                }, Match);
                return;
            }
            ExitAction exit = config.AfterRules;
            if (exitPolicy == ProcessExit.Keep) exit = ExitAction.Keep;
            if (exitPolicy == ProcessExit.RestoreDefault && exit == ExitAction.Keep) exit = ExitAction.Manual;
            if (restingAfterRule && exit == ExitAction.Keep && Current != null)
            {
                Current = new Selection(Current.Mode, Current.Profile, null, true);
                return;
            }
            Mode fallback = config.ManualMode;
            if (restingAfterRule && exit == ExitAction.Game) fallback = Mode.Game;
            if (restingAfterRule && exit == ExitAction.Daily) fallback = Mode.Daily;
            Current = new Selection(fallback, config.For(fallback), null);
        }

        private static DeviceChoice ResolveDevice(DeviceChoice choice, DeviceChoice basis)
        {
            if (choice == null) return basis;
            return String.IsNullOrEmpty(choice.Id) ? null : choice;
        }
    }
}
