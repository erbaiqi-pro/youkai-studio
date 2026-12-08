using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace Youkai
{
    // Text-only title link. A separate control keeps link clicks out of title-bar dragging.
    class BrandLink : Button
    {
        bool hover;
        public BrandLink()
        {
            Text = "YOUKAI"; Cursor = Cursors.Hand; TabStop = true;
            AccessibleRole = AccessibleRole.Link;
            AccessibleName = "YOUKAI，打开二百七的个人网站";
            FlatStyle = FlatStyle.Flat; FlatAppearance.BorderSize = 0;
            BackColor = Color.FromArgb(13, 14, 16); ForeColor = V.Text;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
        }
        protected override void OnMouseEnter(System.EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(System.EventArgs e) { hover = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnGotFocus(System.EventArgs e) { Invalidate(); base.OnGotFocus(e); }
        protected override void OnLostFocus(System.EventArgs e) { Invalidate(); base.OnLostFocus(e); }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; g.Clear(BackColor); g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
            Color color = hover || (Focused && ShowFocusCues) ? V.Yellow : V.Text;
            V.Latin(g, "YOUKAI", 31, color, 2, 5);
            V.TextAt(g, "STUDIO", 9, V.Muted, 114, 27, true);
            if (Focused && ShowFocusCues) ControlPaint.DrawFocusRectangle(g, new Rectangle(0, 1, Width - 2, Height - 3), color, BackColor);
        }
    }
}
