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
        internal UpdatePackage Selected { get; private set; }

        internal UpdateWindow(bool enabled,string lastStatus,Action<bool> change) : base("软件更新",new Size(640,355))
        {
            var table=Style.Fields(); Controls.Add(table);
            Style.Wide(table,Style.Label("当前版本    ModeSwitch "+UpdatePackage.Current.ToString(3)));
            var drop=new Label {Text="将新版安装程序（EXE）或发布压缩包（ZIP）拖到这里",TextAlign=ContentAlignment.MiddleCenter,
                Dock=DockStyle.Fill,Height=70,ForeColor=Style.Text,BackColor=Style.Surface};
            Style.Wide(table,drop);
            var pick=Style.Button("选择更新包…",delegate {
                if (busy) return;
                using (var file=new OpenFileDialog {Filter="ModeSwitch 更新包|*.exe;*.zip",RestoreDirectory=true})
                    if (file.ShowDialog(this)==DialogResult.OK) ReadUpdate(file.FileName);
            });
            var check=Style.Button("立即检查 GitHub",delegate { if (!busy) ReadUpdate(null); });
            Style.Wide(table,Style.Buttons(pick,check));
            Style.Wide(table,Style.Label("发布仓库    "+GitHubUpdate.Repo,true));
            var auto=new CheckBox {Text="自动下载新版，下次从托盘退出时安装",AutoSize=true,Checked=enabled};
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
                status.Text=path==null?"正在联系 GitHub…":"正在读取更新包…";
                pkg=path==null ? await GitHubUpdate.Download() : await Task.Run(()=>UpdatePackage.Import(path));
                if (IsDisposed) return;
                if (pkg==null) { status.Text="已是最新正式版。"; return; }
                string origin=path==null?"GitHub · 已核对发布记录的 SHA-256":"本地文件 · "+Path.GetFileName(path)+"\r\n请确认文件来自你信任的发布者。";
                string message="从 "+UpdatePackage.Current.ToString(3)+" 更新到 "+pkg.Number.ToString(3)+"？\r\n\r\n"+
                    origin+"\r\nSHA-256  "+pkg.Digest+"\r\n\r\n将退出 ModeSwitch，安装到原目录，然后重新打开。";
                if (MessageBox.Show(this,message,"确认更新",MessageBoxButtons.YesNo,MessageBoxIcon.Question,MessageBoxDefaultButton.Button2)==DialogResult.Yes)
                { Selected=pkg; busy=false; DialogResult=DialogResult.OK; }
                else status.Text="已取消安装。";
            }
            catch (Exception ex) { if (!IsDisposed) status.Text="更新未开始。"+ex.Message; }
            finally { busy=false; if (pkg!=null && pkg!=Selected) pkg.Dispose(); }
        }
    }

    internal sealed partial class MainWindow
    {
        private UpdatePackage pendingUpdate;
        private DateTime nextCheck=DateTime.UtcNow.AddSeconds(12);
        private bool checking;
        private int updateEpoch;
        private string updateStatus="可拖入本地更新包，也可检查 GitHub 正式版。";
        private void OpenUpdates(object sender,EventArgs args)
        {
            using (var dialog=new UpdateWindow(config.AutoUpdate,updateStatus,delegate(bool enabled) {
                config.AutoUpdate=enabled; updateEpoch++; Save(); nextCheck=DateTime.UtcNow.AddSeconds(15);
                if (!enabled && pendingUpdate!=null) { pendingUpdate.Dispose(); pendingUpdate=null; }
                updateStatus=enabled?"自动更新已启用。":"自动更新已关闭。";
            }))
            {
                if (dialog.ShowDialog(this)!=DialogResult.OK || dialog.Selected==null) return;
                using (var package=dialog.Selected)
                {
                    try { package.Launch(true); }
                    catch (Exception ex) { MessageBox.Show(this,ex.Message,"更新未启动"); return; }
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
                updateStatus=result==null?"上次检查时已是最新正式版。":"已下载 "+result.Number.ToString(3)+"，下次从托盘退出时安装。";
            }
            catch (Exception ex) { updateStatus="上次检查失败。"+ex.Message; nextCheck=DateTime.UtcNow.AddHours(1); }
            finally { checking=false; }
        }
        private void UpdateAtExit()
        {
            if (!config.AutoUpdate || pendingUpdate==null) return;
            try { pendingUpdate.Launch(false); }
            catch (Exception ex) { MessageBox.Show(this,ex.Message,"自动更新未启动"); }
        }
    }
}
