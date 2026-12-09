using System;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace ModeSwitch
{
    internal enum NoticeKind { Discovery, Result, Manual, Update, Error, Information, EditConfirmation }

    internal static class Notices
    {
        internal static Configuration Preferences { private get; set; }
        internal static bool PopUp(NoticeKind kind)
        {
            var c=Preferences;
            if(c==null) return true;
            if(!c.ShowPopups) return false;
            switch(kind)
            {
                case NoticeKind.Discovery: return c.ShowDiscoveryPopup;
                case NoticeKind.Result: return c.ShowRuleNotifications;
                case NoticeKind.Manual: return c.ShowManualPopup;
                case NoticeKind.Update: return c.ShowUpdatePopup;
                case NoticeKind.Error: return c.ShowErrorPopup;
                default: return c.ShowInformationPopup;
            }
        }

        internal static void Report(IWin32Window owner, NoticeKind kind, string title, string message)
        {
            if(PopUp(kind))
            {
                MessageBox.Show(owner,message,title,MessageBoxButtons.OK,kind==NoticeKind.Error?MessageBoxIcon.Warning:MessageBoxIcon.Information);
                return;
            }
            Inline(owner as Form,kind,title,message,null,null,null,null);
        }

        internal static void Confirm(Form owner, NoticeKind kind, string title, string message, Action accepted, Action cancelled = null)
        {
            if(!PopUp(kind))
            {
                Inline(owner,kind,title,message,L.T("确认","Confirm"),accepted,L.T("取消","Cancel"),cancelled);
                return;
            }
            if(MessageBox.Show(owner,message,title,MessageBoxButtons.YesNo,MessageBoxIcon.Question,MessageBoxDefaultButton.Button2)==DialogResult.Yes)
                accepted();
            else if(cancelled!=null) cancelled();
        }

        internal static void Inline(Form owner, NoticeKind kind, string title, string message, string yes, Action accept, string no, Action deny)
        {
            if(owner==null || owner.IsDisposed) return;
            Clear(owner);
            var card=new FlowLayoutPanel { Tag=kind, Dock=DockStyle.Bottom, AutoSize=true, WrapContents=false, FlowDirection=FlowDirection.TopDown,
                Padding=new Padding(12,5,12,5), BackColor=Style.Surface };
            var heading=Style.Label(title); heading.Font=Style.Font(10,FontStyle.Bold);
            card.Controls.Add(heading);
            var body=Style.Label(message,true);
            body.MaximumSize=new Size(Math.Max(180,owner.ClientSize.Width-owner.Padding.Horizontal-38),0);
            card.Controls.Add(body);
            var close=Style.Button(no??L.T("关闭","Dismiss"),delegate { Clear(owner); if(deny!=null) deny(); });
            if(accept==null) card.Controls.Add(close);
            else card.Controls.Add(Style.Buttons(Style.Button(yes,delegate { Clear(owner); accept(); },true),close));
            owner.Controls.Add(card);
            // Allocate height beside the existing content so text and controls do not overlap.
            int added=card.PreferredSize.Height+6;
            card.AccessibleDescription=added.ToString(System.Globalization.CultureInfo.InvariantCulture);
            owner.ClientSize=new Size(owner.ClientSize.Width,owner.ClientSize.Height+added);
            card.SendToBack();
        }

        internal static void Clear(Form owner, NoticeKind? kind = null)
        {
            foreach(var c in owner.Controls.Cast<Control>().Where(x=>x.Tag is NoticeKind && (!kind.HasValue || ((NoticeKind)x.Tag)==kind.Value)).ToArray())
            {
                int height;
                Int32.TryParse(c.AccessibleDescription,out height);
                c.Dispose();
                owner.ClientSize=new Size(owner.ClientSize.Width,Math.Max(250,owner.ClientSize.Height-height));
            }
        }

        internal static bool HasInline(Form owner)
        { return owner.Controls.Cast<Control>().Any(x=>x.Tag is NoticeKind); }
    }
}
