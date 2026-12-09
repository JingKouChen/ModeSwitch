using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace ModeSwitch
{
    internal sealed class RunningPrograms : DialogWindow
    {
        private readonly ListBox list = new ListBox { Dock=DockStyle.Fill, IntegralHeight=false, BackColor=Style.Surface, ForeColor=Style.Text };
        private readonly TextBox query = new TextBox { Dock=DockStyle.Fill };
        private readonly Label count = Style.Label("",true);
        private readonly Button configure;
        private string[] names = new string[0];
        private readonly HashSet<string> configured;
        internal string Executable { get; private set; }

        internal RunningPrograms(IEnumerable<ProgramRule> rules) : base(L.T("运行中的程序","Running programs"),new Size(630,445))
        {
            configured=new HashSet<string>(rules.Select(r=>r.Executable),StringComparer.OrdinalIgnoreCase);
            var table=new TableLayoutPanel { Dock=DockStyle.Fill,ColumnCount=1,RowCount=5 };
            table.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            table.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            table.RowStyles.Add(new RowStyle(SizeType.Percent,100));
            table.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            table.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            Controls.Add(table);
            query.AccessibleName=L.T("按 EXE 名称搜索","Search by EXE name");
            table.Controls.Add(Style.Label(query.AccessibleName,true),0,0);
            table.Controls.Add(query,0,1);
            table.Controls.Add(list,0,2);
            table.Controls.Add(count,0,3);
            configure=Style.Button(L.T("配置所选程序","Configure selected"),delegate { Choose(); },true);
            var cancel=Style.Button(L.T("取消","Cancel"),delegate { DialogResult=DialogResult.Cancel; });
            table.Controls.Add(Style.Buttons(configure,Style.Button(L.T("刷新","Refresh"),delegate { RefreshList(); }),cancel),0,4);
            AcceptButton=configure;
            CancelButton=cancel;
            query.TextChanged+=delegate { Filter(); };
            list.DoubleClick+=delegate { Choose(); };
            list.SelectedIndexChanged+=delegate { configure.Enabled=list.SelectedIndex>=0; };
            list.Format+=delegate(object sender,ListControlConvertEventArgs e) {
                string item=(string)e.ListItem;
                e.Value=configured.Contains(item)?item+L.T("  ·  已配置","  ·  Rule exists"):item;
            };
            list.FormattingEnabled=true;
            RefreshList();
        }

        private void RefreshList()
        {
            try { names=WindowsProcesses.RunningNames().Where(n=>n.EndsWith(".exe",StringComparison.OrdinalIgnoreCase)).ToArray(); }
            catch(Win32Exception) { Error(L.T("Windows 进程列表暂时不可用。","The Windows process list is temporarily unavailable.")); }
            Filter();
        }

        private void Filter()
        {
            string previous=list.SelectedItem as string;
            var shown=names.Where(x=>x.IndexOf(query.Text.Trim(),StringComparison.OrdinalIgnoreCase)>=0).ToArray();
            list.BeginUpdate();
            list.Items.Clear();
            list.Items.AddRange(shown);
            int prior=Array.IndexOf(shown,previous);
            if(shown.Length>0) list.SelectedIndex=Math.Max(0,prior);
            list.EndUpdate();
            configure.Enabled=list.SelectedIndex>=0;
            count.Text=String.Format(L.T("显示 {0} / {1} 个 EXE","Showing {0} of {1} EXEs"),shown.Length,names.Length);
        }

        private void Choose()
        {
            Executable=list.SelectedItem as string;
            if(Executable!=null) DialogResult=DialogResult.OK;
        }
    }

    internal sealed partial class MainWindow
    {
        private string ruleSaveStatus;
        private DateTime ruleSaveStatusUntil;
        private void OpenRunningPrograms(object sender,EventArgs e)
        {
            string exe;
            using(var chooser=new RunningPrograms(config.Rules))
            {
                if(chooser.ShowDialog(this)!=DialogResult.OK) return;
                exe=chooser.Executable;
            }
            var rule=config.Rules.FirstOrDefault(r=>String.Equals(r.Executable,exe,StringComparison.OrdinalIgnoreCase));
            if(rule==null)
            {
                rule=ProgramRule.Create();
                rule.Executable=exe;
                rule.Name=exe;
            }
            using(var editor=new RuleWindow(audio,rule,true))
                if(editor.ShowDialog(this)==DialogResult.OK) CommitRule(editor.Value);
        }

        internal static List<ProgramRule> WithRule(List<ProgramRule> existing, ProgramRule rule)
        {
            var updated=new List<ProgramRule>(existing);
            int index=updated.FindIndex(r=>r.Id==rule.Id);
            if(index<0) updated.Add(rule);
            else updated[index]=rule;
            return updated;
        }

        private void CommitRule(ProgramRule rule)
        {
            var original=config.Rules;
            config.Rules=WithRule(original,rule);
            try { ConfigFile.Save(config,configPath); }
            catch(Exception ex)
            {
                if(!(ex is IOException || ex is UnauthorizedAccessException || ex is System.Security.SecurityException)) throw;
                config.Rules=original;
                Notices.Report(this,NoticeKind.Error,L.T("保存规则失败","Could not save rule"),ex.Message);
                return;
            }

            configNotice=null;
            engine.ResumeEditedRule(rule.Id);
            Sync(true);
            ruleSaveStatus=engine.Current!=null && !engine.WaitingForExit && engine.Current.Rule!=null && engine.Current.Rule.Id==rule.Id
                ? L.T("规则已保存并立即应用。", "Rule saved and applied immediately.")
                : L.T("规则已保存。满足触发条件和优先级时自动应用。","Rule saved. It applies when its trigger and priority match.");
            ruleSaveStatusUntil=DateTime.UtcNow.AddSeconds(9);
            notice.Text=ruleSaveStatus;
        }
    }
}
