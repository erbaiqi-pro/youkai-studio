using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace Youkai
{
    static class V
    {
        public static Color Bg=ColorTranslator.FromHtml("#101113"), Surface=ColorTranslator.FromHtml("#1b1d21"), Border=ColorTranslator.FromHtml("#34363b"), Yellow=ColorTranslator.FromHtml("#f5ff00"), Text=ColorTranslator.FromHtml("#f1f1ed"), Muted=ColorTranslator.FromHtml("#92969d"), Green=ColorTranslator.FromHtml("#a0e5ab");
        public static Font Font(float size,bool bold=false) { return new Font("Microsoft YaHei UI",size,bold?FontStyle.Bold:FontStyle.Regular,GraphicsUnit.Pixel); }
        public static void TextAt(Graphics g,string text,float size,Color color,float x,float y,bool bold=false) { using(var f=Font(size,bold))using(var b=new SolidBrush(color))g.DrawString(text,f,b,x,y,StringFormat.GenericTypographic); }
        public static void Latin(Graphics g,string text,float size,Color color,float x,float y) { using(var f=new Font("Impact",size,FontStyle.Regular,GraphicsUnit.Pixel))using(var b=new SolidBrush(color))g.DrawString(text,f,b,x,y,StringFormat.GenericTypographic); }
        public static GraphicsPath Round(RectangleF r,float radius)
        {
            var p=new GraphicsPath();float d=radius*2;
            p.AddArc(r.X,r.Y,d,d,180,90);p.AddArc(r.Right-d,r.Y,d,d,270,90);p.AddArc(r.Right-d,r.Bottom-d,d,d,0,90);p.AddArc(r.X,r.Bottom-d,d,d,90,90);p.CloseFigure();return p;
        }
        public static void Box(Graphics g,RectangleF r,Color fill,float radius=14,Color? border=null)
        { using(var p=Round(r,radius)) { using(var b=new SolidBrush(fill))g.FillPath(b,p); if(border.HasValue)using(var pen=new Pen(border.Value))g.DrawPath(pen,p); } }
        public static void Line(Graphics g,Color color,float x1,float y1,float x2,float y2,float width=1) { using(var p=new Pen(color,width))g.DrawLine(p,x1,y1,x2,y2); }
        public static void Icon(Graphics g,int id,float x,float y,float size,Color color)
        {
            var state=g.Save();g.TranslateTransform(x,y);g.ScaleTransform(size/64,size/64);
            using(var p=new Pen(color,4)){ p.LineJoin=LineJoin.Round;p.StartCap=LineCap.Round;p.EndCap=LineCap.Round;
                if(id==0){for(int i=0;i<4;i++){float a=8+(i%2)*28,b=8+(i/2)*28;g.DrawRectangle(p,a,b,18,18);}}
                if(id==1){g.DrawPolygon(p,new[]{new Point(8,12),new Point(35,12),new Point(56,33),new Point(32,57),new Point(8,33)});g.DrawEllipse(p,18,21,5,5);g.DrawLine(p,31,32,42,43);g.DrawLine(p,27,39,34,46);}
                if(id==2){g.DrawRectangle(p,10,10,32,34);g.DrawLine(p,20,53,53,53);g.DrawLine(p,53,53,53,24);g.DrawLine(p,25,18,25,36);g.DrawLine(p,17,27,34,27);g.DrawLine(p,36,46,46,36);}
                if(id==3){g.DrawLines(p,new[]{new Point(13,55),new Point(13,9),new Point(40,9),new Point(52,21),new Point(52,55),new Point(13,55)});g.DrawLine(p,39,10,39,23);g.DrawLine(p,39,23,51,23);g.DrawLines(p,new[]{new Point(22,38),new Point(29,45),new Point(43,31)});}
                if(id==4){g.DrawRectangle(p,9,14,46,36);g.DrawLine(p,18,7,18,20);g.DrawLine(p,45,7,45,20);g.DrawLine(p,9,27,55,27);}
                if(id==5){g.DrawEllipse(p,8,8,48,48);g.DrawLine(p,32,28,32,45);g.DrawEllipse(p,30,18,4,4);}
                if(id==6){g.DrawLines(p,new[]{new Point(10,24),new Point(10,52),new Point(54,52),new Point(54,18),new Point(30,18),new Point(24,12),new Point(10,12),new Point(10,24)});}
                if(id==8){g.DrawRectangle(p,9,12,46,34);g.DrawLine(p,32,46,32,57);g.DrawLine(p,19,58,45,58);g.DrawLine(p,18,23,44,23);g.DrawLine(p,18,32,36,32);}
                if(id==7){g.DrawRectangle(p,10,15,34,40);g.DrawLines(p,new[]{new Point(21,7),new Point(54,7),new Point(54,44)});g.DrawLine(p,20,35,35,35);}
                if(id==10){g.DrawRectangle(p,9,12,27,40);g.DrawRectangle(p,37,17,18,35);g.DrawLine(p,15,43,30,43);g.DrawLine(p,42,44,50,44);}
                if(id==9){g.DrawLines(p,new[]{new Point(35,10),new Point(11,10),new Point(11,54),new Point(35,54)});g.DrawLine(p,24,32,56,32);g.DrawLines(p,new[]{new Point(46,22),new Point(56,32),new Point(46,42)});}
            }g.Restore(state);
        }
        public static void Eyes(Graphics g,float x,float y,float size,Color color)
        {
            var state=g.Save();g.TranslateTransform(x,y);g.ScaleTransform(size/100,size/100);
            using(var b=new SolidBrush(color)) {g.FillPolygon(b,new[]{new Point(3,25),new Point(45,34),new Point(38,62),new Point(17,70),new Point(3,50)});g.FillPolygon(b,new[]{new Point(97,25),new Point(55,34),new Point(62,62),new Point(83,70),new Point(97,50)});}
            using(var p=new Pen(Bg,8)){g.DrawLine(p,25,34,25,56);g.DrawLine(p,76,34,76,56);}g.Restore(state);
        }
    }
    public class RoundedPanel : Panel
    {
        public Color BorderColor { get; set; }

        public RoundedPanel()
        {
            DoubleBuffered=true;
            ResizeRedraw=true;
            BackColor=V.Surface;
            BorderColor=V.Border;
        }

        internal static RoundedPanel Around(Control content,Color surface)
        {
            var panel=new RoundedPanel { Dock=DockStyle.Fill, Margin=content.Margin, Padding=new Padding(4), BackColor=surface };
            content.Dock=DockStyle.Fill;
            content.Margin=Padding.Empty;
            panel.Controls.Add(content);
            return panel;
        }

        protected override void OnPaintBackground(PaintEventArgs e)
        {
            using(var background=new SolidBrush(Parent==null?V.Bg:Parent.BackColor))e.Graphics.FillRectangle(background,e.ClipRectangle);
            if(Width<2||Height<2)return;
            var bounds=new RectangleF(.5f,.5f,Width-1,Height-1);
            float radius=Math.Min(9f,Math.Min(bounds.Width,bounds.Height)/2f);
            var smoothing=e.Graphics.SmoothingMode;
            e.Graphics.SmoothingMode=SmoothingMode.AntiAlias;
            V.Box(e.Graphics,bounds,BackColor,radius,BorderColor);
            e.Graphics.SmoothingMode=smoothing;
        }
    }
    class InkButton:Button
    {
        public bool Selected; public int Symbol=-1; public bool Primary; public string WindowAction; bool hover;
        public InkButton(){SetStyle(ControlStyles.UserPaint|ControlStyles.AllPaintingInWmPaint|ControlStyles.OptimizedDoubleBuffer,true);FlatStyle=FlatStyle.Flat;FlatAppearance.BorderSize=0;Cursor=Cursors.Hand;ForeColor=V.Text;BackColor=V.Bg;Font=V.Font(13,true);}
        protected override void OnMouseEnter(EventArgs e){hover=true;Invalidate();base.OnMouseEnter(e);}
        protected override void OnMouseLeave(EventArgs e){hover=false;Invalidate();base.OnMouseLeave(e);}
        protected override void OnPaintBackground(PaintEventArgs e){e.Graphics.Clear(BackColor);}
        protected override void OnPaint(PaintEventArgs e){var g=e.Graphics;g.Clear(BackColor);g.SmoothingMode=SmoothingMode.AntiAlias;bool lit=Selected||Primary;Color bg=lit?V.Yellow:hover?Color.FromArgb(45,48,53):BackColor;Color fg=lit?V.Bg:Enabled?ForeColor:V.Muted;V.Box(g,new RectangleF(1,1,Width-3,Height-3),bg,10,hover&&!lit?(Color?)V.Border:null);if(WindowAction!=null){float cx=Width/2f,cy=Height/2f;if(WindowAction=="min")V.Line(g,fg,cx-6,cy+3,cx+6,cy+3,1.5f);else if(WindowAction=="max"){using(var p=new Pen(fg,1.5f))g.DrawRectangle(p,cx-5,cy-5,10,10);}else{V.Line(g,fg,cx-5,cy-5,cx+5,cy+5,2);V.Line(g,fg,cx+5,cy-5,cx-5,cy+5,2);}return;}if(Symbol>=0)V.Icon(g,Symbol,14,(Height-23)/2,23,fg);using(var b=new SolidBrush(fg))using(var sf=new StringFormat{Alignment=Symbol>=0?StringAlignment.Near:StringAlignment.Center,LineAlignment=StringAlignment.Center})g.DrawString(Text,Font,b,new RectangleF(Symbol>=0?48:0,0,Width-(Symbol>=0?50:0),Height),sf);}
    }
}
