using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using System.Web.Script.Serialization;

namespace PdfImagePpt
{
    public sealed class MainWindow : Form
    {
        private ListView files;
        private Label summary,status;
        private ComboBox crop,quality,aspect;
        private NumericUpDown top,bottom,left,right;
        private NumericUpDown imageWidth,imageHeight;
        private CheckBox customImageSize,keepImageAspect;
        private Label imageSizeHint;
        private FlowLayoutPanel marginRow;
        private TextBox output;
        private SignalProgress progress;
        public bool IsBusy { get { return busy; } }
        public string StatusText { get { return status.Text; } }
        private Button convert,cancel,openFolder;
        private readonly List<Control> editing=new List<Control>();
        private BackgroundWorker worker;
        private CancellationTokenSource cancellation;
        private bool busy;
        private string completedFile;
        
        [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern bool ReleaseCapture();
        [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern IntPtr SendMessage(IntPtr h,int m,IntPtr w,IntPtr l);
        public MainWindow(bool embedded) : this()
        {
            if(!embedded)return;
            PdfRuntime.Initialize();
            Panel shell=(Panel)Controls[0];
            TableLayoutPanel page=shell.Controls.OfType<TableLayoutPanel>().First();
            shell.Controls.Remove(page);Controls.Remove(shell);shell.Dispose();
            Control heading=page.GetControlFromPosition(0,0);if(heading!=null)heading.Visible=false;
            page.RowStyles[0].Height=0;page.Dock=DockStyle.Fill;page.Margin=Padding.Empty;page.Padding=new Padding(8,0,8,6);
            Controls.Add(page);MinimumSize=Size.Empty;FormBorderStyle=FormBorderStyle.None;
        }
        public MainWindow()
        {
            Text="YOUKAI · PDF 转图片 PPT";
            Font=Y.Font(13);ForeColor=Y.Text;BackColor=Y.Bg;
            ClientSize=new Size(1280,860);MinimumSize=new Size(1120,790);
            StartPosition=FormStartPosition.CenterScreen;AutoScaleMode=AutoScaleMode.None;
            FormBorderStyle=FormBorderStyle.None;DoubleBuffered=true;Icon=Y.LoadIcon();AllowDrop=true;
            MaximizedBounds=Screen.FromControl(this).WorkingArea;
            YoukaiFrame shell=new YoukaiFrame { Dock=DockStyle.Fill };Controls.Add(shell);
            YoukaiButton nav=new YoukaiButton { Text="▣   PDF 转 PPT",Selected=true,Location=new Point(16,140),Size=new Size(152,48),AccessibleName="PDF 转 PPT 工作区" };shell.Controls.Add(nav);
            YoukaiButton guide=new YoukaiButton { Text="ⓘ   使用指南",BackColor=Color.FromArgb(18,19,21),Location=new Point(16,ClientSize.Height-178),Size=new Size(152,42),Anchor=AnchorStyles.Left|AnchorStyles.Bottom };guide.Click+=ShowGuide;shell.Controls.Add(guide);
            YoukaiButton directory=new YoukaiButton { Text="▱   输出目录  ↗",BackColor=Color.FromArgb(18,19,21),Location=new Point(16,ClientSize.Height-130),Size=new Size(152,42),Anchor=AnchorStyles.Left|AnchorStyles.Bottom };directory.Click+=delegate { OpenOutputDirectory(); };shell.Controls.Add(directory);
            string[] captions={"—","□","×"};
            for(int i=0;i<3;i++)
            {
                int action=i;YoukaiButton control=new YoukaiButton { Text=captions[i],BackColor=Color.FromArgb(13,14,16),Location=new Point(ClientSize.Width-138+i*42,18),Size=new Size(34,31),Anchor=AnchorStyles.Top|AnchorStyles.Right,AccessibleName=new string[] {"最小化","最大化或还原","关闭"}[i] };
                control.Click+=delegate { if(action==0)WindowState=FormWindowState.Minimized;else if(action==1)WindowState=WindowState==FormWindowState.Maximized?FormWindowState.Normal:FormWindowState.Maximized;else Close(); };shell.Controls.Add(control);
            }
            shell.MouseDown+=delegate(object sender,MouseEventArgs e)
            {
                if(e.Button!=MouseButtons.Left)return;
                int hit=e.X<6&&e.Y<6?13:e.X>shell.Width-7&&e.Y<6?14:e.X<6&&e.Y>shell.Height-7?16:e.X>shell.Width-7&&e.Y>shell.Height-7?17:e.X<6?10:e.X>shell.Width-7?11:e.Y<6?12:e.Y>shell.Height-7?15:e.Y<70?2:0;
                if(hit!=0){ReleaseCapture();SendMessage(Handle,0xA1,new IntPtr(hit),IntPtr.Zero);}
            };
            shell.MouseDoubleClick+=delegate(object sender,MouseEventArgs e){if(e.Y<70)WindowState=WindowState==FormWindowState.Maximized?FormWindowState.Normal:FormWindowState.Maximized;};
            TableLayoutPanel root=new TableLayoutPanel { Location=new Point(208,87),Size=new Size(ClientSize.Width-232,ClientSize.Height-124),Anchor=AnchorStyles.Top|AnchorStyles.Bottom|AnchorStyles.Left|AnchorStyles.Right,ColumnCount=1,RowCount=8,Margin=Padding.Empty,BackColor=Y.Bg };
            shell.Controls.Add(root);
            root.RowStyles.Add(new RowStyle(SizeType.Absolute,60));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute,46));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute,44));
            root.RowStyles.Add(new RowStyle(SizeType.Percent,100));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute,30));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute,220));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute,78));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute,66));
            Panel heading=new Panel { Dock=DockStyle.Fill,Margin=Padding.Empty };
            heading.Controls.Add(new Label { Text="PDF 转图片 PPT",Font=Y.Font(26,true),ForeColor=Y.Text,AutoSize=true,Location=new Point(0,0) });
            heading.Controls.Add(new Label { Text="PDF TO POWERPOINT  /  YOUKAI STUDIO",Font=Y.Font(10,true),ForeColor=Y.Muted,AutoSize=true,Location=new Point(2,39) });
            root.Controls.Add(heading,0,0);
            root.Controls.Add(new WorkflowStrip { Dock=DockStyle.Fill,Margin=Padding.Empty },0,1);
            FlowLayoutPanel toolbar=new FlowLayoutPanel { Dock=DockStyle.Fill,WrapContents=false,Margin=Padding.Empty };
            Button add=MakeButton("01 / 添加 PDF",AddFiles,126);((YoukaiButton)add).Primary=true;toolbar.Controls.Add(add);
            toolbar.Controls.Add(MakeButton("移除",Remove,70));toolbar.Controls.Add(MakeButton("上移",delegate { MoveSelected(-1); },70));toolbar.Controls.Add(MakeButton("下移",delegate { MoveSelected(1); },70));
            toolbar.Controls.Add(MakeButton("02 / 效果预览",Preview,132));
            toolbar.Controls.Add(new Label { Text="可拖入多个 PDF，按列表顺序合并",AutoSize=true,ForeColor=Y.Muted,Margin=new Padding(12,9,0,0) });
            root.Controls.Add(toolbar,0,2);
            files=new PdfList { Dock=DockStyle.Fill,View=View.Details,FullRowSelect=true,HideSelection=false,MultiSelect=true,HeaderStyle=ColumnHeaderStyle.Nonclickable,AllowDrop=true,Margin=Padding.Empty };
            files.Columns.Add("顺序",56);files.Columns.Add("PDF 文件",420);files.Columns.Add("页数",64);files.Columns.Add("位置",350);
            files.Resize+=delegate {
                int width=files.ClientSize.Width;
                int nameWidth=Math.Max(280,(int)((width-120)*0.58));
                int pathWidth=Math.Max(170,width-nameWidth-124);
                if(files.Columns[1].Width!=nameWidth)files.Columns[1].Width=nameWidth;
                if(files.Columns[3].Width!=pathWidth)files.Columns[3].Width=pathWidth;
            };
            files.DoubleClick+=delegate { Preview(null,EventArgs.Empty); };
            files.KeyDown+=delegate(object s,KeyEventArgs e) { if(e.KeyCode==Keys.Delete && !busy) Remove(s,e); };
            var filesCard=Youkai.RoundedPanel.Around(files,Y.Surface);
            root.Controls.Add(filesCard,0,3);
            summary=new Label { Dock=DockStyle.Fill,ForeColor=Y.Muted,Text="添加 PDF 后，按列表顺序合并。每个页面生成一张幻灯片。",TextAlign=ContentAlignment.MiddleLeft,Margin=Padding.Empty };
            root.Controls.Add(summary,0,4);
            SettingsPanel settingsCard=new SettingsPanel { Dock=DockStyle.Fill,Margin=new Padding(0,3,0,8) };
            TableLayoutPanel settings=new TableLayoutPanel { Dock=DockStyle.Fill,ColumnCount=6,RowCount=5,Margin=Padding.Empty };
            settings.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,70));settings.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
            settings.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,65));settings.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,150));settings.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,72));settings.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,152));
            settings.RowStyles.Add(new RowStyle(SizeType.Absolute,34));settings.RowStyles.Add(new RowStyle(SizeType.Absolute,28));settings.RowStyles.Add(new RowStyle(SizeType.Absolute,30));
            settings.RowStyles.Add(new RowStyle(SizeType.Absolute,34));settings.RowStyles.Add(new RowStyle(SizeType.Absolute,28));
            settings.Controls.Add(MakeLabel("页面裁切"),0,0);crop=MakeCombo(new string[] {"按成品边界去除印刷标记","保留整页","手动设置裁切边距"});settings.Controls.Add(crop,1,0);
            settings.Controls.Add(MakeLabel("清晰度"),2,0);quality=MakeCombo(new string[] {"清晰 · 200 DPI","高清 · 300 DPI","精细 · 400 DPI"});quality.SelectedIndex=1;settings.Controls.Add(quality,3,0);
            settings.Controls.Add(MakeLabel("PPT 比例"),4,0);aspect=MakeCombo(new string[] {"跟随正文比例","宽屏 16:9","标准 4:3"});settings.Controls.Add(aspect,5,0);
            Label hint=new Label { Text="无成品边界时保留整页。可先预览，再用手动边距裁切。",ForeColor=Y.Muted,Dock=DockStyle.Fill,TextAlign=ContentAlignment.MiddleLeft,Margin=Padding.Empty };settings.Controls.Add(hint,0,1);settings.SetColumnSpan(hint,6);
            marginRow=new FlowLayoutPanel { Dock=DockStyle.Fill,WrapContents=false,Enabled=false,Visible=false,Margin=Padding.Empty };
            top=MarginInput(marginRow,"上");bottom=MarginInput(marginRow,"下");left=MarginInput(marginRow,"左");right=MarginInput(marginRow,"右");marginRow.Controls.Add(new Label { Text="毫米",AutoSize=true,Margin=new Padding(5,5,0,0),ForeColor=Y.Muted });
            settings.Controls.Add(marginRow,0,2);settings.SetColumnSpan(marginRow,6);crop.SelectedIndexChanged+=delegate { marginRow.Enabled=crop.SelectedIndex==2 && !busy;marginRow.Visible=crop.SelectedIndex==2; };
            FlowLayoutPanel imageRow=new FlowLayoutPanel { Dock=DockStyle.Fill,WrapContents=false,Margin=Padding.Empty };
            customImageSize=new CheckBox { Text="自定义图片尺寸",AutoSize=true,Margin=new Padding(0,6,18,0),AccessibleName="自定义图片尺寸" };
            imageRow.Controls.Add(customImageSize);editing.Add(customImageSize);
            imageWidth=ImageDimensionInput(imageRow,"宽（厘米）",15M);
            imageHeight=ImageDimensionInput(imageRow,"高（厘米）",10.67M);
            keepImageAspect=new CheckBox { Text="保持原图比例",AutoSize=true,Margin=new Padding(0,6,0,0),AccessibleName="保持原图比例" };
            imageRow.Controls.Add(keepImageAspect);editing.Add(keepImageAspect);
            settings.Controls.Add(imageRow,0,3);settings.SetColumnSpan(imageRow,6);
            imageSizeHint=new Label { Dock=DockStyle.Fill,ForeColor=Y.Muted,TextAlign=ContentAlignment.MiddleLeft,Margin=Padding.Empty };
            settings.Controls.Add(imageSizeHint,0,4);settings.SetColumnSpan(imageSizeHint,6);
            customImageSize.CheckedChanged+=delegate { UpdateImageControls(); };
            keepImageAspect.CheckedChanged+=delegate { UpdateImageControls(); };
            UpdateImageControls();
            settingsCard.Controls.Add(settings);root.Controls.Add(settingsCard,0,5);
            TableLayoutPanel destination=new TableLayoutPanel { Dock=DockStyle.Fill,ColumnCount=3,RowCount=2,Margin=new Padding(0,7,0,0) };
            destination.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,72));destination.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));destination.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,104));destination.RowStyles.Add(new RowStyle(SizeType.Absolute,36));destination.RowStyles.Add(new RowStyle(SizeType.Absolute,30));
            destination.Controls.Add(MakeLabel("保存到"),0,0);output=new TextBox { Dock=DockStyle.Fill,Margin=new Padding(0,6,8,0),Text=NewOutputPath(),BorderStyle=BorderStyle.FixedSingle,BackColor=Y.Bg,ForeColor=Y.Text };editing.Add(output);destination.Controls.Add(output,1,0);destination.Controls.Add(MakeButton("选择位置",ChooseOutput,100),2,0);
            Label note=new Label { Text="纯图片输出，避开字体乱码。可另加文字，图片内文字无法单独编辑。",AutoSize=true,ForeColor=Y.Muted,Margin=new Padding(0,3,0,0) };destination.Controls.Add(note,1,1);destination.SetColumnSpan(note,2);root.Controls.Add(destination,0,6);
            TableLayoutPanel footer=new TableLayoutPanel { Dock=DockStyle.Fill,ColumnCount=4,RowCount=2,Margin=Padding.Empty };
            footer.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));footer.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,134));footer.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,82));footer.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,176));footer.RowStyles.Add(new RowStyle(SizeType.Absolute,22));footer.RowStyles.Add(new RowStyle(SizeType.Absolute,40));
            status=new Label { Text="就绪 · 文件只在本机处理",Dock=DockStyle.Fill,ForeColor=Y.Muted,TextAlign=ContentAlignment.MiddleLeft,Margin=Padding.Empty };footer.Controls.Add(status,0,1);
            openFolder=MakeButton("打开输出文件夹",delegate { OpenOutputDirectory(); },126);openFolder.Enabled=false;editing.Remove(openFolder);footer.Controls.Add(openFolder,1,1);
            cancel=MakeButton("取消",delegate { if(cancellation!=null) { cancellation.Cancel();cancel.Enabled=false;status.Text="正在取消，等待当前页面完成…"; } },74);cancel.Enabled=false;editing.Remove(cancel);footer.Controls.Add(cancel,2,1);
            convert=MakeButton("03 / 开始转换  →",Start,172);((YoukaiButton)convert).Primary=true;footer.Controls.Add(convert,3,1);
            progress=new SignalProgress { Dock=DockStyle.Fill,Height=8,Margin=new Padding(0,4,0,10),Minimum=0,Maximum=100 };footer.Controls.Add(progress,0,0);footer.SetColumnSpan(progress,4);root.Controls.Add(footer,0,7);
            Y.Apply(shell);
            DragEnter+=OnDragEnter;DragDrop+=OnDragDrop;shell.DragEnter+=OnDragEnter;shell.DragDrop+=OnDragDrop;shell.AllowDrop=true;files.DragEnter+=OnDragEnter;files.DragDrop+=OnDragDrop;
            filesCard.AllowDrop=true;filesCard.DragEnter+=OnDragEnter;filesCard.DragDrop+=OnDragDrop;
            FormClosing+=delegate(object s,FormClosingEventArgs e) { if(busy) { cancellation.Cancel();status.Text="正在取消，当前页完成后即可关闭。";e.Cancel=true; } };
        }

        private Button MakeButton(string text,EventHandler click,int width)
        {
            Button b=new YoukaiButton { Text=text,Width=width,Height=34,Margin=new Padding(0,0,8,0) };
            b.Click+=click;editing.Add(b);return b;
        }
        private Label MakeLabel(string text) { return new Label { Text=text,Dock=DockStyle.Fill,TextAlign=ContentAlignment.MiddleLeft,ForeColor=Y.Muted }; }
        private ComboBox MakeCombo(string[] values) { ComboBox box=new YoukaiCombo { DropDownStyle=ComboBoxStyle.DropDownList,Dock=DockStyle.Fill,Margin=new Padding(0,0,10,0) };box.Items.AddRange(values);box.SelectedIndex=0;editing.Add(box);return box; }
        private NumericUpDown MarginInput(FlowLayoutPanel row,string label)
        {
            row.Controls.Add(new Label { Text=label,AutoSize=true,ForeColor=Y.Muted,Margin=new Padding(0,5,7,0) });
            NumericUpDown value=new NumericUpDown { Minimum=0,Maximum=250,DecimalPlaces=1,Increment=0.5M,Width=76,Margin=new Padding(0,1,18,0),BackColor=Y.Bg,ForeColor=Y.Text,BorderStyle=BorderStyle.FixedSingle };row.Controls.Add(value);return value;
        }
        private NumericUpDown ImageDimensionInput(FlowLayoutPanel row,string label,decimal initial)
        {
            row.Controls.Add(new Label { Text=label,AutoSize=true,ForeColor=Y.Muted,Margin=new Padding(0,6,6,0) });
            NumericUpDown value=new NumericUpDown { Minimum=0.01M,Maximum=127M,DecimalPlaces=2,Increment=0.1M,Value=initial,Width=82,Margin=new Padding(0,3,16,0),BackColor=Y.Bg,ForeColor=Y.Text,BorderStyle=BorderStyle.FixedSingle,AccessibleName="图片"+label };
            row.Controls.Add(value);editing.Add(value);return value;
        }
        private void UpdateImageControls()
        {
            imageWidth.Enabled=imageHeight.Enabled=keepImageAspect.Enabled=customImageSize.Checked && !busy;
            imageSizeHint.Text=!customImageSize.Checked?"图片自动等比适应画布，水平、垂直居中。勾选后可设置统一的图片宽高。":keepImageAspect.Checked?"所有页面：图片按原比例完整放入指定宽高范围，水平、垂直居中。":"所有页面：按指定宽高缩放并水平、垂直居中。为避免图片变形，可勾选保持原图比例。";
        }
        private void OpenOutputDirectory()
        {
            try { string target=completedFile ?? output.Text;string folder=Path.GetDirectoryName(Path.GetFullPath(target));if(completedFile!=null&&File.Exists(completedFile))Process.Start("explorer.exe",string.Format("/select,\"{0}\"",completedFile));else if(Directory.Exists(folder))Process.Start(new ProcessStartInfo(folder){UseShellExecute=true});else status.Text="输出文件夹还不存在，请先选择保存位置。"; }
            catch(Exception error){MessageBox.Show(this,error.Message,"无法打开文件夹",MessageBoxButtons.OK,MessageBoxIcon.Information);}
        }
        private void ShowGuide(object sender,EventArgs e)
        {
            using(Form guide=new Form { Text="YOUKAI · 使用指南",ClientSize=new Size(720,600),BackColor=Y.Bg,ForeColor=Y.Text,StartPosition=FormStartPosition.CenterParent,Font=Y.Font(14),Icon=Y.LoadIcon() })
            {
                Label text=new Label { Dock=DockStyle.Fill,Padding=new Padding(28),Text="PDF 转图片 PPT\n\n01  添加 PDF，调整合并顺序\n封面放第一位，每页 PDF 生成一张幻灯片。\n\n02  预览与裁切\n默认按成品边界去掉外围色条、定位线和印刷信息。\n没有成品边界时保留整页，也可手动设置四周裁切毫米数。\n\n03  选择保存位置，开始转换\n可勾选自定义图片尺寸，按厘米设置宽高，图片始终居中。\n保持原图比例时，图片完整放入设定范围；不勾选则按宽高缩放。\n效果预览可检查 PPT 布局和裁切细节。\n\n每张幻灯片是一张整图，图片里的文字无法单独编辑。\n不需要智能体、账号或联网。原 PDF 保持不变。\n\nYOUKAI STUDIO  /  LOCAL FIRST" };guide.Controls.Add(text);guide.Shown+=delegate{Y.DarkTitle(guide.Handle);};guide.ShowDialog(this);
            }
        }

        private string NewOutputPath() { string p=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),"合并_图片版.pptx");if(File.Exists(p)) p=Path.Combine(Path.GetDirectoryName(p),"合并_图片版_"+DateTime.Now.ToString("yyyyMMdd_HHmmss")+".pptx");return p; }
        private ConversionOptions Options() { return new ConversionOptions { Dpi=new int[] {200,300,400}[quality.SelectedIndex],Crop=new string[] {"trim","none","manual"}[crop.SelectedIndex],Aspect=new string[] {"original","16:9","4:3"}[aspect.SelectedIndex],TopMm=(double)top.Value,BottomMm=(double)bottom.Value,LeftMm=(double)left.Value,RightMm=(double)right.Value,CustomImageSize=customImageSize.Checked,ImageWidthCm=(double)imageWidth.Value,ImageHeightCm=(double)imageHeight.Value,KeepImageAspect=keepImageAspect.Checked }; }
        private void AddFiles(object sender,EventArgs e) { using(OpenFileDialog dialog=new OpenFileDialog { Filter="PDF 文件 (*.pdf)|*.pdf",Multiselect=true,Title="选择要合并的 PDF" }) if(dialog.ShowDialog()==DialogResult.OK) AddPaths(dialog.FileNames); }
        private void AddPaths(IEnumerable<string> paths)
        {
            if(busy) return;
            foreach(string file in paths)
            {
                if(!file.EndsWith(".pdf",StringComparison.OrdinalIgnoreCase)||!File.Exists(file)||files.Items.Cast<ListViewItem>().Any(x=>string.Equals((string)x.Tag,file,StringComparison.OrdinalIgnoreCase))) continue;
                try
                {
                    int count;using(PdfFile pdf=new PdfFile(file)) count=pdf.Count;
                    ListViewItem item=new ListViewItem("");item.SubItems.Add(Path.GetFileName(file));item.SubItems.Add(count.ToString());item.SubItems.Add(Path.GetDirectoryName(file));item.Tag=Path.GetFullPath(file);files.Items.Add(item);
                }
                catch(Exception error) { MessageBox.Show(this,error.Message,"无法添加",MessageBoxButtons.OK,MessageBoxIcon.Information); }
            }
            Renumber();
        }
        private void Renumber() { int total=0;for(int i=0;i<files.Items.Count;i++) { files.Items[i].Text=(i+1).ToString();int n;if(int.TryParse(files.Items[i].SubItems[2].Text,out n)) total+=n; } summary.Text="共 "+files.Items.Count+" 个 PDF，"+total+" 页。按列表顺序合并，可用上移、下移调整。"; }
        private void Remove(object sender,EventArgs e) { if(!busy) { foreach(ListViewItem item in files.SelectedItems) files.Items.Remove(item);Renumber(); } }
        private void MoveSelected(int delta)
        {
            if(busy || files.SelectedItems.Count!=1) return;
            ListViewItem item=files.SelectedItems[0];int index=item.Index,target=index+delta;if(target<0 || target>=files.Items.Count) return;
            files.Items.RemoveAt(index);files.Items.Insert(target,item);item.Selected=true;item.EnsureVisible();Renumber();
        }
        private void OnDragEnter(object sender,DragEventArgs e) { e.Effect=!busy && e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None; }
        private void OnDragDrop(object sender,DragEventArgs e) { if(!busy && e.Data.GetDataPresent(DataFormats.FileDrop)) AddPaths((string[])e.Data.GetData(DataFormats.FileDrop)); }
        private void ChooseOutput(object sender,EventArgs e) { using(SaveFileDialog dialog=new SaveFileDialog { Filter="PowerPoint 演示文稿 (*.pptx)|*.pptx",DefaultExt="pptx",FileName=Path.GetFileName(output.Text),OverwritePrompt=false,Title="保存图片版 PPT" }) if(dialog.ShowDialog()==DialogResult.OK) output.Text=dialog.FileName; }
        private void Preview(object sender,EventArgs e)
        {
            if(busy || files.Items.Count==0) return;
            ListViewItem item=files.SelectedItems.Count>0 ? files.SelectedItems[0] : files.Items[0];
            try
            {
                Cursor=Cursors.WaitCursor;
                ConversionOptions opts=Options();
                List<string> paths=files.Items.Cast<ListViewItem>().Select(x=>(string)x.Tag).ToList();
                using(Bitmap cropped=Converter.Preview((string)item.Tag,opts))
                using(Bitmap image=Converter.PreviewSlide(paths,(string)item.Tag,opts))
                using(Form window=new Form { Text="效果预览 · "+item.SubItems[1].Text+" · 第 1 页",ClientSize=new Size(1040,720),StartPosition=FormStartPosition.CenterParent,Font=Font,BackColor=Y.Bg,ForeColor=Y.Text,Icon=Y.LoadIcon(),AutoScaleMode=AutoScaleMode.Dpi })
                {
                    PictureBox picture=new PictureBox { Dock=DockStyle.Fill,SizeMode=PictureBoxSizeMode.Zoom,Image=image,Padding=new Padding(12) };window.Controls.Add(picture);
                    FlowLayoutPanel previewToolbar=new FlowLayoutPanel { Dock=DockStyle.Top,Height=42,Padding=new Padding(12,5,0,0),BackColor=Y.Surface };
                    RadioButton slideView=new RadioButton { Text="PPT 布局",Checked=true,AutoSize=true,Margin=new Padding(0,4,24,0) };
                    RadioButton cropView=new RadioButton { Text="裁切细节",AutoSize=true,Margin=new Padding(0,4,0,0) };
                    previewToolbar.Controls.Add(slideView);previewToolbar.Controls.Add(cropView);window.Controls.Add(previewToolbar);
                    slideView.CheckedChanged+=delegate { picture.Image=slideView.Checked?image:cropped; };
                    window.Controls.Add(new Label { Dock=DockStyle.Bottom,Height=42,Text="PPT 布局显示实际留白和居中效果；裁切细节可放大查看页面内容。",TextAlign=ContentAlignment.MiddleCenter,BackColor=Y.Surface,ForeColor=Y.Muted });
                    window.Shown+=delegate {Y.DarkTitle(window.Handle);};Cursor=Cursors.Default;window.ShowDialog(this);
                }
            }
            catch(Exception error) { MessageBox.Show(this,error.Message,"预览失败",MessageBoxButtons.OK,MessageBoxIcon.Information); }
            finally { Cursor=Cursors.Default; }
        }
        private void Start(object sender,EventArgs e)
        {
            if(busy) return;
            if(files.Items.Count==0) { status.Text="请先添加至少一个 PDF。";return; }
            string target=output.Text.Trim();
            try { target=Path.GetFullPath(target);if(File.Exists(target)) { status.Text="已有同名文件，请选择新的保存文件名。";return; } } catch { status.Text="请选择有效的保存位置。";return; }
            List<string> paths=files.Items.Cast<ListViewItem>().Select(x=>(string)x.Tag).ToList();
            ConversionOptions opts=Options();
            cancellation=new CancellationTokenSource();busy=true;completedFile=null;openFolder.Enabled=false;
            foreach(Control c in editing) c.Enabled=false;marginRow.Enabled=false;files.Enabled=false;cancel.Enabled=true;progress.Value=0;status.Text="正在准备页面…";
            worker=new BackgroundWorker { WorkerReportsProgress=true };
            worker.DoWork+=delegate(object s,DoWorkEventArgs ev) { ev.Result=Converter.Convert(paths,target,opts,delegate(int done,int total,string name) { worker.ReportProgress(done*100/total,new object[] {done,total,name}); },cancellation.Token); };
            worker.ProgressChanged+=delegate(object s,ProgressChangedEventArgs ev) { if(!busy||!object.ReferenceEquals(s,worker))return;progress.Value=ev.ProgressPercentage;object[] state=(object[])ev.UserState;status.Text="正在转换 "+state[0]+" / "+state[1]+" 页 · "+state[2]; };
            worker.RunWorkerCompleted+=delegate(object s,RunWorkerCompletedEventArgs ev)
            {
                busy=false;foreach(Control c in editing)c.Enabled=true;marginRow.Enabled=crop.SelectedIndex==2;UpdateImageControls();files.Enabled=true;cancel.Enabled=false;
                cancellation.Dispose();cancellation=null;
                if(ev.Error!=null)
                {
                    progress.Value=0;
                    if(ev.Error is OperationCanceledException) status.Text="已取消，未生成不完整的 PPT。";
                    else { status.Text="转换未完成。";MessageBox.Show(this,ev.Error.Message,"转换失败",MessageBoxButtons.OK,MessageBoxIcon.Information); }
                }
                else
                {
                    ConversionResult result=(ConversionResult)ev.Result;completedFile=result.Output;openFolder.Enabled=true;progress.Value=100;
                    status.Text="完成 · "+result.Slides+" 页，"+(result.Bytes/1048576.0).ToString("0.0")+" MB";
                    if(result.UntrimmedPages>0) status.Text+=" · "+result.UntrimmedPages+" 页无成品边界，已保留整页";
                }
                worker.Dispose();worker=null;
            };
            worker.RunWorkerAsync();
        }
        public void ManualDemo(){crop.SelectedIndex=2;top.Value=14;bottom.Value=14;left.Value=15;right.Value=15;}
        public void Demo()
        {
            files.Items.Add(new ListViewItem(new string[] {"1","TVB-江湖 PPT首页.pdf","1",@"E:\work\PDF转换PPT"}));
            files.Items.Add(new ListViewItem(new string[] {"2","TVB江湖-凤栖梧-效果图-1020-2.pdf","24",@"E:\work\PDF转换PPT"}));
            Renumber();output.Text=@"D:\演示文稿\TVB江湖_图片版.pptx";
        }
    }
}
