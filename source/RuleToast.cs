using System;
using System.Drawing;
using System.Windows.Forms;

namespace ModeSwitch
{
    internal sealed class RuleToast : Form
    {
        private readonly Timer dismiss = new Timer { Interval = 5600 };
        private readonly Label heading, subtitle;
        private readonly Label[] values = new Label[4];

        internal RuleToast()
        {
            AutoScaleDimensions = new SizeF(96, 96);
            AutoScaleMode = AutoScaleMode.Dpi;
            ClientSize = new Size(490, 200);
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            ShowInTaskbar = false;
            TopMost = true;
            BackColor = Style.Surface;
            ForeColor = Style.Text;
            Font = Style.Font(9);
            Padding = new Padding(15, 11, 15, 11);

            var grid = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 6, Margin = Padding.Empty };
            grid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 105));
            grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            grid.RowStyles.Add(new RowStyle(SizeType.Absolute, 30));
            grid.RowStyles.Add(new RowStyle(SizeType.Absolute, 23));
            for (int i = 0; i < values.Length; i++) grid.RowStyles.Add(new RowStyle(SizeType.Percent, 25));
            heading = Line(null);
            heading.Font = Style.Font(14, FontStyle.Bold);
            subtitle = Line(null, true);
            grid.Controls.Add(heading, 0, 0);
            grid.SetColumnSpan(heading, 2);
            grid.Controls.Add(subtitle, 0, 1);
            grid.SetColumnSpan(subtitle, 2);
            string[] names = { L.T("音频输出", "Audio output"), L.T("麦克风输入", "Microphone"), L.T("NVIDIA 数据统计", "NVIDIA statistics"), L.T("NVIDIA 即时重放", "NVIDIA Instant Replay") };
            for (int i = 0; i < names.Length; i++)
            {
                grid.Controls.Add(Line(names[i], true), 0, i + 2);
                values[i] = Line(null);
                grid.Controls.Add(values[i], 1, i + 2);
            }
            Controls.Add(grid);
            dismiss.Tick += delegate { Dismiss(); };
        }

        protected override bool ShowWithoutActivation { get { return true; } }

        protected override CreateParams CreateParams
        {
            get
            {
                var parameters = base.CreateParams;
                const int toolWindow = 0x00000080;
                const int noActivate = 0x08000000;
                parameters.ExStyle |= toolWindow | noActivate;
                return parameters;
            }
        }

        internal void Present(Screen screen, ToastCorner corner, string title, string detail, string[] rows, bool pending, bool failed)
        {
            heading.Text = title;
            heading.ForeColor = failed ? Color.FromArgb(255, 189, 144) : pending ? Style.Text : Style.Daily;
            subtitle.Text = detail;
            for (int i = 0; i < values.Length; i++) values[i].Text = rows[i];
            var area = screen.WorkingArea;
            bool right = corner == ToastCorner.TopRight || corner == ToastCorner.BottomRight;
            bool bottom = corner == ToastCorner.BottomRight || corner == ToastCorner.BottomLeft;
            MoveToCorner(area, right, bottom);
            if (!Visible)
            {
                Show();
                // Showing on a different monitor can change the physical size under per-monitor DPI.
                MoveToCorner(area, right, bottom);
            }
            dismiss.Stop();
            dismiss.Interval = pending ? 15000 : 5600;
            dismiss.Start();
        }

        private void MoveToCorner(Rectangle area, bool right, bool bottom)
        {
            int gap = Math.Max(12, (int)(16 * DeviceDpi / 96.0));
            Location = new Point(right ? Math.Max(area.Left, area.Right - Width - gap) : area.Left + gap,
                bottom ? Math.Max(area.Top, area.Bottom - Height - gap) : area.Top + gap);
        }

        internal void Dismiss()
        {
            dismiss.Stop();
            if (Visible) Hide();
        }

        private static Label Line(string text, bool subdued = false)
        {
            return new Label { Text = text, Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft,
                AutoEllipsis = true, UseMnemonic = false, ForeColor = subdued ? Style.Muted : Style.Text, Margin = Padding.Empty };
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) dismiss.Dispose();
            base.Dispose(disposing);
        }
    }
}
