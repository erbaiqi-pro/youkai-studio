using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace Youkai
{
    class Home : UserControl
    {
        class Tool
        {
            public int Id, Icon;
            public string Title, Keywords, Hint;
            public override string ToString() { return Title; }
        }

        sealed class ShortcutTile : Button
        {
            public readonly Tool Tool;
            bool hovered;

            public ShortcutTile(Tool tool)
            {
                Tool=tool;
                Text=AccessibleName=tool.Title;
                AccessibleDescription=tool.Hint;
                Cursor=Cursors.Hand;
                FlatStyle=FlatStyle.Flat;
                FlatAppearance.BorderSize=0;
                BackColor=V.Bg;
                SetStyle(ControlStyles.UserPaint|ControlStyles.AllPaintingInWmPaint|ControlStyles.OptimizedDoubleBuffer|ControlStyles.ResizeRedraw,true);
            }

            protected override void OnPaint(PaintEventArgs e)
            {
                var g=e.Graphics;
                g.Clear(Parent==null?BackColor:Parent.BackColor);
                g.SmoothingMode=SmoothingMode.AntiAlias;
                V.Box(g,new RectangleF(1,1,Width-2,Height-2),hovered?Color.FromArgb(39,42,46):V.Surface,13,Focused?V.Yellow:V.Border);
                V.Icon(g,Tool.Icon,15,(Height-21)/2,21,V.Muted);
                V.TextAt(g,Tool.Title,14,V.Text,48,9,true);
                V.TextAt(g,Tool.Hint,11,V.Muted,48,30);
            }

            protected override void OnMouseEnter(EventArgs e) { hovered=true; base.OnMouseEnter(e); Invalidate(); }
            protected override void OnMouseLeave(EventArgs e) { hovered=false; base.OnMouseLeave(e); Invalidate(); }
            protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
            protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }
        }

        [DllImport("user32.dll", CharSet=CharSet.Unicode)]
        static extern IntPtr SendMessage(IntPtr window, int message, IntPtr wParam, string text);

        static readonly Color SearchSurface=Color.FromArgb(35,38,43), SearchBorder=Color.FromArgb(61,65,72);
        readonly TextBox query = new TextBox { BorderStyle=BorderStyle.None, AccessibleName="搜索工具或功能" };
        readonly ListBox results = new ListBox { BorderStyle=BorderStyle.None, DrawMode=DrawMode.OwnerDrawFixed, ItemHeight=40, IntegralHeight=false, AccessibleName="搜索结果" };
        readonly RoundedPanel resultCard=new RoundedPanel { Padding=new Padding(4) };
        readonly Label empty = new Label { Text="没有找到匹配的工具", AutoSize=true };
        readonly InkButton addShortcut=new InkButton { Text="＋ 添加快捷入口", ForeColor=V.Muted };
        readonly ContextMenuStrip addMenu=new ContextMenuStrip(), shortcutMenu=new ContextMenuStrip();
        readonly List<ShortcutTile> shortcutTiles=new List<ShortcutTile>();
        readonly Tool[] tools;
        readonly string shortcutFile;
        List<int> shortcuts;
        Rectangle searchBox;

        public Action<int> OpenModule;
        public bool SearchFocused { get { return query.Focused || results.Focused; } }

        public Home(string[] titles,string dataRoot)
        {
            var keywords = new[] {
                "重命名 名称 卡号 编号 文件夹 Excel WPS 表格 TIF PSD",
                "Photoshop PS 人物 人脸 脸部 锚点 校对 试铺 置入 智能对象 批量导出",
                "PDF 比对 对比 校样 印前 差异 验证",
                "PDF 删除 删页 作废 移除 精简",
                "PDF PPT PPTX PowerPoint 转换 合并 幻灯片 演示",
                "AI Illustrator PDF 转换 画板 预设 导出",
                "卡鉴 图鉴 正面 背面 卡种 卡名 卡号 Excel 图片 命名 配对"
            };
            int[] icons={1,2,3,7,8,9,10};
            string[] hints={"匹配卡号与素材文件","扫描锚点与批量试铺","比对两版 PDF","按清单匹配并删页","合并并导出图片版 PPT","按预设批量导出画板","自动配对正背面，输出卡鉴"};
            tools = keywords.Select((value, index) => new Tool { Id=index+1, Title=titles[index+1], Keywords=value, Icon=icons[index], Hint=hints[index] }).ToArray();
            shortcutFile=Path.Combine(dataRoot,"home-shortcuts.txt");
            shortcuts=LoadShortcuts();
            BackColor=V.Bg;
            DoubleBuffered=true;
            empty.ForeColor=V.Muted; empty.Font=V.Font(14);
            query.BackColor=SearchSurface; query.ForeColor=V.Text; query.Font=V.Font(17);
            results.BackColor=V.Surface; results.ForeColor=V.Text; results.Font=V.Font(15);
            results.Dock=DockStyle.Fill;
            resultCard.Controls.Add(results);
            resultCard.Visible=empty.Visible=false;
            Controls.AddRange(new Control[]{query,resultCard,empty,addShortcut});
            query.HandleCreated+=delegate{SendMessage(query.Handle,0x1501,new IntPtr(1),"搜索工具或功能");};
            query.TextChanged+=delegate{Filter();};
            query.GotFocus+=delegate{Invalidate(searchBox);};
            query.LostFocus+=delegate{Invalidate(searchBox);};
            query.KeyDown+=SearchKeyDown;
            results.KeyDown+=SearchKeyDown;
            results.DrawItem+=DrawResult;
            results.MouseClick+=delegate(object sender,MouseEventArgs e){
                if(e.Button==MouseButtons.Left && results.IndexFromPoint(e.Location)!=ListBox.NoMatches)OpenSelected();
            };
            foreach(Tool tool in tools) addMenu.Items.Add(tool.Title,null,delegate { SaveShortcuts(shortcuts.Concat(new[]{tool.Id})); });
            addShortcut.Click+=delegate {
                for(int i=0;i<tools.Length;i++)addMenu.Items[i].Available=!shortcuts.Contains(tools[i].Id);
                addMenu.Show(addShortcut,new Point(0,addShortcut.Height));
            };
            ShortcutTile selectedShortcut=null;
            shortcutMenu.Opening+=delegate { selectedShortcut=shortcutMenu.SourceControl as ShortcutTile; };
            shortcutMenu.Items.Add("移除快捷入口",null,delegate {
                if(selectedShortcut!=null)SaveShortcuts(shortcuts.Where(id=>id!=selectedShortcut.Tool.Id));
            });
            RefreshShortcuts();
        }

        List<int> LoadShortcuts()
        {
            try{
                if(File.Exists(shortcutFile))return File.ReadAllLines(shortcutFile).Select(line=>{
                    int id;
                    return Int32.TryParse(line,out id)?id:0;
                }).Where(id=>id>=1&&id<=tools.Length).Distinct().ToList();
            }catch(IOException){}catch(UnauthorizedAccessException){}
            return new List<int>{2,5};
        }

        void SaveShortcuts(IEnumerable<int> values)
        {
            var replacement=values.Distinct().ToList();
            try{File.WriteAllLines(shortcutFile,replacement.Select(id=>id.ToString()));}
            catch(Exception e){
                if(!(e is IOException||e is UnauthorizedAccessException))throw;
                MessageBox.Show(this,"无法保存快捷入口。", "YOUKAI",MessageBoxButtons.OK,MessageBoxIcon.Warning);
                return;
            }
            shortcuts=replacement;
            RefreshShortcuts();
            if(addShortcut.Visible)addShortcut.Focus();else if(shortcutTiles.Count>0)shortcutTiles.Last().Focus();
        }

        void RefreshShortcuts()
        {
            foreach(var tile in shortcutTiles){Controls.Remove(tile);tile.Dispose();}
            shortcutTiles.Clear();
            foreach(int id in shortcuts){
                var tile=new ShortcutTile(tools[id-1]){ContextMenuStrip=shortcutMenu};
                tile.Click+=delegate{if(OpenModule!=null)OpenModule(tile.Tool.Id);};
                Controls.Add(tile);
                shortcutTiles.Add(tile);
            }
            Filter();
        }

        public void FocusSearch()
        {
            query.Focus();
            query.SelectAll();
        }

        void Filter()
        {
            string text=query.Text.Trim();
            string[] terms=text.Split((char[])null,StringSplitOptions.RemoveEmptyEntries);
            results.BeginUpdate();
            try{
                results.Items.Clear();
                if(terms.Length>0){
                    var matches=tools.Where(tool=>terms.All(term=>Has(tool.Title+" "+tool.Keywords,term)))
                        .OrderByDescending(tool=>Has(tool.Title,text));
                    foreach(Tool match in matches)results.Items.Add(match);
                }
                if(results.Items.Count>0)results.SelectedIndex=0;
            }finally{results.EndUpdate();}
            resultCard.Visible=results.Items.Count>0;
            empty.Visible=terms.Length>0 && results.Items.Count==0;
            foreach(var tile in shortcutTiles)tile.Visible=terms.Length==0;
            addShortcut.Visible=terms.Length==0&&shortcuts.Count<tools.Length;
            Arrange();
        }

        static bool Has(string text,string term) { return text.IndexOf(term,StringComparison.OrdinalIgnoreCase)>=0; }

        void SearchKeyDown(object sender,KeyEventArgs e)
        {
            switch(e.KeyCode){
                case Keys.Enter: OpenSelected(); break;
                case Keys.Escape: query.Clear(); query.Focus(); break;
                case Keys.Up:
                case Keys.Down:
                    if(results.Items.Count==0)return;
                    results.SelectedIndex=Math.Max(0,Math.Min(results.Items.Count-1,results.SelectedIndex+(e.KeyCode==Keys.Down?1:-1)));
                    break;
                default: return;
            }
            e.SuppressKeyPress=true;
        }

        void OpenSelected()
        {
            Tool tool=results.SelectedItem as Tool;
            if(tool!=null && OpenModule!=null)OpenModule(tool.Id);
        }

        void DrawResult(object sender,DrawItemEventArgs e)
        {
            if(e.Index<0)return;
            bool selected=(e.State&DrawItemState.Selected)!=0;
            using(var brush=new SolidBrush(selected?Color.FromArgb(54,58,41):V.Surface))e.Graphics.FillRectangle(brush,e.Bounds);
            var row=Rectangle.Inflate(e.Bounds,-14,0);
            TextRenderer.DrawText(e.Graphics,results.Items[e.Index].ToString(),results.Font,row,selected?V.Yellow:V.Text,TextFormatFlags.Left|TextFormatFlags.VerticalCenter|TextFormatFlags.EndEllipsis);
        }

        protected override void OnResize(EventArgs e) { base.OnResize(e); Arrange(); }

        void Arrange()
        {
            if(query.Parent==null)return;
            int width=Math.Min(744,Math.Max(180,Width-48)), x=(Width-width)/2;
            int top=Math.Max(36,(Height-210)/3);
            searchBox=new Rectangle(x,top,width,58);
            query.SetBounds(x+52,searchBox.Y+(searchBox.Height-query.PreferredHeight)/2,width-132,query.PreferredHeight);
            resultCard.SetBounds(x,searchBox.Bottom+8,width,results.Items.Count*results.ItemHeight+8);
            empty.Location=new Point(x+4,searchBox.Bottom+16);
            int gap=12, tileWidth=Math.Min(252,(width-gap)/2), tileHeight=52;
            int rows=(shortcutTiles.Count+1)/2;
            for(int i=0;i<shortcutTiles.Count;i++){
                int row=i/2, count=Math.Min(2,shortcutTiles.Count-row*2);
                int left=(Width-count*tileWidth-(count-1)*gap)/2;
                shortcutTiles[i].SetBounds(left+(i%2)*(tileWidth+gap),searchBox.Bottom+14+row*(tileHeight+gap),tileWidth,tileHeight);
            }
            addShortcut.SetBounds((Width-142)/2,searchBox.Bottom+25+rows*(tileHeight+gap),142,38);
            Invalidate();
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            if(e.Button==MouseButtons.Left && searchBox.Contains(e.Location))query.Focus();
            base.OnMouseDown(e);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            if(searchBox.Width==0)return;
            var g=e.Graphics; g.SmoothingMode=SmoothingMode.AntiAlias;
            // Keep the complete stroke inside the rectangle repainted on focus changes.
            var borderBounds=RectangleF.Inflate(searchBox,-1f,-1f);
            V.Box(g,borderBounds,SearchSurface,28,query.Focused?V.Yellow:SearchBorder);
            int x=searchBox.Left+21,y=searchBox.Top+19;
            using(var pen=new Pen(V.Muted,1.5f))g.DrawEllipse(pen,x,y,13,13);
            V.Line(g,V.Muted,x+11,y+11,x+17,y+17,1.5f);
            V.TextAt(g,"Ctrl+K",11,V.Muted,searchBox.Right-65,searchBox.Top+22);
        }

        protected override void Dispose(bool disposing)
        {
            if(disposing){addMenu.Dispose();shortcutMenu.Dispose();}
            base.Dispose(disposing);
        }
    }
}
