using Microsoft.Win32;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

[assembly: AssemblyTitle("ModeSwitch 安装程序")]
[assembly: AssemblyProduct("ModeSwitch")]
[assembly: AssemblyVersion("1.3.0.0")]
[assembly: AssemblyFileVersion("1.3.0.0")]

namespace ModeSwitchInstaller
{
    internal static class Setup
    {
        private const string Product = "ModeSwitch";
        private const string AppMutex = @"Local\ModeSwitch.Application.5368D9B5";
        private const string SetupMutex = @"Local\ModeSwitch.Setup.5368D9B5";
        private static readonly Version Release = typeof(Setup).Assembly.GetName().Version;

        [STAThread]
        private static void Main(string[] args)
        {
            Application.EnableVisualStyles();
            string current = Application.ExecutablePath;
            try
            {
                int parent;
                if (args.Length == 3 && args[0] == "--finish-uninstall" && Int32.TryParse(args[1], out parent) && IsTemporaryWorker(current))
                {
                    FinishUninstall(parent, current, args[2]);
                    return;
                }
                if (args.Length == 2 && (args[0] == "--apply-update" || args[0] == "--auto-update") &&
                    Int32.TryParse(args[1],out parent) && parent > 0)
                {
                    UpdateInPlace(current,parent,args[0] == "--apply-update");
                    return;
                }
                using (Mutex gate = EnterSetup())
                {
                    if (args.Length == 1 && args[0] == "--uninstall") RequestUninstall(current);
                    else if (args.Length == 0) Install(current);
                }
            }
            catch (Exception ex) { Show(ex.Message, MessageBoxIcon.Error); }
        }

        private static void UpdateInPlace(string source, int parent, bool reopen)
        {
            try
            {
                using (var caller = Process.GetProcessById(parent))
                    if (!caller.WaitForExit(30000)) throw new IOException("ModeSwitch 仍在运行，请退出后重试。");
            }
            catch (ArgumentException) { }
            using (var gate = EnterSetup())
            {
                var paths = InstallRegistration.Read();
                if (paths == null) throw new IOException("没有找到安装记录。请直接运行安装程序，选择安装目录。");
                if (ApplicationRunning()) throw new IOException("ModeSwitch 已重新启动。请退出后重试。");
                var installed = InstalledVersion(paths.App);
                if (installed != null && installed >= Release) return;
                InstallFiles(source, paths, paths, () => InstallRegistration.Write(paths, Release));
                if (reopen) Process.Start(new ProcessStartInfo(paths.App) { UseShellExecute = true, WorkingDirectory = paths.Folder });
            }
        }

        private static void Install(string source)
        {
            var previous = InstallRegistration.Read();
            Version installed = previous == null ? null : InstalledVersion(previous.App);
            if (installed != null && installed > Release)
            {
                Show("已安装更新版本 " + installed.ToString(3) + "。请使用对应版本的安装包。", MessageBoxIcon.Warning);
                return;
            }
            InstallPaths paths;
            using (var dialog = new LocationDialog(previous, Release, delegate(InstallPaths target)
            {
                if (ApplicationRunning()) throw new InvalidOperationException("请先在系统托盘右键 ModeSwitch，选择「退出」，然后再点安装按钮。");
                InstallFiles(source, target, previous, () => InstallRegistration.Write(target, Release));
            }))
            {
                if (dialog.ShowDialog() != DialogResult.OK) return;
                paths = dialog.Selected;
            }
            if (Confirm("ModeSwitch 已安装到\r\n" + paths.Folder + "\r\n\r\n现在打开 ModeSwitch？"))
                Process.Start(new ProcessStartInfo(paths.App) { UseShellExecute = true, WorkingDirectory = paths.Folder });
        }

        private static void RequestUninstall(string source)
        {
            var active = InstallRegistration.Read();
            if (active == null || !InstallPaths.Same(active.Maintenance, source))
                throw new InvalidOperationException("卸载程序的位置与当前安装记录不符。请从 Windows「已安装的应用」打开 ModeSwitch 的卸载入口。");
            if (!Confirm("卸载以下位置的 ModeSwitch？\r\n" + active.Folder + "\r\n\r\n模式与规则会保留。")) return;
            if (ApplicationRunning()) { Show("请先在系统托盘右键 ModeSwitch，选择「退出」，再卸载。", MessageBoxIcon.Warning); return; }
            string worker = Path.Combine(Path.GetTempPath(), "ModeSwitch-Uninstall-" + Guid.NewGuid().ToString("N") + ".exe");
            File.Copy(source, worker);
            try
            {
                using (Process current = Process.GetCurrentProcess())
                using (Process child = Process.Start(new ProcessStartInfo(worker, "--finish-uninstall " + current.Id + " \"" + active.Folder + "\"") { UseShellExecute = false }))
                {
                    if (child == null) throw new InvalidOperationException("无法启动卸载程序。");
                }
            }
            catch { File.Delete(worker); throw; }
        }

        private static void FinishUninstall(int parent, string worker, string expectedFolder)
        {
            try
            {
                try
                {
                    using (Process process = Process.GetProcessById(parent))
                        if (!process.WaitForExit(15000)) throw new InvalidOperationException("卸载程序仍在使用，请重试。");
                }
                catch (ArgumentException) { }
                using (Mutex gate = EnterSetup())
                {
                    if (ApplicationRunning()) throw new InvalidOperationException("请退出 ModeSwitch 后重新卸载。");
                    var paths = InstallRegistration.Read();
                    if (paths == null || !InstallPaths.Same(paths.Folder, expectedFolder))
                        throw new InvalidOperationException("程序安装位置已改变。请重新从「已安装的应用」打开卸载入口。");
                    RemoveFiles(paths, () => InstallRegistration.Remove(paths));
                }
                Show("ModeSwitch 已卸载。原有配置保留在此 Windows 用户账户中。", MessageBoxIcon.Information);
            }
            finally
            {
                try { File.Delete(worker); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }

        internal static void InstallFiles(string source, InstallPaths paths, InstallPaths previous, Action register)
        {
            bool sameFolder = previous != null && InstallPaths.Same(previous.Folder, paths.Folder);
            bool moving = previous != null && !sameFolder;
            if (previous != null) previous.CheckProgramFiles(true);
            if (!sameFolder) paths.CheckProgramFiles(false);
            if (moving && !Directory.Exists(Path.GetPathRoot(previous.Folder)))
                throw new IOException("原安装位置所在的磁盘暂时不可用。请连接该磁盘后再迁移。");
            bool newFolder = !Directory.Exists(paths.Folder);
            var files = new List<InstallFile>();
            bool committed = false;
            try
            {
                Directory.CreateDirectory(paths.Folder);
                Directory.CreateDirectory(Path.GetDirectoryName(paths.Shortcut));
                var app = new InstallFile(paths.App);
                files.Add(app);
                using (var embedded = typeof(Setup).Assembly.GetManifestResourceStream(Product + ".exe"))
                {
                    if (embedded == null) throw new InvalidDataException("安装包缺少应用程序。");
                    using (var copy = File.Create(app.Staged)) embedded.CopyTo(copy);
                }
                var maintenance = new InstallFile(paths.Maintenance);
                files.Add(maintenance);
                File.Copy(source, maintenance.Staged);
                var link = new InstallFile(paths.Shortcut);
                files.Add(link);
                CreateShortcut(link.Staged, paths.App, paths.Folder);
                if (moving)
                {
                    Withdraw(previous.App, files);
                    Withdraw(previous.Maintenance, files);
                }
                app.Publish(sameFolder);
                maintenance.Publish(sameFolder);
                link.Publish(true);
                register();
                committed = true;
            }
            catch (Exception ex)
            {
                var errors = new List<Exception> { ex };
                for (int i = files.Count - 1; i >= 0; i--)
                {
                    try { files[i].Rollback(); }
                    catch (Exception rollbackError) { errors.Add(rollbackError); }
                }
                if (errors.Count == 1) throw;
                throw new AggregateException("安装未完成。无法恢复的旧文件备份保留在安装文件夹中。", errors);
            }
            finally
            {
                foreach (InstallFile file in files) file.Clean(committed);
                if (!committed && newFolder) TryRemoveEmptyDirectory(paths.Folder);
                if (committed && moving && previous.RemoveEmptyFolder) TryRemoveEmptyDirectory(previous.Folder);
            }
        }

        internal static void RemoveFiles(InstallPaths paths, Action unregister)
        {
            paths.CheckProgramFiles(true);
            var files = new List<InstallFile>();
            bool committed = false;
            try
            {
                Withdraw(paths.App, files);
                Withdraw(paths.Shortcut, files);
                Withdraw(paths.Maintenance, files);
                unregister();
                committed = true;
            }
            finally
            {
                try
                {
                    if (!committed)
                        for (int i = files.Count - 1; i >= 0; i--) files[i].Rollback();
                }
                finally { foreach (var file in files) file.Clean(committed); }
            }
            if (paths.RemoveEmptyFolder) TryRemoveEmptyDirectory(paths.Folder);
        }

        private static void Withdraw(string path, List<InstallFile> files)
        {
            if (!File.Exists(path)) return;
            var file = new InstallFile(path);
            files.Add(file);
            file.Withdraw();
        }

        private static void TryRemoveEmptyDirectory(string path)
        {
            try { Directory.Delete(path, false); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        private static void CreateShortcut(string path, string target, string folder)
        {
            Type type = Type.GetTypeFromProgID("WScript.Shell", true);
            object shell = Activator.CreateInstance(type);
            try
            {
                object shortcut = shell.GetType().InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, shell, new object[] { path });
                try
                {
                    SetProperty(shortcut, "TargetPath", target);
                    SetProperty(shortcut, "WorkingDirectory", folder);
                    SetProperty(shortcut, "IconLocation", target + ",0");
                    shortcut.GetType().InvokeMember("Save", BindingFlags.InvokeMethod, null, shortcut, null);
                }
                finally { Marshal.ReleaseComObject(shortcut); }
            }
            finally { Marshal.ReleaseComObject(shell); }
        }

        private static void SetProperty(object target, string name, object value)
        { target.GetType().InvokeMember(name, BindingFlags.SetProperty, null, target, new[] { value }); }

        private static bool IsTemporaryWorker(string path)
        {
            return String.Equals(Path.GetFullPath(Path.GetDirectoryName(path)), Path.GetFullPath(Path.GetTempPath()).TrimEnd(Path.DirectorySeparatorChar),
                StringComparison.OrdinalIgnoreCase) && Path.GetFileName(path).StartsWith("ModeSwitch-Uninstall-", StringComparison.OrdinalIgnoreCase);
        }

        private static Version InstalledVersion(string path)
        {
            Version version;
            return File.Exists(path) && Version.TryParse(FileVersionInfo.GetVersionInfo(path).FileVersion, out version) ? version : null;
        }

        private static Mutex EnterSetup()
        {
            bool first;
            var gate = new Mutex(false, SetupMutex, out first);
            if (first) return gate;
            gate.Dispose();
            throw new InvalidOperationException("ModeSwitch 安装程序已在运行。");
        }

        private static bool ApplicationRunning()
        {
            try { using (Mutex mutex = Mutex.OpenExisting(AppMutex)) return true; }
            catch (WaitHandleCannotBeOpenedException) { return false; }
        }

        private static bool Confirm(string message)
        {
            return MessageBox.Show(message, Product, MessageBoxButtons.YesNo, MessageBoxIcon.Question,
                MessageBoxDefaultButton.Button2) == DialogResult.Yes;
        }

        private static void Show(string message, MessageBoxIcon icon)
        { MessageBox.Show(message, Product, MessageBoxButtons.OK, icon); }
    }

    internal sealed class InstallPaths
    {
        internal readonly string Folder, App, Maintenance, Shortcut;
        internal readonly bool RemoveEmptyFolder;

        internal InstallPaths(string folder, string shortcut, bool removeEmptyFolder)
        {
            Folder = Normalize(folder);
            App = Path.Combine(Folder, "ModeSwitch.exe");
            Maintenance = Path.Combine(Folder, "ModeSwitch-Uninstall.exe");
            Shortcut = shortcut;
            RemoveEmptyFolder = removeEmptyFolder;
        }

        internal static string DefaultFolder
        {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "ModeSwitch"); }
        }

        internal static string UserShortcut
        {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), "ModeSwitch.lnk"); }
        }

        internal static string Normalize(string input)
        {
            string path = Environment.ExpandEnvironmentVariables((input ?? "").Trim().Trim('"')).Replace('/', '\\');
            bool drive = path.Length >= 3 && Char.IsLetter(path[0]) && path[1] == ':' && path[2] == '\\';
            bool share = path.StartsWith(@"\\", StringComparison.Ordinal) && !path.StartsWith(@"\\?\", StringComparison.Ordinal) &&
                !path.StartsWith(@"\\.\", StringComparison.Ordinal);
            if ((!drive && !share) || path.Substring(drive ? 2 : 0).IndexOfAny(new[] { ':', '*', '?', '"', '<', '>', '|' }) >= 0)
                throw new ArgumentException(@"请输入完整的文件夹路径，例如 D:\Apps\ModeSwitch。");
            string full = Path.GetFullPath(path).TrimEnd('\\');
            if (Same(full, Path.GetPathRoot(path).TrimEnd('\\')))
                throw new ArgumentException("请选择磁盘里的一个文件夹。");
            if (File.Exists(full)) throw new IOException("该路径指向一个文件。请选择文件夹。");
            return full;
        }

        internal static bool Same(string a, string b)
        {
            return String.Equals(a, b, StringComparison.OrdinalIgnoreCase);
        }

        internal static bool IsProductFile(string path, bool installer)
        {
            if (!File.Exists(path)) return false;
            var info = FileVersionInfo.GetVersionInfo(path);
            return info.ProductName == "ModeSwitch" && info.FileDescription == (installer ? "ModeSwitch 安装程序" : "模式切换");
        }

        internal void CheckProgramFiles(bool registeredFolder)
        {
            foreach (string item in new[] { App, Maintenance })
            {
                if (Directory.Exists(item) || (File.Exists(item) && !(registeredFolder && IsProductFile(item, item == Maintenance))))
                    throw new IOException("此位置有同名文件或文件夹，无法安全继续。\r\n" + item);
            }
        }
    }

    internal sealed class InstallFile
    {
        private readonly string destination, backup;
        private bool published, backedUp;
        internal readonly string Staged;

        internal InstallFile(string destination)
        {
            this.destination = destination;
            string item = destination + "." + Guid.NewGuid().ToString("N");
            Staged = item + Path.GetExtension(destination);
            backup = item + ".bak";
        }

        internal void Withdraw()
        {
            File.Move(destination, backup);
            backedUp = true;
        }

        internal void Publish(bool allowReplacement)
        {
            if (allowReplacement && File.Exists(destination)) Withdraw();
            File.Move(Staged, destination);
            published = true;
        }

        internal void Rollback()
        {
            if (published) { File.Delete(destination); published = false; }
            if (backedUp) { File.Move(backup, destination); backedUp = false; }
        }

        internal void Clean(bool committed)
        {
            try
            {
                File.Delete(Staged);
                if (committed && backedUp) File.Delete(backup);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }

    internal static class InstallRegistration
    {
        private const string Entry = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\ModeSwitch";
        private const string Run = @"Software\Microsoft\Windows\CurrentVersion\Run";
        private const string Name = "ModeSwitch";

        private static string StartupCommand(InstallPaths paths) { return "\"" + paths.App + "\" --startup"; }

        internal static InstallPaths Read()
        {
            using (RegistryKey entry = Registry.CurrentUser.OpenSubKey(Entry))
            {
                string folder = entry == null ? null : entry.GetValue("InstallLocation") as string;
                if (!String.IsNullOrWhiteSpace(folder))
                    return new InstallPaths(folder, InstallPaths.UserShortcut, Object.Equals(entry.GetValue("RemoveEmptyFolder"), 1));
            }
            var legacy = new InstallPaths(InstallPaths.DefaultFolder, InstallPaths.UserShortcut, false);
            return InstallPaths.IsProductFile(legacy.Maintenance, true) && InstallPaths.IsProductFile(legacy.App, false) ? legacy : null;
        }

        internal static void Write(InstallPaths paths, Version release)
        {
            using (RegistryKey run = Registry.CurrentUser.CreateSubKey(Run))
            using (RegistryKey entry = Registry.CurrentUser.CreateSubKey(Entry))
            {
                var values = new Dictionary<string, object> {
                    { "DisplayName", Name }, { "DisplayVersion", release.ToString(3) }, { "Publisher", Name },
                    { "InstallLocation", paths.Folder }, { "DisplayIcon", "\"" + paths.App + "\",0" },
                    { "RemoveEmptyFolder", paths.RemoveEmptyFolder ? 1 : 0 },
                    { "UninstallString", "\"" + paths.Maintenance + "\" --uninstall" }, { "NoModify", 1 }, { "NoRepair", 1 }
                };
                var before = new Dictionary<string, object>();
                foreach (string key in values.Keys) before[key] = entry.GetValue(key);
                object startup = run.GetValue(Name);
                try
                {
                    foreach (var setting in values) entry.SetValue(setting.Key, setting.Value);
                    if (startup is string) run.SetValue(Name, StartupCommand(paths));
                }
                catch
                {
                    foreach (var setting in before)
                    {
                        if (setting.Value == null) entry.DeleteValue(setting.Key, false);
                        else entry.SetValue(setting.Key, setting.Value);
                    }
                    throw;
                }
            }
        }

        internal static void Remove(InstallPaths paths)
        {
            using (RegistryKey run = Registry.CurrentUser.OpenSubKey(Run, true))
            {
                string startup = run == null ? null : run.GetValue(Name) as string;
                bool removeStartup = String.Equals(startup, StartupCommand(paths), StringComparison.OrdinalIgnoreCase);
                if (removeStartup) run.DeleteValue(Name, false);
                try { Registry.CurrentUser.DeleteSubKey(Entry, false); }
                catch
                {
                    if (removeStartup) run.SetValue(Name, startup);
                    throw;
                }
            }
        }
    }
}
