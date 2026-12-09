using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace ModeSwitch
{
    internal sealed class DiscoveryWindow : Form
    {
        internal readonly DetectedGame Game;
        protected override bool ShowWithoutActivation { get { return true; } }
        internal DiscoveryWindow(DetectedGame game,Action<bool> answer)
        {
            Game=game;
            Text="发现新游戏"; TopMost=true; ShowInTaskbar=false;
            StartPosition=FormStartPosition.Manual; FormBorderStyle=FormBorderStyle.FixedToolWindow;
            ClientSize=new Size(440,154); AutoScaleDimensions=new SizeF(96,96); AutoScaleMode=AutoScaleMode.Dpi;
            Font=Style.Font(10); BackColor=Style.Surface; ForeColor=Style.Text;
            var box=new TableLayoutPanel { Dock=DockStyle.Fill,Padding=new Padding(14),RowCount=3,ColumnCount=1 };
            box.RowStyles.Add(new RowStyle(SizeType.Percent,50));
            box.RowStyles.Add(new RowStyle(SizeType.Percent,50));
            box.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            box.Controls.Add(new Label {Text="要为「"+game.Title+"」配置规则吗？",Dock=DockStyle.Fill,AutoEllipsis=true,UseMnemonic=false},0,0);
            box.Controls.Add(new Label {Text=game.Executable+"  ·  "+game.Reason,Dock=DockStyle.Fill,AutoEllipsis=true,UseMnemonic=false,ForeColor=Style.Muted},0,1);
            box.Controls.Add(Style.Buttons(Style.Button("需要，配置规则",delegate { Close(); answer(true); },true),
                Style.Button("不需要，以后忽略",delegate { Close(); answer(false); })),0,2);
            Controls.Add(box);
        }
        internal void Present()
        {
            var area=Screen.FromHandle(Game.Window).WorkingArea;
            PositionAt(area); Show(); PositionAt(area);
        }
        private void PositionAt(Rectangle area)
        {
            int gap=Math.Max(10,12*DeviceDpi/96);
            Location=new Point(Math.Max(area.Left,area.Right-Width-gap),Math.Max(area.Top,area.Bottom-Height-gap));
        }
    }

    internal sealed partial class MainWindow
    {
        private readonly GameDiscovery discovery=new GameDiscovery();
        private readonly HashSet<string> asked=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private DiscoveryWindow prompt;
        private bool discoveryBusy;
        private DateTime nextDiscovery;
        internal static bool HasDecision(Configuration settings,DetectedGame game)
        {
            return settings.Rules.Any(r=>String.Equals(r.Executable,game.Executable,StringComparison.OrdinalIgnoreCase)) ||
                settings.IgnoredGames.Contains(game.Key,StringComparer.OrdinalIgnoreCase);
        }
        private async void ScanGames()
        {
            if (exiting || IsDisposed || !Enabled || confirming || !config.DiscoverGames)
            {
                if (prompt!=null) { asked.Remove(prompt.Game.Key); prompt.Close(); }
                return;
            }
            if (discoveryBusy || DateTime.UtcNow<nextDiscovery) return;
            discoveryBusy=true;
            try
            {
                var games=await Task.Run(()=>discovery.Scan());
                if (IsDisposed || exiting || !Enabled || !config.DiscoverGames) return;
                asked.IntersectWith(games.Select(g=>g.Key));
                if (prompt!=null && (HasDecision(config,prompt.Game) || !games.Any(g=>g.Key==prompt.Game.Key))) prompt.Close();
                if (prompt!=null) return;
                var game=games.FirstOrDefault(g=>!asked.Contains(g.Key) && !HasDecision(config,g));
                if (game==null) return;
                asked.Add(game.Key);
                prompt=new DiscoveryWindow(game,yes=>Decide(game,yes));
                prompt.FormClosed+=delegate { prompt=null; };
                prompt.Present();
            }
            catch (Exception ex) { if (!(ex is Win32Exception || ex is ArgumentException || ex is IOException ||
                ex is UnauthorizedAccessException || ex is NotSupportedException || ex is System.Security.SecurityException)) throw; }
            finally { discoveryBusy=false; nextDiscovery=DateTime.UtcNow.AddSeconds(3); }
        }
        private void Decide(DetectedGame game,bool yes)
        {
            if (exiting || HasDecision(config,game)) return;
            if (!yes)
            {
                config.IgnoredGames.Add(game.Key); Save();
                if (configNotice!=null) MessageBox.Show("本次已忽略，但未能保存到磁盘，下次启动时可能再次询问。","忽略游戏");
                return;
            }
            OpenWindow();
            var rule=ProgramRule.Create(); rule.Name=game.Title; rule.Executable=game.Executable;
            using (var editor=new RuleWindow(audio,rule))
            {
                if (editor.ShowDialog(this)!=DialogResult.OK) return;
                config.Rules.Add(editor.Value); Save(); Sync(true);
            }
        }
    }
}
