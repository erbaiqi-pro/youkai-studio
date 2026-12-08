using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace CardAssets
{
    public static class YoukaiTheme
    {
        public static readonly Color Background = ColorTranslator.FromHtml("#0B0C0E");
        public static readonly Color Surface = ColorTranslator.FromHtml("#141619");
        public static readonly Color Raised = ColorTranslator.FromHtml("#1C1E22");
        public static readonly Color Yellow = ColorTranslator.FromHtml("#F9FF00");
        public static readonly Color Text = ColorTranslator.FromHtml("#ECECEC");
        public static readonly Color Muted = ColorTranslator.FromHtml("#A0A6AE");
        public static readonly Color Border = ColorTranslator.FromHtml("#2D3139");
        public static readonly Color Pink = ColorTranslator.FromHtml("#F04B97");
        public static readonly Color Green = ColorTranslator.FromHtml("#85E4B1");
        public static readonly Color Orange = ColorTranslator.FromHtml("#FFBB70");
        public static Icon LoadIcon()
        {
            using (var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("CardAssets.youkai.ico"))
            using (var icon = new Icon(s, 64, 64)) return (Icon)icon.Clone();
        }
        public static void Apply(Control parent)
        {
            foreach (Control c in parent.Controls)
            {
                if (c is Label) c.ForeColor = Muted;
                if (c is TextBox) { c.BackColor = Background; c.ForeColor = Text; ((TextBox)c).BorderStyle = BorderStyle.FixedSingle; }
                if (c is NumericUpDown) { c.BackColor = Background; c.ForeColor = Text; ((NumericUpDown)c).BorderStyle = BorderStyle.FixedSingle; }
                if (c is CheckBox) { c.ForeColor = Text; ((CheckBox)c).FlatStyle = FlatStyle.Flat; }
                Apply(c);
            }
        }
        public static GraphicsPath Cut(Rectangle r, int cut)
        {
            var p = new GraphicsPath();
            p.AddPolygon(new[] { new Point(r.Left,r.Top), new Point(r.Right,r.Top), new Point(r.Right,r.Bottom-cut), new Point(r.Right-cut,r.Bottom),new Point(r.Left,r.Bottom) }); return p;
        }
        [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);
        public static void DarkTitle(IntPtr handle)
        {
            try { int dark=1; DwmSetWindowAttribute(handle,20,ref dark,4); int bg=0x000E0C0B; DwmSetWindowAttribute(handle,35,ref bg,4); } catch (DllNotFoundException) { } catch (EntryPointNotFoundException) { }
        }
    }
    public sealed class BrandHeader : Control
    {
        readonly Icon brand = YoukaiTheme.LoadIcon();
        public BrandHeader() { DoubleBuffered=true; BackColor=YoukaiTheme.Background; }
        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e); var g=e.Graphics; g.SmoothingMode=SmoothingMode.AntiAlias;
            g.DrawIcon(brand,new Rectangle(4,22,64,64));
            using(var f=new Font("Impact",38,FontStyle.Regular)) TextRenderer.DrawText(g,"YOUKAI",f,new Point(82,3),YoukaiTheme.Text);
            using(var f=new Font("Microsoft YaHei UI",14,FontStyle.Bold)) TextRenderer.DrawText(g,"素材命名工作站",f,new Point(84,65),YoukaiTheme.Text);
            using(var f=new Font("Consolas",9,FontStyle.Bold)) TextRenderer.DrawText(g,"ASSET NAMING  /  TIF TO PSD",f,new Point(87,94),YoukaiTheme.Muted);
            int x=Width-350;
            using(var b=new SolidBrush(YoukaiTheme.Yellow)) using(var path=YoukaiTheme.Cut(new Rectangle(x,17,194,26),8)) g.FillPath(b,path);
            using(var f=new Font("Consolas",10,FontStyle.Bold)) TextRenderer.DrawText(g,"YOUKAI TOOLBOX / 02",f,new Rectangle(x+7,18,180,24),YoukaiTheme.Background,TextFormatFlags.VerticalCenter);
            using(var f=new Font("Microsoft YaHei UI",10)) TextRenderer.DrawText(g,"卡号对齐 · 原生转换",f,new Point(x,57),YoukaiTheme.Text);
            using(var f=new Font("Microsoft YaHei UI",9)) TextRenderer.DrawText(g,"原素材保留  /  本地处理",f,new Point(x,82),YoukaiTheme.Muted);
            using(var pen=new Pen(YoukaiTheme.Border,7)) for(int i=0;i<6;i++) g.DrawLine(pen,Width-92+i*18,26,Width-122+i*18,93);
            using(var pen=new Pen(YoukaiTheme.Border))g.DrawLine(pen,0,Height-3,Width,Height-3);
            using(var pen=new Pen(YoukaiTheme.Yellow,3))g.DrawLine(pen,0,Height-3,260,Height-3);
        }
        protected override void Dispose(bool disposing) { if(disposing)brand.Dispose();base.Dispose(disposing); }
    }
    public sealed class WorkflowStrip : Control
    {
        public bool FolderMode { get; set; }
        public WorkflowStrip() { DoubleBuffered=true; BackColor=YoukaiTheme.Background; }
        protected override void OnPaint(PaintEventArgs e)
        {
            string[] names={FolderMode ? "导入父目录与姓名表" : "导入素材与对照表","检查匹配结果",FolderMode ? "批量更改文件夹名" : "输出卡号文件"};
            var g=e.Graphics; int segment=Width/3;
            for(int i=0;i<3;i++)
            {
                int x=i*segment;
                using(var f=new Font("Impact",17)) TextRenderer.DrawText(g,"0"+(i+1),f,new Point(x+2,5),i==0?YoukaiTheme.Yellow:YoukaiTheme.Muted);
                using(var f=new Font("Microsoft YaHei UI",10,FontStyle.Bold)) TextRenderer.DrawText(g,names[i],f,new Point(x+44,12),YoukaiTheme.Text);
                if(i<2) using(var p=new Pen(YoukaiTheme.Border,2)) { g.DrawLine(p,x+segment-25,15,x+segment-17,23);g.DrawLine(p,x+segment-17,23,x+segment-25,31); }
            }
        }
    }
    public sealed class SettingsPanel : Youkai.RoundedPanel
    {
        public SettingsPanel() { BackColor=YoukaiTheme.Surface;BorderColor=YoukaiTheme.Border; }
        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            using(var p=new Pen(YoukaiTheme.Border))e.Graphics.DrawLine(p,16,38,Width-16,38);
            using(var b=new SolidBrush(YoukaiTheme.Yellow))e.Graphics.FillRectangle(b,16,14,3,12);
            using(var f=new Font("Microsoft YaHei UI",10,FontStyle.Bold)) TextRenderer.DrawText(e.Graphics,"任务设置",f,new Point(28,9),YoukaiTheme.Text);
            using(var f=new Font("Consolas",9))TextRenderer.DrawText(e.Graphics,"CONFIGURATION",f,new Point(Width-145,12),YoukaiTheme.Muted);
        }
    }
    public sealed class TechButton : Button
    {
        public bool Primary {get;set;}
        bool hover,pressed;
        public TechButton() { DoubleBuffered=true;SetStyle(ControlStyles.UserPaint|ControlStyles.AllPaintingInWmPaint|ControlStyles.OptimizedDoubleBuffer,true);FlatStyle=FlatStyle.Flat;Cursor=Cursors.Hand;UseVisualStyleBackColor=false; }
        protected override void OnMouseEnter(EventArgs e) { hover=true;Invalidate();base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hover=false;pressed=false;Invalidate();base.OnMouseLeave(e); }
        protected override void OnMouseDown(MouseEventArgs e) { pressed=true;Invalidate();base.OnMouseDown(e); }
        protected override void OnMouseUp(MouseEventArgs e) { pressed=false;Invalidate();base.OnMouseUp(e); }
        protected override void OnEnabledChanged(EventArgs e) { Invalidate();base.OnEnabledChanged(e); }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g=e.Graphics;g.Clear(Parent==null?YoukaiTheme.Background:Parent.BackColor);g.SmoothingMode=SmoothingMode.AntiAlias;
            Color bg=!Enabled?YoukaiTheme.Raised:Primary?(hover?Color.White:YoukaiTheme.Yellow):(hover?Color.FromArgb(48,51,58):YoukaiTheme.Raised);
            if(pressed && Enabled)bg=YoukaiTheme.Muted;
            Color fg=!Enabled?Color.FromArgb(111,117,125):Primary?YoukaiTheme.Background:YoukaiTheme.Text;
            using(var path=YoukaiTheme.Cut(new Rectangle(0,0,Width-1,Height-1),Primary?10:6))
            using(var b=new SolidBrush(bg))using(var p=new Pen(Focused||hover?YoukaiTheme.Yellow:YoukaiTheme.Border)){g.FillPath(b,path);if(!Primary||!Enabled)g.DrawPath(p,path);}
            TextRenderer.DrawText(g,Text,Font,new Rectangle(6,1,Width-12,Height-2),fg,TextFormatFlags.HorizontalCenter|TextFormatFlags.VerticalCenter|TextFormatFlags.EndEllipsis);
            if(Focused && ShowFocusCues)ControlPaint.DrawFocusRectangle(g,new Rectangle(5,5,Width-11,Height-11),fg,bg);
        }
    }
    public sealed class DarkComboBox : ComboBox
    {
        public DarkComboBox() { FlatStyle=FlatStyle.Flat;BackColor=YoukaiTheme.Background;ForeColor=YoukaiTheme.Text;DrawMode=DrawMode.OwnerDrawFixed;ItemHeight=24; }
        protected override void OnDrawItem(DrawItemEventArgs e)
        {
            bool selected=(e.State & DrawItemState.Selected)!=0;
            using(var b=new SolidBrush(selected?YoukaiTheme.Raised:YoukaiTheme.Background))e.Graphics.FillRectangle(b,e.Bounds);
            string value=e.Index<0?Text:GetItemText(Items[e.Index]);
            TextRenderer.DrawText(e.Graphics,value,Font,new Rectangle(e.Bounds.X+7,e.Bounds.Y,e.Bounds.Width-8,e.Bounds.Height),Enabled?YoukaiTheme.Text:YoukaiTheme.Muted,TextFormatFlags.VerticalCenter|TextFormatFlags.EndEllipsis);
            if((e.State&DrawItemState.Focus)!=0)e.DrawFocusRectangle();
        }
        void PaintFace(Graphics g)
        {
            using(var b=new SolidBrush(YoukaiTheme.Background))g.FillRectangle(b,ClientRectangle);
            using(var p=new Pen(Focused?YoukaiTheme.Yellow:YoukaiTheme.Border))g.DrawRectangle(p,0,0,Width-1,Height-1);
            TextRenderer.DrawText(g,Text,Font,new Rectangle(7,1,Width-31,Height-2),Enabled?YoukaiTheme.Text:YoukaiTheme.Muted,TextFormatFlags.VerticalCenter|TextFormatFlags.EndEllipsis);
            int x=Width-16,y=Height/2;
            using(var p=new Pen(Enabled?YoukaiTheme.Yellow:YoukaiTheme.Muted,1.5f)){g.DrawLine(p,x-4,y-2,x,y+2);g.DrawLine(p,x,y+2,x+4,y-2);}
        }
        protected override void WndProc(ref Message m)
        {
            base.WndProc(ref m);
            if(m.Msg==0xF)using(var g=CreateGraphics())PaintFace(g);
            else if((m.Msg==0x317||m.Msg==0x318)&&m.WParam!=IntPtr.Zero)using(var g=Graphics.FromHdc(m.WParam))PaintFace(g);
        }
        protected override void OnSelectedIndexChanged(EventArgs e){base.OnSelectedIndexChanged(e);Invalidate();}
    }
    public sealed class AssetGrid : DataGridView
    {
        public AssetGrid() { DoubleBuffered=true; }
        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            if(Rows.Count==0 && Height>150)
            {
                using(var f=new Font("Impact",30))TextRenderer.DrawText(e.Graphics,"READY TO MATCH",f,new Rectangle(0,Height/2-32,Width,52),Color.FromArgb(61,65,72),TextFormatFlags.HorizontalCenter|TextFormatFlags.VerticalCenter);
                TextRenderer.DrawText(e.Graphics,"选择素材目录，导入表格后点击「预览匹配」",Font,new Rectangle(0,Height/2+25,Width,30),YoukaiTheme.Muted,TextFormatFlags.HorizontalCenter|TextFormatFlags.VerticalCenter);
            }
        }
    }
    public sealed class SignalProgress : Control
    {
        int maximum=100,value;
        public int Maximum {get{return maximum;}set{maximum=Math.Max(1,value);Invalidate();}}
        public int Value {get{return value;}set{this.value=Math.Max(0,Math.Min(maximum,value));Invalidate();}}
        public SignalProgress(){DoubleBuffered=true;}
        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.Clear(YoukaiTheme.Raised);int w=(int)(Width*((double)value/maximum));
            using(var b=new SolidBrush(YoukaiTheme.Yellow))e.Graphics.FillRectangle(b,0,0,w,Height);
            using(var p=new Pen(YoukaiTheme.Background,2))for(int x=20;x<Width;x+=24)e.Graphics.DrawLine(p,x,0,x,Height);
        }
    }
}
