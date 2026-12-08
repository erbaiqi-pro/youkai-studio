// YOUKAI visual components adapted from the user's YOUKAI_EXE project.
// Copyright (c) 2026 二百七. MIT license in licenses/YOUKAI-UI-LICENSE.txt.
using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace PdfImagePpt
{
    internal static class Y
    {
        internal static readonly Color Bg=ColorTranslator.FromHtml("#101113"),Surface=ColorTranslator.FromHtml("#141619"),Raised=ColorTranslator.FromHtml("#1C1E22"),Border=ColorTranslator.FromHtml("#2D3139"),Yellow=ColorTranslator.FromHtml("#F5FF00"),Text=ColorTranslator.FromHtml("#F1F1ED"),Muted=ColorTranslator.FromHtml("#92969D"),Green=ColorTranslator.FromHtml("#A0E5AB");
        internal static Font Font(float size,bool bold=false) { return new Font("Microsoft YaHei UI",size,bold?FontStyle.Bold:FontStyle.Regular,GraphicsUnit.Pixel); }
        internal static void TextAt(Graphics g,string text,float size,Color color,float x,float y,bool bold=false) { using(Font f=Font(size,bold))using(Brush b=new SolidBrush(color))g.DrawString(text,f,b,x,y,StringFormat.GenericTypographic); }
        internal static void Latin(Graphics g,string text,float size,Color color,float x,float y) { using(Font f=new Font("Impact",size,FontStyle.Regular,GraphicsUnit.Pixel))using(Brush b=new SolidBrush(color))g.DrawString(text,f,b,x,y,StringFormat.GenericTypographic); }
        internal static GraphicsPath Cut(Rectangle r,int cut) { GraphicsPath p=new GraphicsPath();p.AddPolygon(new Point[] { new Point(r.Left,r.Top),new Point(r.Right,r.Top),new Point(r.Right,r.Bottom-cut),new Point(r.Right-cut,r.Bottom),new Point(r.Left,r.Bottom) });return p; }
        internal static void Line(Graphics g,Color color,float x1,float y1,float x2,float y2,float width=1) { using(Pen p=new Pen(color,width))g.DrawLine(p,x1,y1,x2,y2); }
        internal static void Eyes(Graphics g,float x,float y,float size,Color color)
        {
            GraphicsState state=g.Save();g.TranslateTransform(x,y);g.ScaleTransform(size/100,size/100);
            using(Brush b=new SolidBrush(color)) { g.FillPolygon(b,new Point[] {new Point(3,25),new Point(45,34),new Point(38,62),new Point(17,70),new Point(3,50)});g.FillPolygon(b,new Point[] {new Point(97,25),new Point(55,34),new Point(62,62),new Point(83,70),new Point(97,50)}); }
            using(Pen p=new Pen(Yellow,8)){g.DrawLine(p,25,34,25,56);g.DrawLine(p,76,34,76,56);}g.Restore(state);
        }
        internal static Icon LoadIcon() { using(System.IO.Stream stream=Assembly.GetExecutingAssembly().GetManifestResourceStream("CardAssets.youkai.ico")) using(Icon icon=new Icon(stream,64,64))return (Icon)icon.Clone(); }
        [DllImport("dwmapi.dll")] private static extern int DwmSetWindowAttribute(IntPtr hwnd,int attr,ref int value,int size);
        internal static void DarkTitle(IntPtr handle) { try { int dark=1;DwmSetWindowAttribute(handle,20,ref dark,4); }catch(DllNotFoundException){}catch(EntryPointNotFoundException){} }
        internal static void Apply(Control parent)
        {
            foreach(Control c in parent.Controls)
            {
                if(c is TextBox || c is NumericUpDown) { c.BackColor=Bg;c.ForeColor=Text; }
                if(c is NumericUpDown)((NumericUpDown)c).BorderStyle=BorderStyle.FixedSingle;
                if(c is CheckBox){c.ForeColor=Text;((CheckBox)c).FlatStyle=FlatStyle.Flat;}
                Apply(c);
            }
        }
    }
    internal sealed class YoukaiButton : Button
    {
        internal bool Primary {get;set;}
        internal bool Selected {get;set;}
        bool hover,pressed;
        internal YoukaiButton() { SetStyle(ControlStyles.UserPaint|ControlStyles.AllPaintingInWmPaint|ControlStyles.OptimizedDoubleBuffer,true);FlatStyle=FlatStyle.Flat;FlatAppearance.BorderSize=0;Cursor=Cursors.Hand;BackColor=Y.Raised;ForeColor=Y.Text;Font=Y.Font(13,true); }
        protected override void OnMouseEnter(EventArgs e) { hover=true;Invalidate();base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hover=false;pressed=false;Invalidate();base.OnMouseLeave(e); }
        protected override void OnMouseDown(MouseEventArgs e) { pressed=true;Invalidate();base.OnMouseDown(e); }
        protected override void OnMouseUp(MouseEventArgs e) { pressed=false;Invalidate();base.OnMouseUp(e); }
        protected override void OnEnabledChanged(EventArgs e) { Invalidate();base.OnEnabledChanged(e); }
        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g=e.Graphics;g.Clear(Parent==null?Y.Bg:Parent.BackColor);g.SmoothingMode=SmoothingMode.AntiAlias;
            bool lit=Primary||Selected;
            Color bg=!Enabled?Y.Raised:lit?(hover?Color.White:Y.Yellow):hover?Color.FromArgb(45,48,54):BackColor;
            if(pressed&&Enabled)bg=Y.Muted;
            Color fg=!Enabled?Color.FromArgb(104,110,119):lit?Y.Bg:Y.Text;
            using(GraphicsPath path=Y.Cut(new Rectangle(0,0,Width-1,Height-1),lit?10:6))using(Brush brush=new SolidBrush(bg))using(Pen pen=new Pen(hover||Focused?Y.Yellow:Y.Border)){g.FillPath(brush,path);if(!lit||!Enabled)g.DrawPath(pen,path);}
            TextRenderer.DrawText(g,Text,Font,new Rectangle(5,0,Width-10,Height-1),fg,TextFormatFlags.HorizontalCenter|TextFormatFlags.VerticalCenter|TextFormatFlags.EndEllipsis);
            if(Focused&&ShowFocusCues)ControlPaint.DrawFocusRectangle(g,new Rectangle(5,5,Width-11,Height-11),fg,bg);
        }
    }
    internal sealed class YoukaiCombo : ComboBox
    {
        internal YoukaiCombo() { FlatStyle=FlatStyle.Flat;DrawMode=DrawMode.OwnerDrawFixed;ItemHeight=25;BackColor=Y.Bg;ForeColor=Y.Text; }
        protected override void OnDrawItem(DrawItemEventArgs e)
        {
            using(Brush b=new SolidBrush((e.State&DrawItemState.Selected)!=0?Y.Raised:Y.Bg))e.Graphics.FillRectangle(b,e.Bounds);
            TextRenderer.DrawText(e.Graphics,e.Index<0?Text:GetItemText(Items[e.Index]),Font,new Rectangle(e.Bounds.X+7,e.Bounds.Y,e.Bounds.Width-8,e.Bounds.Height),Enabled?Y.Text:Y.Muted,TextFormatFlags.VerticalCenter|TextFormatFlags.EndEllipsis);
            if((e.State&DrawItemState.Focus)!=0)e.DrawFocusRectangle();
        }
        private void PaintFace(Graphics g)
        {
            using(Brush b=new SolidBrush(Y.Bg))g.FillRectangle(b,ClientRectangle);
            using(Pen p=new Pen(Focused?Y.Yellow:Y.Border))g.DrawRectangle(p,0,0,Width-1,Height-1);
            TextRenderer.DrawText(g,Text,Font,new Rectangle(7,1,Width-31,Height-2),Enabled?Y.Text:Y.Muted,TextFormatFlags.VerticalCenter|TextFormatFlags.EndEllipsis);
            int x=Width-16,y=Height/2;using(Pen p=new Pen(Enabled?Y.Yellow:Y.Muted,1.5f)){g.DrawLine(p,x-4,y-2,x,y+2);g.DrawLine(p,x,y+2,x+4,y-2);}
        }
        protected override void WndProc(ref Message m) { base.WndProc(ref m);if(IsDisposed||Disposing||!IsHandleCreated)return;if(m.Msg==0xF)using(Graphics g=CreateGraphics())PaintFace(g);else if((m.Msg==0x317||m.Msg==0x318)&&m.WParam!=IntPtr.Zero)using(Graphics g=Graphics.FromHdc(m.WParam))PaintFace(g); }
        protected override void OnSelectedIndexChanged(EventArgs e){base.OnSelectedIndexChanged(e);Invalidate();}
    }
    internal sealed class SignalProgress : Control
    {
        int value,maximum=100;
        internal int Maximum {get{return maximum;}set{maximum=Math.Max(1,value);Invalidate();}}
        internal int Minimum {get{return 0;}set{}}
        internal int Value {get{return value;}set{this.value=Math.Max(0,Math.Min(maximum,value));Invalidate();}}
        internal SignalProgress(){DoubleBuffered=true;}
        protected override void OnPaint(PaintEventArgs e) { e.Graphics.Clear(Y.Raised);using(Brush b=new SolidBrush(Y.Yellow))e.Graphics.FillRectangle(b,0,0,(int)(Width*(double)value/maximum),Height);using(Pen p=new Pen(Y.Bg,2))for(int x=22;x<Width;x+=26)e.Graphics.DrawLine(p,x,0,x,Height); }
    }
    internal sealed class WorkflowStrip : Control
    {
        internal WorkflowStrip(){DoubleBuffered=true;BackColor=Y.Bg;}
        protected override void OnPaint(PaintEventArgs e) { string[] labels={"导入 PDF 并排序","预览与裁切","合并输出 PPT"};int width=Width/3;for(int i=0;i<3;i++){int x=i*width;Y.Latin(e.Graphics,"0"+(i+1),23,i==0?Y.Yellow:Y.Muted,x+2,5);Y.TextAt(e.Graphics,labels[i],13,Y.Text,x+45,12,true);if(i<2){Y.Line(e.Graphics,Y.Border,x+width-25,14,x+width-17,22,2);Y.Line(e.Graphics,Y.Border,x+width-17,22,x+width-25,30,2);}} }
    }
    internal sealed class SettingsPanel : Youkai.RoundedPanel
    {
        internal SettingsPanel(){BackColor=Y.Surface;BorderColor=Y.Border;Padding=new Padding(16,46,16,12);}
        protected override void OnPaint(PaintEventArgs e) { base.OnPaint(e);Y.Line(e.Graphics,Y.Border,16,36,Width-16,36);using(Brush b=new SolidBrush(Y.Yellow))e.Graphics.FillRectangle(b,16,13,3,12);Y.TextAt(e.Graphics,"转换设置",13,Y.Text,29,11,true);Y.TextAt(e.Graphics,"CONFIGURATION",10,Y.Muted,Width-133,14,true); }
    }
    internal sealed class PdfList : ListView
    {
        internal PdfList()
        {
            DoubleBuffered=true;OwnerDraw=true;BackColor=Y.Surface;ForeColor=Y.Text;BorderStyle=BorderStyle.None;
            DrawColumnHeader+=delegate(object s,DrawListViewColumnHeaderEventArgs e){using(Brush b=new SolidBrush(Y.Raised))e.Graphics.FillRectangle(b,e.Bounds);using(Pen p=new Pen(Y.Border)){e.Graphics.DrawLine(p,e.Bounds.Right-1,e.Bounds.Top,e.Bounds.Right-1,e.Bounds.Bottom);e.Graphics.DrawLine(p,e.Bounds.Left,e.Bounds.Bottom-1,e.Bounds.Right,e.Bounds.Bottom-1);}TextRenderer.DrawText(e.Graphics,e.Header.Text,Font,new Rectangle(e.Bounds.X+10,e.Bounds.Y,e.Bounds.Width-15,e.Bounds.Height),Y.Muted,TextFormatFlags.VerticalCenter|TextFormatFlags.EndEllipsis);};
            DrawItem+=delegate(object s,DrawListViewItemEventArgs e){ if(View!=View.Details)e.DrawDefault=true; };
            DrawSubItem+=delegate(object s,DrawListViewSubItemEventArgs e){bool selected=e.Item.Selected;using(Brush b=new SolidBrush(selected?Color.FromArgb(53,57,30):e.ItemIndex%2==0?Y.Surface:Color.FromArgb(24,26,30)))e.Graphics.FillRectangle(b,e.Bounds);Color color=e.ColumnIndex==0?Y.Yellow:e.ColumnIndex==3?Y.Muted:Y.Text;TextRenderer.DrawText(e.Graphics,e.SubItem.Text,Font,new Rectangle(e.Bounds.X+10,e.Bounds.Y,e.Bounds.Width-15,e.Bounds.Height),color,TextFormatFlags.VerticalCenter|TextFormatFlags.EndEllipsis);};
        }
        protected override void WndProc(ref Message m)
        {
            base.WndProc(ref m);
            if(IsDisposed||Disposing||!IsHandleCreated)return;
            if((m.Msg==0xF||m.Msg==0x317||m.Msg==0x318)&&Items.Count==0&&Height>120)
            {
                Graphics g=m.WParam!=IntPtr.Zero&&(m.Msg==0x317||m.Msg==0x318)?Graphics.FromHdc(m.WParam):CreateGraphics();
                using(g){using(Font f=new Font("Impact",28,FontStyle.Regular))TextRenderer.DrawText(g,"READY TO CONVERT",f,new Rectangle(0,Height/2-24,Width,44),Color.FromArgb(56,61,69),TextFormatFlags.HorizontalCenter|TextFormatFlags.VerticalCenter);TextRenderer.DrawText(g,"添加 PDF 或将文件拖到这里，按列表顺序合并",Font,new Rectangle(0,Height/2+26,Width,28),Y.Muted,TextFormatFlags.HorizontalCenter|TextFormatFlags.VerticalCenter);}
            }
        }
    }
    internal sealed class YoukaiFrame : Panel
    {
        internal bool Installer {get;set;}
        internal YoukaiFrame(){DoubleBuffered=true;BackColor=Y.Bg;}
        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);Graphics g=e.Graphics;g.SmoothingMode=SmoothingMode.AntiAlias;g.TextRenderingHint=System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;int w=Width,h=Height;
            using(Brush b=new SolidBrush(Color.FromArgb(13,14,16)))g.FillRectangle(b,0,0,w,70);
            using(GraphicsPath p=new GraphicsPath()){p.AddArc(24,17,16,16,180,90);p.AddArc(51,17,16,16,270,90);p.AddArc(51,37,16,16,0,90);p.AddArc(24,37,16,16,90,90);p.CloseFigure();using(Brush b=new SolidBrush(Y.Yellow))g.FillPath(b,p);}
            Y.Eyes(g,28,18,35,Y.Bg);Y.Latin(g,"YOUKAI",31,Y.Text,80,15);Y.TextAt(g,"STUDIO",9,Y.Muted,190,37,true);Y.Line(g,Y.Border,253,23,253,47);Y.TextAt(g,Installer?"PDF 工具 · 安装":"PDF 创作工具",12,Y.Text,272,28,true);Y.Line(g,Y.Border,0,70,w,70);
            if(!Installer)
            {
                using(Brush b=new SolidBrush(Color.FromArgb(18,19,21)))g.FillRectangle(b,0,71,184,h-71);
                Y.Line(g,Y.Border,184,70,184,h);Y.TextAt(g,"WORKSPACE",10,Y.Muted,24,103,true);
                Y.TextAt(g,"让交付，清晰就位。",11,Y.Muted,24,225);
                Y.Line(g,Y.Border,24,h-204,158,h-204);Y.TextAt(g,"●  LOCAL / 离线可用",10,Y.Green,24,h-82,true);Y.TextAt(g,"YOUKAI  /  PDF TO PPT",9,Y.Muted,24,h-57,true);
                Y.Line(g,Y.Border,204,h-29,w-24,h-29);Y.TextAt(g,"原始 PDF 保留  /  纯图片输出",10,Y.Muted,207,h-20);Y.TextAt(g,"Y / K",10,Y.Yellow,w-57,h-20,true);
            }
            using(Pen p=new Pen(Y.Border))g.DrawRectangle(p,0,0,w-1,h-1);
        }
    }
}
