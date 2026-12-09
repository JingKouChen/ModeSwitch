using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;
using Microsoft.Win32.SafeHandles;

namespace ModeSwitch
{
    internal sealed class DetectedGame
    {
        internal string Key, Title, Executable, Reason;
        internal IntPtr Window;
    }

    internal sealed class GameDiscovery
    {
        private static readonly Dictionary<string,string> Known = new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase) {
            {"VALORANT-Win64-Shipping.exe","VALORANT"}, {"TslGame.exe","PUBG"}, {"cs2.exe","Counter-Strike 2"},
            {"hoi4.exe","Hearts of Iron IV"}, {"Cities2.exe","Cities: Skylines II"} };
        private static readonly Regex Helper = new Regex(@"launcher|crash|reporter|helper|webview|overlay|editor|updater|bootstrap|unins|setup|anticheat|anti_cheat|battleye|dedicated|server|wallpaper(32|64)|^obs(32|64)$",RegexOptions.IgnoreCase);
        private readonly Dictionary<string,DetectedGame> cache = new Dictionary<string,DetectedGame>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string,DetectedGame> epic = new Dictionary<string,DetectedGame>(StringComparer.OrdinalIgnoreCase);
        private DateTime refresh;
        private bool cachedInEnglish;
        private static readonly uint Own = GetCurrentProcessId();

        internal List<DetectedGame> Scan()
        {
            var windows = new Dictionary<uint,IntPtr>();
            var active = WindowsProcesses.ActiveWindow();
            AddWindow(windows,active);
            EnumWindows(delegate(IntPtr hwnd, IntPtr arg) { AddWindow(windows,hwnd); return true; },IntPtr.Zero);
            if (DateTime.UtcNow >= refresh || cachedInEnglish!=L.English)
            {
                cachedInEnglish=L.English;
                refresh = DateTime.UtcNow.AddMinutes(3);
                cache.Clear(); epic.Clear();
                ReadEpic(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),@"Epic\EpicGamesLauncher\Data\Manifests"));
            }
            var result = new List<DetectedGame>();
            Dictionary<uint,string> fallback = null;
            foreach (var w in windows.OrderByDescending(x => x.Value == active))
            {
                string path = ImagePath(w.Key);
                DetectedGame game = null;
                if (path == null)
                {
                    if (fallback == null) fallback = WindowsProcesses.Snapshot();
                    string name;
                    if (fallback.TryGetValue(w.Key,out name)) game = FromKnown(name);
                }
                else if (!cache.TryGetValue(path,out game))
                {
                    try { game = Identify(path); }
                    catch (IOException) { }
                    catch (UnauthorizedAccessException) { }
                    cache[path] = game;
                }
                if (game == null || result.Any(g => g.Key == game.Key)) continue;
                result.Add(new DetectedGame { Key=game.Key, Title=game.Title, Executable=game.Executable, Reason=game.Reason, Window=w.Value });
            }
            return result;
        }

        private static DetectedGame FromKnown(string exe)
        {
            string title;
            return Known.TryGetValue(exe,out title) ? new DetectedGame { Key="known:"+exe.ToLowerInvariant(),Title=title,
                Executable=exe,Reason=L.T("已知游戏主程序", "Known game executable") } : null;
        }

        internal DetectedGame Identify(string path)
        {
            string exe = Path.GetFileName(path), stem = Path.GetFileNameWithoutExtension(path);
            if (!exe.EndsWith(".exe",StringComparison.OrdinalIgnoreCase) || Helper.IsMatch(stem)) return null;
            var known = FromKnown(exe);
            if (known != null) return known;
            DetectedGame registered;
            if (epic.TryGetValue(path,out registered)) return registered;
            var dir = new DirectoryInfo(Path.GetDirectoryName(path));
            bool unity = File.Exists(Path.Combine(dir.FullName,"UnityPlayer.dll")) && File.Exists(Path.Combine(dir.FullName,stem+"_Data","globalgamemanagers"));
            bool unreal = stem.EndsWith("-Win64-Shipping",StringComparison.OrdinalIgnoreCase) &&
                dir.Parent != null && dir.Parent.Parent != null && Directory.Exists(Path.Combine(dir.Parent.Parent.FullName,"Content","Paks"));
            bool steam = File.Exists(Path.Combine(dir.FullName,"steam_api64.dll")) || File.Exists(Path.Combine(dir.FullName,"steam_api.dll"));
            if (!unity && !unreal && !steam) return null;
            for (var app = dir; app != null && app.Parent != null; app = app.Parent)
            {
                var common = app.Parent;
                if (!common.Name.Equals("common",StringComparison.OrdinalIgnoreCase) || common.Parent == null ||
                    !common.Parent.Name.Equals("steamapps",StringComparison.OrdinalIgnoreCase)) continue;
                foreach (var file in common.Parent.EnumerateFiles("appmanifest_*.acf"))
                {
                    if (file.Length > 1048576) continue;
                    string data = File.ReadAllText(file.FullName);
                    if (!String.Equals(Vdf(data,"installdir"),app.Name,StringComparison.OrdinalIgnoreCase)) continue;
                    string id=Vdf(data,"appid"), title=Vdf(data,"name");
                    if (id=="431960" || !Regex.IsMatch(id,@"^\d{1,12}$")) return null;
                    return new DetectedGame {Key="steam:"+id, Title=String.IsNullOrWhiteSpace(title)?stem:title, Executable=exe,
                        Reason=L.T("Steam 安装清单和游戏运行文件", "Steam manifest and runtime files")};
                }
                break;
            }
            return unity || unreal ? new DetectedGame {Key="path:"+path.ToLowerInvariant(),Title=stem,Executable=exe,
                Reason=unity?L.T("Unity 播放器和同名游戏数据", "Unity player and matching game data"):L.T("Unreal 发布程序和游戏资源", "Unreal shipping executable and game assets")} : null;
        }

        private static string Vdf(string input,string field)
        { return Regex.Match(input,"\""+field+"\"\\s*\"([^\"\\r\\n]*)\"",RegexOptions.IgnoreCase).Groups[1].Value; }

        internal void ReadEpic(string location)
        {
            try
            {
                if (!Directory.Exists(location)) return;
                foreach (var file in new DirectoryInfo(location).EnumerateFiles("*.item"))
                {
                    try
                    {
                        if (file.Length>2097152) continue;
                        var m=new JavaScriptSerializer().Deserialize<Dictionary<string,object>>(File.ReadAllText(file.FullName));
                        if (m==null) continue;
                        string app=Field(m,"AppName"), root=Field(m,"InstallLocation"), launch=Field(m,"LaunchExecutable"), title=Field(m,"DisplayName");
                        if (app=="" || root=="" || launch=="" || Path.IsPathRooted(launch) ||
                            app.StartsWith("UE_",StringComparison.OrdinalIgnoreCase) || Field(m,"bIsIncompleteInstall").Equals("True",StringComparison.OrdinalIgnoreCase)) continue;
                        object categories;
                        if (m.TryGetValue("AppCategories",out categories) && categories is System.Collections.IEnumerable && !(categories is string))
                        {
                            var tags=((System.Collections.IEnumerable)categories).Cast<object>().Select(Convert.ToString).ToArray();
                            if (tags.Length>0 && !tags.Any(t=>t.Equals("games",StringComparison.OrdinalIgnoreCase)||t.Equals("game",StringComparison.OrdinalIgnoreCase))) continue;
                        }
                        string path=Path.GetFullPath(Path.Combine(root,launch));
                        if (!path.StartsWith(Path.GetFullPath(root).TrimEnd('\\')+"\\",StringComparison.OrdinalIgnoreCase)) continue;
                        epic[path]=new DetectedGame {Key="epic:"+app,Title=title==""?app:title,Executable=Path.GetFileName(path),Reason=L.T("Epic 安装清单中的启动程序", "Epic manifest launch executable")};
                    }
                    catch (Exception ex) { if (!(ex is IOException || ex is ArgumentException || ex is UnauthorizedAccessException ||
                        ex is NotSupportedException || ex is InvalidOperationException)) throw; }
                }
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
        private static string Field(Dictionary<string,object> data,string key)
        { object val; return data.TryGetValue(key,out val) ? Convert.ToString(val) ?? "" : ""; }

        private static void AddWindow(Dictionary<uint,IntPtr> windows,IntPtr hwnd)
        {
            if (hwnd==IntPtr.Zero || !IsWindowVisible(hwnd) || GetWindow(hwnd,4)!=IntPtr.Zero || GetWindowTextLength(hwnd)==0) return;
            uint pid; GetWindowThreadProcessId(hwnd,out pid);
            if (pid!=0 && pid!=Own && !windows.ContainsKey(pid)) windows.Add(pid,hwnd);
        }
        private static string ImagePath(uint pid)
        {
            using (var h=OpenProcess(0x1000,false,pid))
            {
                if (h.IsInvalid) return null;
                var path=new StringBuilder(32768); int length=path.Capacity;
                return QueryFullProcessImageName(h,0,path,ref length)?path.ToString():null;
            }
        }
        private delegate bool EnumProc(IntPtr hwnd,IntPtr state);
        [DllImport("user32.dll")] private static extern bool EnumWindows(EnumProc callback,IntPtr state);
        [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr hwnd);
        [DllImport("user32.dll")] private static extern IntPtr GetWindow(IntPtr hwnd,int cmd);
        [DllImport("user32.dll",CharSet=CharSet.Unicode)] private static extern int GetWindowTextLength(IntPtr hwnd);
        [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hwnd,out uint pid);
        [DllImport("kernel32.dll")] private static extern uint GetCurrentProcessId();
        [DllImport("kernel32.dll")] private static extern SafeFileHandle OpenProcess(uint mask,bool inherit,uint pid);
        [DllImport("kernel32.dll",CharSet=CharSet.Unicode)] private static extern bool QueryFullProcessImageName(SafeFileHandle process,uint flags,StringBuilder result,ref int length);
    }
}
