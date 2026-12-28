using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;
using CardAssets;
using Youkai;

namespace CardGuide
{
    public sealed class Page : UserControl
    {
        readonly TextBox workbook=new TextBox(), root=new TextBox(), output=new TextBox();
        readonly ComboBox sheet=new ComboBox(), category=new ComboBox();
        readonly CheckBox singles=new CheckBox{Text="包含色纸等单面卡鉴",Checked=true,AutoSize=true};
        readonly CheckBox onlyIssues=new CheckBox{Text="仅显示待处理",AutoSize=true};
        readonly DataGridView grid=new DataGridView();
        readonly Label overview=new Label(), detail=new Label(), frontLabel=new Label(), innerLabel=new Label(), backLabel=new Label();
        readonly PictureBox frontView=new PictureBox(), innerView=new PictureBox(), backView=new PictureBox();
        readonly TableLayoutPanel preview=new TableLayoutPanel();
        readonly InkButton chooseInner=new InkButton{Text="更换内层",Dock=DockStyle.Fill};
        readonly InkButton chooseFront=new InkButton{Text="更换正面",Dock=DockStyle.Fill};
        readonly InkButton scan=new InkButton{Text="生成配对预览",Primary=true}, export=new InkButton{Text="输出卡鉴",Primary=true}, openOutput=new InkButton{Text="打开结果"};
        readonly ProgressBar progress=new ProgressBar();
        readonly TableLayoutPanel layout=new TableLayoutPanel();
        List<Sheet> sheets=new List<Sheet>();
        List<Card> cards=new List<Card>();
        bool filling, busy, customOutput;
        const string ImportHint="可拖入卡鉴表格和素材目录，支持一起拖入";
        public bool IsBusy { get { return busy; } }
        public string StatusText { get { return overview.Text; } }

        public Page()
        {
            Dock=DockStyle.Fill; BackColor=V.Bg;ForeColor=V.Text;Font=V.Font(14);
            layout.Dock=DockStyle.Fill;layout.Padding=new Padding(12);layout.ColumnCount=2;layout.RowCount=5;
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,61));layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,39));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute,112));layout.RowStyles.Add(new RowStyle(SizeType.Absolute,46));layout.RowStyles.Add(new RowStyle(SizeType.Percent,100));layout.RowStyles.Add(new RowStyle(SizeType.Absolute,48));layout.RowStyles.Add(new RowStyle(SizeType.Absolute,23));
            Controls.Add(layout);
            var paths=new TableLayoutPanel{Dock=DockStyle.Fill,BackColor=V.Surface,Padding=new Padding(8),ColumnCount=3,RowCount=3};
            paths.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,88));paths.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));paths.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,100));
            for(int i=0;i<3;i++) paths.RowStyles.Add(new RowStyle(SizeType.Percent,33.333f));
            AddPath(paths,0,"卡鉴表格",workbook,"选择表格",ChooseWorkbook);
            AddPath(paths,1,"素材目录",root,"选择目录",ChooseRoot);
            AddPath(paths,2,"输出目录",output,"选择目录",ChooseOutput);
            layout.Controls.Add(paths,0,0);layout.SetColumnSpan(paths,2);

            var toolbar=new FlowLayoutPanel{Dock=DockStyle.Fill,FlowDirection=FlowDirection.LeftToRight,WrapContents=false,Padding=new Padding(0,5,0,0)};
            StyleCombo(sheet,160);StyleCombo(category,150);category.Items.Add("全部卡种");category.SelectedIndex=0;
            toolbar.Controls.Add(scan);scan.Size=new Size(132,33);toolbar.Controls.Add(MakeLabel("工作表",52));toolbar.Controls.Add(sheet);toolbar.Controls.Add(singles);
            toolbar.Controls.Add(MakeLabel("筛选",42));toolbar.Controls.Add(category);toolbar.Controls.Add(onlyIssues);
            layout.Controls.Add(toolbar,0,1);layout.SetColumnSpan(toolbar,2);

            grid.Dock=DockStyle.Fill;grid.BackgroundColor=V.Surface;grid.BorderStyle=BorderStyle.None;grid.GridColor=V.Border;
            grid.AllowUserToAddRows=false;grid.AllowUserToDeleteRows=false;grid.AllowUserToResizeRows=false;grid.MultiSelect=false;grid.SelectionMode=DataGridViewSelectionMode.FullRowSelect;grid.RowHeadersVisible=false;
            grid.AutoSizeColumnsMode=DataGridViewAutoSizeColumnsMode.Fill;grid.EnableHeadersVisualStyles=false;grid.ColumnHeadersHeight=32;grid.RowTemplate.Height=29;
            var normal=new DataGridViewCellStyle{BackColor=V.Surface,ForeColor=V.Text,SelectionBackColor=Color.FromArgb(60,63,52),SelectionForeColor=V.Text,Font=V.Font(13)};
            grid.DefaultCellStyle=normal;grid.ColumnHeadersDefaultCellStyle=new DataGridViewCellStyle{BackColor=Color.FromArgb(37,40,45),ForeColor=V.Muted,Font=V.Font(13,true)};
            grid.Columns.Add(new DataGridViewCheckBoxColumn{Name="include",HeaderText="输出",FillWeight=10,MinimumWidth=42});
            AddColumn("status","状态",16,74);AddColumn("category","卡种",26,110);AddColumn("code","卡号 / 名称",27,113);AddColumn("name","卡名",25,60);
            layout.Controls.Add(grid,0,2);

            preview.Dock=DockStyle.Fill;preview.BackColor=V.Surface;preview.Padding=new Padding(9);preview.ColumnCount=3;preview.RowCount=5;
            preview.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,50));preview.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,0));preview.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,50));
            preview.RowStyles.Add(new RowStyle(SizeType.Absolute,48));preview.RowStyles.Add(new RowStyle(SizeType.Percent,100));preview.RowStyles.Add(new RowStyle(SizeType.Absolute,66));preview.RowStyles.Add(new RowStyle(SizeType.Absolute,34));preview.RowStyles.Add(new RowStyle(SizeType.Absolute,25));
            detail.Dock=DockStyle.Fill;detail.ForeColor=V.Text;detail.Font=V.Font(14,true);detail.Text="选中一张卡查看正背面";detail.AutoEllipsis=true;
            preview.Controls.Add(detail,0,0);preview.SetColumnSpan(detail,3);
            ConfigurePicture(frontView);ConfigurePicture(innerView);ConfigurePicture(backView);preview.Controls.Add(frontView,0,1);preview.Controls.Add(innerView,1,1);preview.Controls.Add(backView,2,1);
            ConfigureLabel(frontLabel);ConfigureLabel(innerLabel);ConfigureLabel(backLabel);preview.Controls.Add(frontLabel,0,2);preview.Controls.Add(innerLabel,1,2);preview.Controls.Add(backLabel,2,2);
            var chooseBack=new InkButton{Text="更换反面",Dock=DockStyle.Fill};
            chooseFront.Click+=delegate{ChooseImage("正面");};chooseInner.Click+=delegate{ChooseImage("正面内层");};chooseBack.Click+=delegate{ChooseImage("反面");};preview.Controls.Add(chooseFront,0,3);preview.Controls.Add(chooseInner,1,3);preview.Controls.Add(chooseBack,2,3);
            var hint=new Label{Text="双击预览可在系统图片查看器打开原图",ForeColor=V.Muted,Dock=DockStyle.Fill,TextAlign=ContentAlignment.MiddleCenter,Font=V.Font(11)};
            preview.Controls.Add(hint,0,4);preview.SetColumnSpan(hint,3);layout.Controls.Add(preview,1,2);

            var actions=new FlowLayoutPanel{Dock=DockStyle.Fill,FlowDirection=FlowDirection.RightToLeft,WrapContents=false,Padding=new Padding(0,7,0,0)};
            export.Size=new Size(132,34);openOutput.Size=new Size(110,34);actions.Controls.Add(export);actions.Controls.Add(openOutput);layout.Controls.Add(actions,1,3);
            overview.Text=ImportHint;overview.Dock=DockStyle.Fill;overview.TextAlign=ContentAlignment.MiddleLeft;overview.ForeColor=V.Muted;layout.Controls.Add(overview,0,3);
            progress.Dock=DockStyle.Fill;progress.Visible=false;layout.Controls.Add(progress,0,4);layout.SetColumnSpan(progress,2);
            scan.Click+=delegate{Build();};export.Click+=async delegate{await Export();};openOutput.Click+=delegate{if(Directory.Exists(output.Text))Open(output.Text);};
            sheet.SelectedIndexChanged+=delegate{ClearPlan();};singles.CheckedChanged+=delegate{ClearPlan();};
            category.SelectedIndexChanged+=delegate{RefreshGrid();};onlyIssues.CheckedChanged+=delegate{RefreshGrid();};
            grid.SelectionChanged+=delegate{if(!filling)ShowSelected();};
            grid.CurrentCellDirtyStateChanged+=delegate{if(grid.IsCurrentCellDirty)grid.CommitEdit(DataGridViewDataErrorContexts.Commit);};
            grid.CellValueChanged+=delegate(object sender,DataGridViewCellEventArgs e){if(!filling&&e.RowIndex>=0&&e.ColumnIndex==0){var card=(Card)grid.Rows[e.RowIndex].Tag;card.Include=Convert.ToBoolean(grid.Rows[e.RowIndex].Cells[0].Value);grid.Rows[e.RowIndex].Cells[1].Value=card.Status;UpdateOverview();}};
            root.TextChanged+=delegate{ClearPlan();};workbook.ReadOnly=root.ReadOnly=output.ReadOnly=true;
            frontView.DoubleClick+=delegate{Card c=Selected();if(c!=null)Open(c.Front);};innerView.DoubleClick+=delegate{Card c=Selected();if(c!=null)Open(c.Inner);};backView.DoubleClick+=delegate{Card c=Selected();if(c!=null)Open(c.Back);};
            export.Enabled=false;openOutput.Enabled=false;
        }

        void AddPath(TableLayoutPanel panel,int row,string caption,TextBox box,string buttonText,Action click)
        {
            var label=MakeLabel(caption,85);panel.Controls.Add(label,0,row);box.Dock=DockStyle.Fill;box.BackColor=V.Bg;box.ForeColor=V.Text;box.BorderStyle=BorderStyle.FixedSingle;box.Font=V.Font(13);box.Margin=new Padding(0,4,6,4);panel.Controls.Add(box,1,row);
            var button=new InkButton{Text=buttonText,Dock=DockStyle.Fill,Margin=new Padding(0,2,0,2)};button.Click+=delegate{if(!busy)click();};panel.Controls.Add(button,2,row);
            foreach(Control target in new Control[]{label,box,button}) {
                target.AllowDrop=true;
                DragEventHandler highlight=delegate(object sender,DragEventArgs e) {
                    bool valid=HandleDrop(box,e,false);
                    box.BackColor=valid?Color.FromArgb(58,61,24):V.Bg;
                    box.ForeColor=valid?V.Yellow:V.Text;
                };
                target.DragEnter+=highlight;
                target.DragOver+=highlight;
                target.DragLeave+=delegate { box.BackColor=V.Bg; box.ForeColor=V.Text; };
                target.DragDrop+=delegate(object sender,DragEventArgs e) {
                    box.BackColor=V.Bg;
                    box.ForeColor=V.Text;
                    try { HandleDrop(box,e,true); } catch(Exception ex) { Error(ex); }
                };
            }
        }

        bool HandleDrop(TextBox box,DragEventArgs e,bool apply)
        {
            e.Effect=DragDropEffects.None;
            if(busy || (e.AllowedEffect & DragDropEffects.Copy)==0 || e.Data==null) return false;
            var paths=e.Data.GetData(DataFormats.FileDrop) as string[];
            if(paths==null || paths.Length<1 || paths.Length>2) return false;
            string file=null, folder=null;
            foreach(string path in paths) {
                if(Directory.Exists(path) && folder==null) folder=path;
                else if(file==null && File.Exists(path) && new[]{".xlsx",".csv",".tsv"}.Contains(Path.GetExtension(path),StringComparer.OrdinalIgnoreCase))
                    file=path;
                else return false;
            }
            if(box==output && file!=null) return false;
            if(box==workbook && file==null) return false;
            e.Effect=DragDropEffects.Copy;
            if(apply) {
                if(box==output) SetOutput(folder,true);
                else if(file!=null) LoadWorkbook(file,folder);
                else SetRoot(folder);
            }
            return true;
        }
        static Label MakeLabel(string text,int width){return new Label{Text=text,Width=width,Height=32,ForeColor=V.Muted,TextAlign=ContentAlignment.MiddleLeft,Margin=new Padding(3,0,0,0)};}
        static void StyleCombo(ComboBox box,int width){box.Width=width;box.DropDownStyle=ComboBoxStyle.DropDownList;box.BackColor=V.Surface;box.ForeColor=V.Text;box.Font=V.Font(13);box.Margin=new Padding(4,4,5,0);}
        void AddColumn(string key,string title,float weight,int min){grid.Columns.Add(new DataGridViewTextBoxColumn{Name=key,HeaderText=title,ReadOnly=true,FillWeight=weight,MinimumWidth=min,SortMode=DataGridViewColumnSortMode.Automatic});}
        static void ConfigurePicture(PictureBox view){view.Dock=DockStyle.Fill;view.BackColor=Color.FromArgb(37,39,43);view.SizeMode=PictureBoxSizeMode.Zoom;view.Margin=new Padding(4);view.Cursor=Cursors.Hand;}
        static void ConfigureLabel(Label label){label.Dock=DockStyle.Fill;label.AutoEllipsis=true;label.ForeColor=V.Muted;label.Font=V.Font(12);label.TextAlign=ContentAlignment.TopCenter;}
        void Error(Exception ex){MessageBox.Show(this,ex.Message,"卡鉴",MessageBoxButtons.OK,MessageBoxIcon.Warning);}
        void ChooseWorkbook()
        {
            using(var dlg=new OpenFileDialog{Filter="Excel / CSV / TSV|*.xlsx;*.csv;*.tsv",FileName=workbook.Text}) {
                if(dlg.ShowDialog(this)!=DialogResult.OK) return;
                try { LoadWorkbook(dlg.FileName,null); } catch(Exception ex) { Error(ex); }
            }
        }

        void LoadWorkbook(string path,string folder)
        {
            var loaded=Tables.Read(path);
            if(loaded.Count==0) throw new IOException("表格中没有可用的工作表。");
            workbook.Text=path;
            sheets=loaded;
            sheet.Items.Clear();
            foreach(var item in sheets) sheet.Items.Add(item.Name);
            sheet.SelectedIndex=0;
            if(folder!=null) SetRoot(folder);
            else if(root.Text.Length==0) SetRoot(Path.GetDirectoryName(path));
        }

        void ChooseRoot()
        {
            using(var dlg=new FolderBrowserDialog{Description="选择卡鉴素材总目录",SelectedPath=root.Text}) {
                if(dlg.ShowDialog(this)==DialogResult.OK) SetRoot(dlg.SelectedPath);
            }
        }

        void SetRoot(string folder)
        {
            root.Text=folder;
            if(!customOutput) SetDefaultOutput();
        }

        void SetDefaultOutput() { SetOutput(root.Text,false); }

        void SetOutput(string parent,bool custom)
        {
            string path=Path.Combine(parent,"卡鉴_改名结果");
            if(custom || Directory.Exists(path) || File.Exists(path)) path+="_"+DateTime.Now.ToString("yyyyMMdd_HHmmss");
            string unique=path;
            for(int n=2;Directory.Exists(unique)||File.Exists(unique);n++) unique=path+"_"+n;
            output.Text=unique;
            customOutput=custom;
            openOutput.Enabled=false;
        }

        void ChooseOutput()
        {
            using(var dlg=new FolderBrowserDialog{Description="选择输出目录的上一级文件夹（将创建全新的卡鉴结果目录）",SelectedPath=Directory.Exists(output.Text)?output.Text:root.Text}) {
                if(dlg.ShowDialog(this)==DialogResult.OK) SetOutput(dlg.SelectedPath,true);
            }
        }
        void ClearPlan(){if(busy)return;cards.Clear();RefreshGrid();export.Enabled=false;overview.Text="请选择表格与素材目录，生成配对预览";}
        void Build(){if(busy)return;try{if(sheet.SelectedIndex<0||!Directory.Exists(root.Text))throw new IOException("请先选择表格与素材目录。");if(output.Text.Length==0)SetDefaultOutput();cards=GuidePlanner.Build(sheets[sheet.SelectedIndex],root.Text,output.Text,singles.Checked);filling=true;category.Items.Clear();category.Items.Add("全部卡种");foreach(string s in cards.Select(c=>c.Category).Distinct())category.Items.Add(s);category.SelectedIndex=0;filling=false;RefreshGrid();}catch(Exception e){filling=false;Error(e);}}
        Card Selected(){return grid.CurrentRow==null?null:grid.CurrentRow.Tag as Card;}
        void RefreshGrid(){if(filling)return;filling=true;var selected=Selected();grid.Rows.Clear();foreach(Card c in cards.Where(c=>(category.SelectedIndex<=0||c.Category==(string)category.SelectedItem)&&(!onlyIssues.Checked||!c.Ready))){int i=grid.Rows.Add(c.Include,c.Status,c.Category,c.Code.Length>0?c.Code:c.FileName,c.Name);var r=grid.Rows[i];r.Tag=c;r.Cells[1].Style.ForeColor=c.Ready?V.Green:Color.FromArgb(255,183,107);if(c==selected)grid.CurrentCell=r.Cells[1];}filling=false;ShowSelected();UpdateOverview();}
        void UpdateOverview(){int ready=cards.Count(c=>c.Ready), missing=cards.Count(c=>c.Include&&!c.Ready), count=cards.Where(c=>c.Ready).Sum(c=>(c.Single?1:2)+(c.InnerRequired?1:0));overview.Text=cards.Count==0?ImportHint:String.Format("{0} 张卡 · {1} 张已配对 · {2} 张待处理 · {3} 张图可输出",cards.Count,ready,missing,count);export.Enabled=!busy&&ready>0;}
        void SetImage(PictureBox box,string path){Image old=box.Image;box.Image=null;if(old!=null)old.Dispose();if(String.IsNullOrEmpty(path))return;try{using(var stream=File.OpenRead(path))using(var img=Image.FromStream(stream)){int w=Math.Min(1200,img.Width),h=Math.Max(1,(int)(img.Height*(double)w/img.Width));if(h>1200){w=Math.Max(1,(int)(w*1200.0/h));h=1200;}box.Image=new Bitmap(img,new Size(w,h));}}catch(Exception){}}
        void ShowSelected()
        {
            var c=Selected();
            bool hasInner=c!=null&&c.InnerRequired;
            preview.ColumnStyles[0].Width=hasInner?33:50;
            preview.ColumnStyles[1].Width=hasInner?34:0;
            preview.ColumnStyles[2].Width=hasInner?33:50;
            innerView.Visible=innerLabel.Visible=chooseInner.Visible=hasInner;
            SetImage(frontView,c==null?null:c.Front);
            SetImage(innerView,c==null?null:c.Inner);
            SetImage(backView,c==null?null:c.Back);
            chooseFront.Text=c==null?"更换正面":"更换"+c.FrontRole;
            chooseInner.Text=c!=null&&c.MultipleFronts?"更换"+c.InnerRole:"更换内层";
            if(c==null) {
                detail.Text="选中一张卡查看正面与反面";
                frontLabel.Text="正面";
                innerLabel.Text="正面内层";
                backLabel.Text="反面";
                return;
            }
            detail.Text=c.Category+"  ·  "+c.FileName+"\n"+c.Name;
            frontLabel.Text=c.FrontRole+"\n"+(String.IsNullOrEmpty(c.Front)?c.FrontNote??"待选择":Path.GetFileName(c.Front));
            innerLabel.Text=c.InnerRole+"\n"+(String.IsNullOrEmpty(c.Inner)?c.InnerNote??"待选择":Path.GetFileName(c.Inner));
            backLabel.Text="反面\n"+(c.Single?"单面素材":String.IsNullOrEmpty(c.Back)?c.BackNote??"待选择":Path.GetFileName(c.Back)+"\n"+c.BackNote);
        }
        void ChooseImage(string role){Card c=Selected();if(c==null||busy||(role=="反面"&&c.Single))return;string current=role=="正面"?c.Front:role=="正面内层"?c.Inner:c.Back;using(var dlg=new OpenFileDialog{Filter="图片文件|*.png;*.jpg;*.jpeg;*.tif;*.tiff;*.bmp;*.webp",InitialDirectory=String.IsNullOrEmpty(current)?Path.Combine(root.Text,c.Folder):Path.GetDirectoryName(current),FileName=String.IsNullOrEmpty(current)?"":Path.GetFileName(current)}){if(dlg.ShowDialog(this)!=DialogResult.OK)return;if(role=="正面"){c.Front=dlg.FileName;c.FrontNote="手动选择";}else if(role=="正面内层"){c.Inner=dlg.FileName;c.InnerNote="手动选择";}else{c.Back=dlg.FileName;c.BackNote="手动选择";}RefreshGrid();}}
        static void Open(string path){if(String.IsNullOrEmpty(path))return;try{System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(path){UseShellExecute=true});}catch{}}
        async Task Export()
        {
            if(busy) return;
            busy=true;
            export.Enabled=scan.Enabled=sheet.Enabled=singles.Enabled=grid.Enabled=onlyIssues.Enabled=category.Enabled=false;
            progress.Visible=true;
            progress.Value=0;
            int count=0;
            try {
                string dest=output.Text;
                var reporter=new Progress<Tuple<int,int>>(p=>{
                    if(!busy) return;
                    progress.Maximum=p.Item2;
                    progress.Value=p.Item1;
                    overview.Text=String.Format("正在输出 {0} / {1}",p.Item1,p.Item2);
                });
                count=await Task.Run(()=>GuidePlanner.Export(cards,dest,(done,total)=>
                    ((IProgress<Tuple<int,int>>)reporter).Report(Tuple.Create(done,total))));
                openOutput.Enabled=true;
            } catch(Exception e) {
                Error(e);
            } finally {
                busy=false;
                scan.Enabled=sheet.Enabled=singles.Enabled=grid.Enabled=onlyIssues.Enabled=category.Enabled=true;
                progress.Visible=false;
                UpdateOverview();
                if(count>0) overview.Text=String.Format("已输出 {0} 张图片 · 已跳过 {1} 张未勾选或配对不完整的卡",count,cards.Count(c=>!c.Ready));
            }
        }
        protected override void Dispose(bool disposing){if(disposing){if(frontView.Image!=null)frontView.Image.Dispose();if(innerView.Image!=null)innerView.Image.Dispose();if(backView.Image!=null)backView.Image.Dispose();}base.Dispose(disposing);}
    }
}

