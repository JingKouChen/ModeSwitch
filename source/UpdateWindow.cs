using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace ModeSwitch
{
    internal sealed class UpdateWindow : DialogWindow
    {
        private readonly Label status=Style.Label("",true);
        private bool busy;
        private UpdatePackage offered;
        internal UpdatePackage Selected { get; private set; }

        internal UpdateWindow(bool enabled,string lastStatus,Action<bool> change) : base(L.T("软件更新", "Software update"),new Size(640,355))
        {
            var table=Style.Fields(); Controls.Add(table);
            Style.Wide(table,Style.Label(L.T("当前版本    ModeSwitch ", "Current version    ModeSwitch ")+UpdatePackage.Current.ToString(3)));
            var drop=new Label {Text=L.T("将新版安装程序（EXE）或发布压缩包（ZIP）拖到这里", "Drop a new installer EXE or release ZIP here"),TextAlign=ContentAlignment.MiddleCenter,
                Dock=DockStyle.Fill,Height=70,ForeColor=Style.Text,BackColor=Style.Surface};
            Style.Wide(table,drop);
            var pick=Style.Button(L.T("选择更新包…", "Choose update file…"),delegate {
                if (busy) return;
                using (var file=new OpenFileDialog {Filter=L.T("ModeSwitch 更新包|*.exe;*.zip", "ModeSwitch updates|*.exe;*.zip"),RestoreDirectory=true})
                    if (file.ShowDialog(this)==DialogResult.OK) ReadUpdate(file.FileName);
            });
            var check=Style.Button(L.T("立即检查 GitHub", "Check GitHub now"),delegate { if (!busy) ReadUpdate(null); });
            Style.Wide(table,Style.Buttons(pick,check));
            Style.Wide(table,Style.Label(L.T("发布仓库    ", "Release repository   ")+GitHubUpdate.Repo,true));
            var auto=new CheckBox {Text=L.T("自动下载新版，下次从托盘退出时安装", "Download new versions and install at tray exit"),AutoSize=true,Checked=enabled};
            auto.CheckedChanged+=delegate { change(auto.Checked); };
            Style.Wide(table,auto); status.MaximumSize=new Size(570,68);
            status.Text=lastStatus; Style.Wide(table,status);
            BindDrop(this); BindDrop(table); BindDrop(drop);
            FormClosing+=delegate(object s,FormClosingEventArgs e) { if (busy && e.CloseReason==CloseReason.UserClosing) e.Cancel=true; };
        }
        private void BindDrop(Control c)
        {
            c.AllowDrop=true;
            c.DragEnter+=delegate(object s,DragEventArgs e) {
                var paths=e.Data.GetData(DataFormats.FileDrop) as string[];
                e.Effect=!busy && paths!=null && paths.Length==1 && new[]{".exe",".zip"}.Contains(Path.GetExtension(paths[0]),StringComparer.OrdinalIgnoreCase)
                    ? DragDropEffects.Copy:DragDropEffects.None;
            };
            c.DragDrop+=delegate(object s,DragEventArgs e) {
                var paths=e.Data.GetData(DataFormats.FileDrop) as string[];
                if (!busy && paths!=null && paths.Length==1) ReadUpdate(paths[0]);
            };
        }
        private async void ReadUpdate(string path)
        {
            busy=true; UpdatePackage pkg=null;
            try
            {
                if(offered!=null) { offered.Dispose(); offered=null; }
                Notices.Clear(this,NoticeKind.Update);
                status.Text=path==null?L.T("正在联系 GitHub…", "Contacting GitHub…"):L.T("正在读取更新包…", "Reading update file…");
                pkg=path==null ? await GitHubUpdate.Download() : await Task.Run(()=>UpdatePackage.Import(path));
                if (IsDisposed) return;
                if (pkg==null) { status.Text=L.T("已是最新正式版。", "Already on the latest stable release."); return; }
                string origin=path==null?L.T("GitHub · 已核对发布记录的 SHA-256", "GitHub · Release SHA-256 verified"):L.T("本地文件 · ", "Local file · ")+Path.GetFileName(path)+L.T("\r\n请确认文件来自你信任的发布者。", "\r\nVerify that the file came from a publisher you trust.");
                string message=L.T("从 ", "From ")+UpdatePackage.Current.ToString(3)+L.T(" 更新到 ", " to ")+pkg.Number.ToString(3)+"？\r\n\r\n"+
                    origin+"\r\nSHA-256  "+pkg.Digest+L.T("\r\n\r\n将退出 ModeSwitch，安装到原目录，然后重新打开。", "\r\n\r\nModeSwitch will exit, install in place, and reopen.");
                offered=pkg;
                Notices.Confirm(this,NoticeKind.Update,L.T("确认更新", "Confirm update"),message,delegate {
                    Selected=offered; offered=null; busy=false; DialogResult=DialogResult.OK;
                },delegate {
                    offered.Dispose(); offered=null;
                    status.Text=L.T("已取消安装。", "Installation cancelled.");
                });
            }
            catch (Exception ex) { if (!IsDisposed) status.Text=L.T("更新未开始。", "Update did not start. ")+ex.Message; }
            finally { busy=false; if (pkg!=null && pkg!=Selected && pkg!=offered) pkg.Dispose(); }
        }
        protected override void Dispose(bool disposing)
        {
            if(disposing && offered!=null) offered.Dispose();
            base.Dispose(disposing);
        }
    }

    internal sealed partial class MainWindow
    {
        private UpdatePackage pendingUpdate;
        private DateTime nextCheck=DateTime.UtcNow.AddSeconds(12);
        private bool checking;
        private int updateEpoch;
        private string updateStatus=L.T("可拖入本地更新包，也可检查 GitHub 正式版。", "Drop a local update or check GitHub for a stable release.");
        private void OpenUpdates(object sender,EventArgs args)
        {
            using (var dialog=new UpdateWindow(config.AutoUpdate,updateStatus,delegate(bool enabled) {
                config.AutoUpdate=enabled; updateEpoch++; Save(); nextCheck=DateTime.UtcNow.AddSeconds(15);
                if (!enabled && pendingUpdate!=null) { pendingUpdate.Dispose(); pendingUpdate=null; }
                updateStatus=enabled?L.T("自动更新已启用。", "Automatic updates enabled."):L.T("自动更新已关闭。", "Automatic updates disabled.");
            }))
            {
                if (dialog.ShowDialog(this)!=DialogResult.OK || dialog.Selected==null) return;
                using (var package=dialog.Selected)
                {
                    try { package.Launch(true); }
                    catch (Exception ex) { Notices.Report(this,NoticeKind.Error,L.T("更新未启动","Update not started"),ex.Message); return; }
                }
                exiting=true; Close();
            }
        }
        private async void CheckUpdates()
        {
            if (exiting || checking || !config.AutoUpdate || pendingUpdate!=null || DateTime.UtcNow<nextCheck) return;
            checking=true; int epoch=updateEpoch; nextCheck=DateTime.UtcNow.AddHours(12);
            try
            {
                var result=await GitHubUpdate.Download();
                if (exiting || IsDisposed || !config.AutoUpdate || updateEpoch!=epoch) { if(result!=null) result.Dispose(); return; }
                pendingUpdate=result;
                updateStatus=result==null?L.T("上次检查时已是最新正式版。", "Up to date at the last check."):L.T("已下载 ", "Downloaded ")+result.Number.ToString(3)+L.T("，下次从托盘退出时安装。", ". It will install when you next exit from the tray.");
            }
            catch (Exception ex) { updateStatus=L.T("上次检查失败。", "Last check failed. ")+ex.Message; nextCheck=DateTime.UtcNow.AddHours(1); }
            finally { checking=false; }
        }
        private bool UpdateAtExit()
        {
            if (!config.AutoUpdate || pendingUpdate==null) return true;
            try { pendingUpdate.Launch(false); }
            catch (Exception ex)
            {
                Notices.Report(this,NoticeKind.Error,L.T("自动更新未启动","Automatic update did not start"),ex.Message);
                if(!Notices.PopUp(NoticeKind.Error))
                {
                    pendingUpdate.Dispose(); pendingUpdate=null;
                    OpenWindow();
                    return false;
                }
            }
            return true;
        }
    }
}
