using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Web.Script.Serialization;
using System.Windows.Forms;

namespace ModeSwitch
{
    internal static class ConfigurationTransfer
    {
        private const string SettingsFormat = "ModeSwitch.Configuration";
        private const string RulesFormat = "ModeSwitch.Rules";
        private const int Schema = 1;
        private const int MaxBytes = 2 * 1024 * 1024;

        internal static Configuration ReadConfiguration(string path)
        {
            var json = Serializer();
            var root = Read(path, json);
            object format;
            if (root.TryGetValue("Format", out format))
                root = RequireSection(root, SettingsFormat, "Configuration") as Dictionary<string, object>;
            if (root == null || !root.ContainsKey("Daily") || !root.ContainsKey("Game") || !root.ContainsKey("Rules"))
                throw new InvalidDataException(L.T("文件缺少模式或规则。", "The file is missing profiles or rules."));
            var config = json.ConvertToType<Configuration>(root);
            ConfigFile.Validate(config);
            return config;
        }

        internal static List<ProgramRule> ReadRules(string path)
        {
            var json = Serializer();
            object data = RequireSection(Read(path, json), RulesFormat, "Rules");
            var rules = json.ConvertToType<List<ProgramRule>>(data);
            ConfigFile.ValidateRules(rules);
            return rules;
        }

        internal static List<ProgramRule> MergeRules(List<ProgramRule> existing, List<ProgramRule> imported)
        {
            var merged = new List<ProgramRule>(existing);
            var positions = new Dictionary<string, int>(StringComparer.Ordinal);
            for (int i = 0; i < merged.Count; i++) positions.Add(merged[i].Id, i);
            foreach (ProgramRule rule in imported)
            {
                int position;
                if (positions.TryGetValue(rule.Id, out position)) merged[position] = rule;
                else merged.Add(rule);
            }
            return merged;
        }

        internal static void WriteConfiguration(string path, Configuration config)
        { Write(path, new { Format = SettingsFormat, Version = Schema, Configuration = config }); }

        internal static void WriteRules(string path, List<ProgramRule> rules)
        { Write(path, new { Format = RulesFormat, Version = Schema, Rules = rules }); }

        private static JavaScriptSerializer Serializer()
        { return new JavaScriptSerializer { MaxJsonLength = MaxBytes, RecursionLimit = 32 }; }

        private static Dictionary<string, object> Read(string path, JavaScriptSerializer json)
        {
            using (var stream = File.OpenRead(path))
            {
                if (stream.Length > MaxBytes) throw new InvalidDataException(L.T("文件超过 2 MB。", "The file exceeds 2 MB."));
                using (var reader = new StreamReader(stream, new UTF8Encoding(false, true), true))
                {
                    var root = json.DeserializeObject(reader.ReadToEnd()) as Dictionary<string, object>;
                    if (root == null) throw new InvalidDataException(L.T("请选择 ModeSwitch 导出的 JSON 文件。", "Choose a JSON file exported by ModeSwitch."));
                    return root;
                }
            }
        }

        private static object RequireSection(Dictionary<string, object> root, string format, string section)
        {
            object actualFormat, version, data;
            if (!root.TryGetValue("Format", out actualFormat) || !Object.Equals(actualFormat, format))
                throw new InvalidDataException(L.T("请选择对应的 ModeSwitch 文件。完整配置和规则文件有各自的导入入口。", "Choose the corresponding ModeSwitch file. Rules and full settings have separate import options."));
            if (!root.TryGetValue("Version", out version) || !Object.Equals(version, Schema))
                throw new InvalidDataException(L.T("此版本无法读取该文件格式。", "This version cannot read that file format."));
            if (!root.TryGetValue(section, out data) || data == null) throw new InvalidDataException(L.T("文件缺少所需数据。", "The file is missing required data."));
            return data;
        }

        private static void Write(string path, object data)
        {
            var bytes = new UTF8Encoding(false).GetBytes(Serializer().Serialize(data));
            if (bytes.Length > MaxBytes) throw new InvalidDataException(L.T("导出文件超过 2 MB。", "The export exceeds 2 MB."));
            string temporary = Path.Combine(Path.GetDirectoryName(path), Guid.NewGuid().ToString("N") + ".tmp");
            try
            {
                File.WriteAllBytes(temporary, bytes);
                if (File.Exists(path)) File.Replace(temporary, path, null);
                else File.Move(temporary, path);
            }
            finally { if (File.Exists(temporary)) File.Delete(temporary); }
        }
    }

    internal static class TransferDialog
    {
        private static string Filter { get { return L.T("JSON 文件 (*.json)|*.json", "JSON files (*.json)|*.json"); } }

        internal static T Import<T>(IWin32Window owner, string title, Func<string, T> read) where T : class
        {
            using (var dialog = new OpenFileDialog { Title = title, Filter = Filter, CheckFileExists = true, RestoreDirectory = true })
            {
                if (dialog.ShowDialog(owner) != DialogResult.OK) return null;
                try { return read(dialog.FileName); }
                catch (Exception ex)
                {
                    if (!IsFileError(ex)) throw;
                    Notices.Report(owner,NoticeKind.Error,title,L.T("无法导入该文件。\r\n", "Could not import the file.\r\n") + ex.Message);
                    return null;
                }
            }
        }

        internal static void Export(IWin32Window owner, string title, string filename, Action<string> write)
        {
            using (var dialog = new SaveFileDialog { Title = title, Filter = Filter, FileName = filename,
                DefaultExt = "json", AddExtension = true, OverwritePrompt = true, RestoreDirectory = true })
            {
                if (dialog.ShowDialog(owner) != DialogResult.OK) return;
                try
                {
                    string destination = Path.GetFullPath(dialog.FileName);
                    string settings = Path.GetFullPath(ConfigFile.Location);
                    if (String.Equals(destination, settings, StringComparison.OrdinalIgnoreCase) ||
                        String.Equals(destination, settings + ".bak", StringComparison.OrdinalIgnoreCase) ||
                        String.Equals(destination, settings + ".tmp", StringComparison.OrdinalIgnoreCase))
                        throw new InvalidDataException(L.T("请选择另一个位置，当前配置文件由软件管理。", "Choose a different location. ModeSwitch manages the settings file."));
                    write(dialog.FileName);
                    Notices.Report(owner,NoticeKind.Information,title,L.T("已保存到\r\n", "Saved to\r\n") + dialog.FileName);
                }
                catch (Exception ex)
                {
                    if (!IsFileError(ex)) throw;
                    Notices.Report(owner,NoticeKind.Error,title,L.T("无法保存该文件。\r\n", "Could not save the file.\r\n") + ex.Message);
                }
            }
        }

        private static bool IsFileError(Exception ex)
        {
            return ex is IOException || ex is InvalidDataException || ex is UnauthorizedAccessException || ex is ArgumentException ||
                ex is InvalidOperationException || ex is InvalidCastException || ex is FormatException ||
                ex is OverflowException || ex is System.Security.SecurityException;
        }
    }
}
