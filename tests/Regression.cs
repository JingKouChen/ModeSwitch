using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Windows.Forms;
using System.Web.Script.Serialization;
using ModeSwitch;

internal static class Regression
{
    static void CheckRunningEdit(string root)
    {
        string file=Path.Combine(root,"settings.json");
        var preferences=new Configuration {AutoSwitch=true,ShowPopups=false,DiscoverGames=false,Language=DisplayLanguage.English};
        ConfigFile.Save(preferences,file);
        var initial=WindowsProcesses.RunningNames();
        Check(initial.Length>0,"Windows returns live program names");
        string exe=initial.First(n=>n.EndsWith(".exe",StringComparison.OrdinalIgnoreCase));
        var rule=ProgramRule.Create();
        rule.Executable=rule.Name=exe;
        rule.Trigger=Trigger.Running;
        using(var window=new MainWindow(false,file))
        {
            window.CreateControl();
            Check(window.Text=="ModeSwitch" && All(window).OfType<Button>().Any(x=>x.Text=="Running programs"),"stored English language used by main window");
            using(var picker=new RunningPrograms(preferences.Rules))
            {
                var list=All(picker).OfType<ListBox>().Single();
                Check(list.Items.Contains(exe),"live process is available in running-program picker");
                All(picker).OfType<TextBox>().Single().Text="no-match-!!!";
                Check(list.Items.Count==0,"running-program search filters the list");
            }
            var save=typeof(MainWindow).GetMethod("CommitRule",BindingFlags.NonPublic|BindingFlags.Instance);
            save.Invoke(window,new object[]{rule});
            var state=(RuleEngine)typeof(MainWindow).GetField("engine",BindingFlags.NonPublic|BindingFlags.Instance).GetValue(window);
            Check(state.Current.Rule==rule && state.Current.Mode==Mode.Game,"saving a live process rule applies it immediately");
            string info;
            var saved=ConfigFile.Load(out info,file);
            Check(saved.Rules.Count==1 && saved.Rules[0].Id==rule.Id && saved.Rules[0].Executable==exe,"saved live rule appears in persistent rules");
            var edit=ProgramRule.Create();
            edit.Id=rule.Id; edit.Executable=edit.Name=exe; edit.Source=ModeSource.Daily;
            save.Invoke(window,new object[]{edit});
            Check(state.Current.Rule==edit && state.Current.Mode==Mode.Daily && ConfigFile.Load(out info,file).Rules.Count==1,
                "editing the same running rule changes its active mode without a duplicate");
            var alternate=ProgramRule.Create();
            var merged=MainWindow.WithRule(new List<ProgramRule>{rule,alternate},edit);
            Check(merged[0]==edit && merged[1]==alternate,"editing preserves original rule priority");
            bool confirmed=false;
            Notices.Confirm(window,NoticeKind.Manual,"Confirm switch","Switch modes?",()=>confirmed=true);
            Check(Notices.HasInline(window) && !confirmed,"popup master switch requires inline confirmation");
            window.Show();
            All(window).OfType<Button>().Single(b=>b.Text=="Confirm").PerformClick();
            Check(confirmed && !Notices.HasInline(window),"inline confirmation applies action");
            using(var settings=new GeneralWindow(saved))
            {
                Check(All(settings).OfType<ComboBox>().Any(c=>c.Items.Contains("English")),"settings include language selection");
                Check(All(settings).OfType<CheckBox>().Any(c=>c.Text=="Automatically discover unconfigured games"),"automatic discovery has a separate switch");
                Check(All(settings).OfType<CheckBox>().Any(c=>c.Text=="Show pop-ups"),"settings include popup master switch");
            }
        }
        Notices.Preferences=null;
        L.Use(DisplayLanguage.Chinese);
    }
    static void Check(bool pass,string label)
    { if(!pass) throw new Exception(label); Console.WriteLine("PASS "+label); }
    static void Reject(Action action,string label)
    { try {action();} catch(InvalidDataException) { Check(true,label); return; } throw new Exception(label); }
    static void Touch(string path,string text="")
    { Directory.CreateDirectory(Path.GetDirectoryName(path)); File.WriteAllText(path,text); }
    static IEnumerable<Control> All(Control root)
    { foreach(Control c in root.Controls) { yield return c; foreach(var child in All(c)) yield return child; } }

    [STAThread] static void Main(string[] args)
    {
        L.Use(DisplayLanguage.Chinese);
        string root=args[0], future=args[1], setup=args[2];
        Directory.CreateDirectory(root);
        // This test assembly runs in .NET Framework. Redirect the staging directory into the fixture.
        typeof(UpdatePackage).GetField("Folder",BindingFlags.NonPublic|BindingFlags.Static).SetValue(null,Path.Combine(root,"cache"));
        var detect=new GameDiscovery();
        Check(detect.Identify(Path.Combine(root,"TslGame.exe")).Title=="PUBG","known game");
        Check(detect.Identify(Path.Combine(root,"CrashReportClient.exe"))==null,"helper filtered");
        Check(detect.Identify(Path.Combine(root,"notepad.exe"))==null,"ordinary program ignored");
        string steam=Path.Combine(root,"steamapps"), dir=Path.Combine(steam,"common","Demo");
        Directory.CreateDirectory(dir);
        Touch(Path.Combine(steam,"appmanifest_123.acf"),"\"AppState\" { \"appid\" \"123\" \"name\" \"Demo Game\" \"installdir\" \"Demo\" }");
        string exe=Path.Combine(dir,"demo.exe");
        Check(detect.Identify(exe)==null,"Steam directory alone insufficient");
        Touch(Path.Combine(dir,"steam_api64.dll"));
        var game=detect.Identify(exe);
        Check(game.Key=="steam:123" && game.Title=="Demo Game","Steam manifest and runtime combined");
        string unity=Path.Combine(root,"standalone","Puzzle.exe");
        Touch(Path.Combine(Path.GetDirectoryName(unity),"UnityPlayer.dll"));
        Touch(Path.Combine(Path.GetDirectoryName(unity),"Puzzle_Data","globalgamemanagers"));
        Check(detect.Identify(unity).Key.StartsWith("path:"),"standalone Unity player");
        string epic=Path.Combine(root,"Epic"), itemDir=Path.Combine(root,"manifests");
        Touch(Path.Combine(itemDir,"sample.item"),new JavaScriptSerializer().Serialize(new {AppName="item",DisplayName="Epic Demo",InstallLocation=epic,LaunchExecutable="Play.exe",AppCategories=new[]{"games"}}));
        detect.ReadEpic(itemDir);
        Check(detect.Identify(Path.Combine(epic,"Play.exe")).Key=="epic:item","Epic launch target");
        Check(detect.Identify(Path.Combine(epic,"Other.exe"))==null,"different executable in Epic directory");
        var config=new Configuration(); config.IgnoredGames.Add(game.Key);
        var json=new JavaScriptSerializer();
        var restored=json.Deserialize<Configuration>(json.Serialize(config)); ConfigFile.Validate(restored);
        Check(MainWindow.HasDecision(restored,game),"declined decision persists across reload");
        restored.IgnoredGames.Clear(); var rule=ProgramRule.Create(); rule.Executable="DEMO.EXE"; rule.Enabled=false; restored.Rules.Add(rule);
        Check(MainWindow.HasDecision(restored,game),"existing disabled rule suppresses prompt");
        bool? answer=null;
        foreach(bool yes in new[]{false,true})
        {
            using(var dialog=new DiscoveryWindow(game,x=>answer=x))
            {
                dialog.Present(); Application.DoEvents();
                var screen=Screen.FromControl(dialog).WorkingArea;
                Check(Math.Abs(screen.Right-dialog.Right)<90 && Math.Abs(screen.Bottom-dialog.Bottom)<90,"bottom-right prompt");
                All(dialog).OfType<Button>().Single(b=>b.Text.StartsWith(yes?"需要":"不需要")).PerformClick();
                Check(answer==yes,"interactive decision "+yes);
            }
        }
        using(var window=new UpdateWindow(false,"test",x=>{}))
            Check(All(window).Any(c=>c.AllowDrop && c.Text.Contains("拖到这里")),"update drop target");
        string hash=UpdatePackage.Hash(future);
        using(var file=File.OpenRead(future))
        using(var pkg=UpdatePackage.Stage(file,new Version(99,0,0,0),hash))
            Check(pkg.Number.Major==99 && pkg.Digest==hash,"newer x64 package and SHA-256");
        using(var pkg=UpdatePackage.Import(future)) Check(pkg.Number.Major==99,"manual EXE import");
        using(var file=File.OpenRead(future)) Reject(()=>UpdatePackage.Stage(file,null,new string('0',64)),"hash mismatch");
        Reject(()=>UpdatePackage.Import(setup),"same version rejected");
        string zip=Path.Combine(root,"update.zip");
        using(var output=File.Create(zip)) using(var archive=new ZipArchive(output,ZipArchiveMode.Create))
        using(var e=archive.CreateEntry("ModeSwitch-Setup-99.0.0-x64.exe").Open()) using(var f=File.OpenRead(future)) f.CopyTo(e);
        using(var pkg=UpdatePackage.Import(zip)) Check(pkg.Digest==hash,"ZIP import matches EXE");
        string invalid=Path.Combine(root,"unknown.zip");
        using(var output=File.Create(invalid)) using(var archive=new ZipArchive(output,ZipArchiveMode.Create))
            archive.CreateEntry("../ModeSwitch-Setup-99.0.0-x64.exe");
        Reject(()=>UpdatePackage.Import(invalid),"archive traversal entry skipped");
        Version number; var release=new ReleaseInfo { tag_name="v99.0.0", assets=new[]{new ReleaseAsset {
            name="ModeSwitch-Setup-99.0.0-x64.exe",digest="sha256:"+hash,size=new FileInfo(future).Length}} };
        Check(GitHubUpdate.FindAsset(release,out number)!=null && number.Major==99,"match official stable asset");
        var repo=new GitHubUpdate.RepositoryInfo {full_name="JingKouChen/ModeSwitch",owner=new GitHubUpdate.OwnerInfo {id=144405556}};
        Check(GitHubUpdate.CheckPublisher(repo)==repo.full_name,"updated account owns release channel");
        repo.owner.id=1;
        Reject(()=>GitHubUpdate.CheckPublisher(repo),"reject a different repository owner");
        release.assets[0].digest=null;
        Reject(()=>GitHubUpdate.FindAsset(release,out number),"missing release digest");
        release.prerelease=true;
        Reject(()=>GitHubUpdate.FindAsset(release,out number),"exclude prereleases");
        Check(!Directory.EnumerateFiles(UpdatePackage.Folder).Any(),"staged packages cleaned");
        CheckRunningEdit(root);
    }
}
