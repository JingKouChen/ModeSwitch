using ModeSwitch;
using System;
using System.Drawing;
using System.IO;
using System.Windows.Forms;

namespace ModeSwitchInstaller
{
    internal sealed class LocationDialog : Form
    {
        private readonly InstallPaths previous;
        private readonly Action<InstallPaths> install;
        private readonly TextBox folder = new TextBox();
        private readonly Button browse = new Button();
        private readonly Button apply = new Button();
        internal InstallPaths Selected { get; private set; }

        internal LocationDialog(InstallPaths previous, Version version, Action<InstallPaths> install)
        {
            this.previous = previous;
            this.install = install;
            Text = L.T("安装 ModeSwitch ", "Install ModeSwitch ") + version.ToString(3);
            Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
            StartPosition = FormStartPosition.CenterScreen;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = MinimizeBox = false;
            Font = SystemFonts.MessageBoxFont;
            AutoScaleDimensions = new SizeF(96, 96);
            AutoScaleMode = AutoScaleMode.Dpi;
            ClientSize = new Size(580, 208);

            var label = new Label { Text = L.T("安装文件夹", "Installation folder"), AutoSize = true, Location = new Point(20, 18) };
            folder.SetBounds(20, 44, 442, 28);
            folder.AccessibleName = label.Text;
            folder.Text = previous == null ? InstallPaths.DefaultFolder : previous.Folder;
            browse.Text = L.T("浏览…", "Browse…");
            browse.SetBounds(472, 42, 88, 29);
            browse.Click += ChooseFolder;

            var hint = new Label { Location = new Point(20, 84), Size = new Size(540, 64) };
            hint.Text = previous == null
                ? L.T("可以输入新路径，也可以浏览已有文件夹。程序会直接安装到所选位置。", "Enter a path or browse for an existing folder. The app will install directly there.")
                : L.T("已填入当前安装位置。保留路径可原地更新；选择其他文件夹可迁移程序。已有模式和进程规则都会保留。", "The current installation folder is filled in. Keep it to upgrade in place, or select a new folder to move the app. Your profiles and rules are kept.");
            apply.Text = L.T("安装到此位置", "Install here");
            apply.SetBounds(323, 160, 135, 32);
            apply.Click += Apply;
            var cancel = new Button { Text = L.T("取消", "Cancel"), DialogResult = DialogResult.Cancel };
            cancel.SetBounds(472, 160, 88, 32);
            Controls.AddRange(new Control[] { label, folder, browse, hint, apply, cancel });
            AcceptButton = apply;
            CancelButton = cancel;
            ActiveControl = folder;
        }

        private void ChooseFolder(object sender, EventArgs e)
        {
            using (var picker = new FolderBrowserDialog())
            {
                picker.Description = L.T("选择 ModeSwitch 的安装文件夹", "Select the ModeSwitch installation folder");
                picker.ShowNewFolderButton = true;
                try
                {
                    string candidate = InstallPaths.Normalize(folder.Text);
                    while (candidate != null && !Directory.Exists(candidate)) candidate = Path.GetDirectoryName(candidate);
                    if (candidate != null) picker.SelectedPath = candidate;
                }
                catch (ArgumentException) { }
                catch (IOException) { }
                catch (NotSupportedException) { }
                if (picker.ShowDialog(this) == DialogResult.OK) folder.Text = picker.SelectedPath;
            }
        }

        private void Apply(object sender, EventArgs e)
        {
            try
            {
                string path = InstallPaths.Normalize(folder.Text);
                bool created = !Directory.Exists(path) ||
                    (previous != null && InstallPaths.Same(path, previous.Folder) && previous.RemoveEmptyFolder);
                var target = new InstallPaths(path, InstallPaths.UserShortcut, created);
                UseWaitCursor = true;
                install(target);
                Selected = target;
                DialogResult = DialogResult.OK;
            }
            catch (Exception ex)
            {
                string reason = ex is UnauthorizedAccessException
                    ? L.T("当前 Windows 账户无法写入所需位置。请检查文件夹权限或选择有写入权限的文件夹。\r\n\r\n", "Windows could not write to this folder. Choose a writable location.\r\n\r\n") + ex.Message
                    : ex.Message;
                MessageBox.Show(this, reason, L.T("安装未完成", "Installation incomplete"), MessageBoxButtons.OK, MessageBoxIcon.Warning);
                folder.Focus();
            }
            finally { UseWaitCursor = false; }
        }
    }
}
