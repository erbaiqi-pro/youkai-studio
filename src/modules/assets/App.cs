using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace CardAssets
{
    public class MainForm : Form
    {
        TextBox source = new TextBox(), output = new TextBox();
        ComboBox mode = new DarkComboBox(), sheets = new DarkComboBox(), cardColumn = new DarkComboBox(), nameColumn = new DarkComboBox();
        NumericUpDown startRow = new NumericUpDown();
        CheckBox recursive = new CheckBox();
        DataGridView grid = new AssetGrid();
        Label summary = new Label(), tableLabel = new Label();
        Button preview = new Button(), run = new Button(), cancel = new Button(), manualMatch = new Button(), fuzzyMatch = new Button();
        SignalProgress progress = new SignalProgress();
        Panel settings = new SettingsPanel();
        readonly ToolTip hints = new ToolTip();
        Label sourceLabel, outputLabel, numberLabel, nameLabel, modeNote, matchNote, footerNote, folderNote;
        Button browseOutput, exportScript, openOutput;
        WorkflowStrip workflow = new WorkflowStrip();
        List<Sheet> tables = new List<Sheet>();
        List<Job> jobs = new List<Job>();
        List<string> scannedFiles = new List<string>();
        volatile bool stopping;
        bool busy, loading, finished;
        Color ink = YoukaiTheme.Text, blue = YoukaiTheme.Yellow;
        public MainForm()
        {
            Text = "YOUKAI · 素材命名助手"; Size = new Size(1220, 930); MinimumSize = new Size(1180, 840);
            Icon = YoukaiTheme.LoadIcon();
            StartPosition = FormStartPosition.CenterScreen; Font = new Font("Microsoft YaHei UI", 9F); BackColor = YoukaiTheme.Background; ForeColor = ink;
            AutoScaleMode = AutoScaleMode.Dpi;
            var root = new TableLayoutPanel { Dock = DockStyle.Fill, BackColor = YoukaiTheme.Background, Padding = new Padding(20, 0, 20, 8), RowCount = 6, ColumnCount = 1 };
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 0)); root.RowStyles.Add(new RowStyle(SizeType.Absolute, 48)); root.RowStyles.Add(new RowStyle(SizeType.Absolute, 270));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 92)); root.RowStyles.Add(new RowStyle(SizeType.Percent, 100)); root.RowStyles.Add(new RowStyle(SizeType.Absolute, 88)); Controls.Add(root);
            
            workflow.Dock = DockStyle.Fill; root.Controls.Add(workflow,0,1);
            settings.Dock = DockStyle.Fill; settings.BackColor = YoukaiTheme.Surface; root.Controls.Add(settings, 0, 2);
            AddLabel(settings, "处理方式", 16, 18); mode.SetBounds(102, 13, 394, 30); mode.DropDownStyle = ComboBoxStyle.DropDownList;
            mode.Items.AddRange(new object[] { "按卡号批量改名（输出副本）", "按卡号改名 + TIF 转 PSD", "仅 TIF 转 PSD（保留原文件名，无需表格）", "文件夹批量改名（编号 + 姓名，原位置）" }); mode.SelectedIndex = 0; settings.Controls.Add(mode);
            recursive.Text = "包含子文件夹"; recursive.SetBounds(520, 16, 140, 28); settings.Controls.Add(recursive);
            modeNote = new Label { Text = "两个目录均支持拖入文件夹 ↓", AutoSize = true, ForeColor = YoukaiTheme.Muted, Location = new Point(684, 20) }; settings.Controls.Add(modeNote);
            sourceLabel = AddLabel(settings, "素材目录", 16, 60); source.SetBounds(102, 54, 790, 28); source.Anchor = AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Top; settings.Controls.Add(source);
            var browseSource = ButtonAt(settings, "选择目录", 905, 52, 120); browseSource.Anchor = AnchorStyles.Right | AnchorStyles.Top;
            outputLabel = AddLabel(settings, "输出目录", 16, 101); output.SetBounds(102, 95, 790, 28); output.Anchor = AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Top; settings.Controls.Add(output);
            browseOutput = ButtonAt(settings, "选择目录", 905, 93, 120); browseOutput.Anchor = AnchorStyles.Right | AnchorStyles.Top;
            folderNote = new Label { Text = "原位置改名：编号 + 表中姓名。只处理直接子文件夹，文件夹内的文件保持不变。", AutoSize = true, Location = new Point(102, 101), Visible = false }; settings.Controls.Add(folderNote);
            var import = ButtonAt(settings, "导入 Excel / CSV", 16, 138, 174); var paste = ButtonAt(settings, "粘贴表格", 202, 138, 116);
            tableLabel.Text = "支持 .xlsx / .csv / .tsv，可直接复制 Excel 的两列或整张表"; tableLabel.SetBounds(333, 147, 690, 25); tableLabel.ForeColor = Color.FromArgb(104, 116, 131); settings.Controls.Add(tableLabel);
            AddLabel(settings, "工作表", 16, 192); sheets.SetBounds(76, 186, 198, 29);
            numberLabel = AddLabel(settings, "卡号列", 289, 192); cardColumn.SetBounds(349, 186, 165, 29); cardColumn.DropDownWidth = 280;
            nameLabel = AddLabel(settings, "素材文件名列", 530, 192); nameColumn.SetBounds(632, 186, 190, 29);
            AddLabel(settings, "数据起始行", 838, 192); startRow.SetBounds(930, 186, 86, 29); startRow.Minimum = 1; startRow.Maximum = 100001; startRow.Value = 1;
            foreach (var combo in new[] { sheets, cardColumn, nameColumn }) { combo.DropDownStyle = ComboBoxStyle.DropDownList; settings.Controls.Add(combo); } settings.Controls.Add(startRow);
            foreach(Control c in settings.Controls)c.Top+=38;
            var toolbar = new Panel { Dock = DockStyle.Fill };
            preview = ButtonAt(toolbar, "02 / 预览匹配", 0, 9, 135); ((TechButton)preview).Primary=true; var selectAll = ButtonAt(toolbar, "全选", 145, 9, 70); var selectNone = ButtonAt(toolbar, "取消全选", 222, 9, 92);
            exportScript = ButtonAt(toolbar, "导出 PS 脚本", 324, 9, 133);
            summary.SetBounds(470, 17, 615, 24); summary.Text = "拖入素材目录并导入表格后，点击预览。"; toolbar.Controls.Add(summary); root.Controls.Add(toolbar, 0, 3);
            manualMatch = ButtonAt(toolbar, "手动匹配", 0, 49, 135); manualMatch.Enabled = false;
            fuzzyMatch = ButtonAt(toolbar, "模糊匹配缺失项", 145, 49, 172); fuzzyMatch.Enabled = false;
            matchNote = new Label { Text = "先精准匹配，再为缺失项手动选文件或核对模糊候选。", AutoSize = true, Location = new Point(330, 58), ForeColor = YoukaiTheme.Muted }; toolbar.Controls.Add(matchNote);
            hints.SetToolTip(manualMatch, "为当前选中的行指定素材，也可以双击该行"); hints.SetToolTip(fuzzyMatch, "仅搜索精准匹配未找到的素材，核对候选后应用");
            grid.Dock = DockStyle.Fill; grid.BackgroundColor = YoukaiTheme.Surface; grid.BorderStyle = BorderStyle.None; grid.AllowUserToAddRows = false; grid.AllowUserToDeleteRows = false;
            grid.RowHeadersVisible = false; grid.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill; grid.SelectionMode = DataGridViewSelectionMode.FullRowSelect; grid.MultiSelect = false;
            grid.EnableHeadersVisualStyles = false; grid.ColumnHeadersDefaultCellStyle.BackColor = YoukaiTheme.Raised; grid.ColumnHeadersDefaultCellStyle.ForeColor = YoukaiTheme.Muted;
            grid.ColumnHeadersDefaultCellStyle.SelectionBackColor=YoukaiTheme.Raised; grid.ColumnHeadersBorderStyle=DataGridViewHeaderBorderStyle.Single;
            grid.ColumnHeadersDefaultCellStyle.Font = new Font(Font, FontStyle.Bold); grid.ColumnHeadersHeight = 40; grid.RowTemplate.Height = 42;
            grid.GridColor=YoukaiTheme.Border; grid.CellBorderStyle=DataGridViewCellBorderStyle.SingleHorizontal;
            grid.DefaultCellStyle.BackColor=YoukaiTheme.Surface;grid.DefaultCellStyle.ForeColor=YoukaiTheme.Text;grid.DefaultCellStyle.Padding=new Padding(8,0,3,0);
            grid.AlternatingRowsDefaultCellStyle.BackColor = Color.FromArgb(23,25,29); grid.DefaultCellStyle.SelectionBackColor = Color.FromArgb(47,49,29); grid.DefaultCellStyle.SelectionForeColor = ink;
            grid.Columns.Add(new DataGridViewCheckBoxColumn { Name = "selected", HeaderText = "选择", FillWeight = 45 });
            AddColumn("card", "卡号 / 输出名称", 130); AddColumn("requested", "表中素材名", 180); AddColumn("source", "匹配的文件", 230); AddColumn("target", "输出文件名", 180); AddColumn("status", "状态", 110);
            int[] weights = {45,130,180,230,180,110}; for (int c=0;c<weights.Length;c++) grid.Columns[c].FillWeight=weights[c];
            grid.Columns[0].AutoSizeMode=DataGridViewAutoSizeColumnMode.None;grid.Columns[0].Width=58;
            grid.Columns[5].AutoSizeMode=DataGridViewAutoSizeColumnMode.None;grid.Columns[5].Width=112;
            root.Controls.Add(Youkai.RoundedPanel.Around(grid,YoukaiTheme.Surface), 0, 4);
            var footer = new Panel { Dock = DockStyle.Fill };
            root.Controls.Add(footer, 0, 5);
            progress.SetBounds(0, 13, 465, 9); footer.Controls.Add(progress);
            footerNote = new Label { Text = "双击行可指定素材 · 同名文件不覆盖\nPSD 使用 Photoshop 原生另存为", Location = new Point(0, 32), AutoSize = true, ForeColor = YoukaiTheme.Muted }; footer.Controls.Add(footerNote);
            openOutput = ButtonAt(footer, "打开输出目录", 655, 21, 145); openOutput.Anchor = AnchorStyles.Right | AnchorStyles.Top;
            cancel = ButtonAt(footer, "停止", 810, 21, 80); cancel.Enabled = false; cancel.Anchor = AnchorStyles.Right | AnchorStyles.Top;
            run = ButtonAt(footer, "03 / 开始处理  →", 902, 17, 170); run.Height = 45; ((TechButton)run).Primary=true; run.Anchor = AnchorStyles.Right | AnchorStyles.Top; run.Enabled = false;
            YoukaiTheme.Apply(root);
            EnableFolderDrop(source,browseSource,true,settings,sourceLabel);EnableFolderDrop(output,browseOutput,false,outputLabel);
            grid.CellPainting+=PaintGridCell;
            Shown+=delegate { YoukaiTheme.DarkTitle(Handle); };
            browseSource.Click += delegate { using (var d = new FolderBrowserDialog { Description = "选择存放原素材的目录" }) if (d.ShowDialog() == DialogResult.OK) SetDirectory(source,d.SelectedPath,true); };
            browseOutput.Click += delegate { using (var d = new FolderBrowserDialog { Description = "选择输出目录" }) if (d.ShowDialog() == DialogResult.OK) output.Text = d.SelectedPath; };
            import.Click += delegate { Import(); }; paste.Click += delegate { Paste(); };
            sheets.SelectedIndexChanged += delegate { ConfigureColumns(); };
            foreach (var tb in new[] { source, output }) tb.TextChanged += delegate { InvalidatePreview(); };
            foreach (var cb in new[] { cardColumn, nameColumn }) cb.SelectedIndexChanged += delegate { InvalidatePreview(); };
            startRow.ValueChanged += delegate { InvalidatePreview(); }; recursive.CheckedChanged += delegate { InvalidatePreview(); };
            mode.SelectedIndexChanged += delegate { InvalidatePreview(); bool needTable = mode.SelectedIndex != 2; foreach (var control in new Control[] { import, paste, sheets, cardColumn, nameColumn, startRow }) control.Enabled = needTable; UpdateMode(); ConfigureColumns(); };
            preview.Click += delegate { Preview(); }; run.Click += delegate { Run(); }; cancel.Click += delegate { stopping = true; cancel.Enabled = false; summary.Text = "将在当前文件处理完成后停止…"; };
            exportScript.Click += delegate { ExportScript(); };
            selectAll.Click += delegate { SelectRows(true); }; selectNone.Click += delegate { SelectRows(false); };
            grid.CurrentCellDirtyStateChanged += delegate { if (grid.IsCurrentCellDirty) grid.CommitEdit(DataGridViewDataErrorContexts.Commit); };
            grid.CellValueChanged += delegate(object sender, DataGridViewCellEventArgs e) { if (!loading && !busy && !finished && e.RowIndex >= 0 && e.ColumnIndex == 0 && e.RowIndex < jobs.Count) { jobs[e.RowIndex].Selected = Convert.ToBoolean(grid.Rows[e.RowIndex].Cells[0].Value); Planner.Validate(jobs); RefreshRows(); } };
            grid.CellDoubleClick += delegate(object sender, DataGridViewCellEventArgs e) { if (e.RowIndex >= 0) Manual(e.RowIndex); };
            grid.SelectionChanged += delegate { UpdateMatchButtons(); };
            manualMatch.Click += delegate { if (grid.CurrentRow != null) Manual(grid.CurrentRow.Index); };
            fuzzyMatch.Click += delegate { Fuzzy(); };
            openOutput.Click += delegate { string path = FolderMode ? source.Text : output.Text; if (Directory.Exists(path)) System.Diagnostics.Process.Start("explorer.exe", "\"" + Path.GetFullPath(path) + "\""); else MessageBox.Show(this, "目录尚未创建，请先选择有效目录。", "提示"); };
            FormClosing += delegate(object sender, FormClosingEventArgs e) { if (busy) { e.Cancel = true; MessageBox.Show(this, "请先点“停止”，等待当前文件处理完成后再关闭。", "正在处理"); } };
        }
        public bool IsBusy { get { return busy; } }
        bool FolderMode { get { return mode.SelectedIndex == 3; } }
        void UpdateMode()
        {
            output.Visible = outputLabel.Visible = browseOutput.Visible = !FolderMode;
            recursive.Enabled = recursive.Visible = !FolderMode; exportScript.Enabled = exportScript.Visible = !FolderMode; fuzzyMatch.Visible = true; folderNote.Visible = FolderMode;
            fuzzyMatch.Text = FolderMode ? "模糊匹配文件夹" : "模糊匹配缺失项";
            hints.SetToolTip(fuzzyMatch, FolderMode ? "搜索未找到或有多个候选的姓名，核对文件夹后应用" : "仅搜索精准匹配未找到的素材，核对候选后应用");
            workflow.FolderMode = FolderMode; workflow.Invalidate();
            summary.Left = FolderMode ? 324 : 470;
            sourceLabel.Text = FolderMode ? "父文件夹" : "素材目录";
            numberLabel.Text = FolderMode ? "编号列" : "卡号列"; nameLabel.Text = FolderMode ? "姓名列" : "素材文件名列";
            modeNote.Text = FolderMode ? "拖入包含人物文件夹的父目录 ↓" : "两个目录均支持拖入文件夹 ↓";
            matchNote.Text = FolderMode ? "只搜索直接子文件夹；近似人名需核对后采用。" : "先精准匹配，再为缺失项手动选文件或核对模糊候选。";
            matchNote.Left = 330;
            footerNote.Text = FolderMode ? "原位置改名 · 文件夹内的文件保持不变\n目标名称 = 编号 + 表中姓名（例：001唐钱婷）" : "双击行可指定素材 · 同名文件不覆盖\nPSD 使用 Photoshop 原生另存为";
            openOutput.Text = FolderMode ? "打开父文件夹" : "打开输出目录";
            grid.Columns["card"].HeaderText = FolderMode ? "编号" : "卡号 / 输出名称";
            grid.Columns["requested"].HeaderText = FolderMode ? "表中姓名" : "表中素材名";
            grid.Columns["source"].HeaderText = FolderMode ? "原文件夹名" : "匹配的文件";
            grid.Columns["target"].HeaderText = FolderMode ? "新文件夹名" : "输出文件名";
            hints.SetToolTip(cardColumn, FolderMode ? "选择表中编号列（纯数字至少补足三位），或选择按表格顺序自动编号" : "选择卡号列");
            UpdateMatchButtons();
        }
        public static string DroppedFolder(IDataObject data)
        {
            try
            {
                if(data==null||!data.GetDataPresent(DataFormats.FileDrop))return null;
                var paths=data.GetData(DataFormats.FileDrop) as string[];
                if(paths==null||paths.Length!=1||!Directory.Exists(paths[0]))return null;
                return Path.GetFullPath(paths[0]);
            }
            catch {return null;}
        }
        void SetDirectory(TextBox box,string path,bool isSource)
        {
            string previous=source.Text;
            bool autoOutput=String.IsNullOrWhiteSpace(output.Text);
            if(isSource&&!autoOutput&&!String.IsNullOrWhiteSpace(previous))
                try{autoOutput=String.Equals(output.Text,Path.Combine(previous,"卡号命名结果"),StringComparison.OrdinalIgnoreCase);}catch(ArgumentException){}
            box.Text=Path.GetFullPath(path);
            if(isSource&&autoOutput)output.Text=Path.Combine(box.Text,"卡号命名结果");
            box.SelectionStart=box.TextLength;box.SelectionLength=0;
        }
        void EnableFolderDrop(TextBox box,Button button,bool isSource,params Control[] extraTargets)
        {
            hints.SetToolTip(box,"拖入一个文件夹，或直接输入目录路径");hints.SetToolTip(button,"点击选择目录，也可以把文件夹拖到这里");
            foreach(Control target in new Control[]{box,button}.Concat(extraTargets))
            {
                target.AllowDrop=true;
                DragEventHandler enter=delegate(object sender,DragEventArgs e)
                {
                    bool valid=!busy&&settings.Enabled&&box.Visible&&DroppedFolder(e.Data)!=null&&(e.AllowedEffect&DragDropEffects.Copy)!=0;
                    e.Effect=valid?DragDropEffects.Copy:DragDropEffects.None;
                    box.BackColor=valid?Color.FromArgb(58,61,24):YoukaiTheme.Background;
                    box.ForeColor=valid?YoukaiTheme.Yellow:YoukaiTheme.Text;
                };
                target.DragEnter+=enter;target.DragOver+=enter;
                target.DragLeave+=delegate{box.BackColor=YoukaiTheme.Background;box.ForeColor=YoukaiTheme.Text;};
                target.DragDrop+=delegate(object sender,DragEventArgs e)
                {
                    box.BackColor=YoukaiTheme.Background;box.ForeColor=YoukaiTheme.Text;
                    if(busy||!settings.Enabled||!box.Visible)return;
                    string path=DroppedFolder(e.Data);
                    if(path==null)return;
                    try{SetDirectory(box,path,isSource);}catch(Exception ex){Error(ex);}
                };
            }
        }
        void PaintGridCell(object sender,DataGridViewCellPaintingEventArgs e)
        {
            if(e.RowIndex<0 || (e.ColumnIndex!=0&&e.ColumnIndex!=5))return;
            e.Paint(e.ClipBounds,DataGridViewPaintParts.Background|DataGridViewPaintParts.SelectionBackground|DataGridViewPaintParts.Border);
            if(e.ColumnIndex==0)
            {
                bool selected=Convert.ToBoolean(e.Value);
                var r=new Rectangle(e.CellBounds.X+(e.CellBounds.Width-14)/2,e.CellBounds.Y+(e.CellBounds.Height-14)/2,14,14);
                using(var b=new SolidBrush(selected?YoukaiTheme.Yellow:YoukaiTheme.Background))e.Graphics.FillRectangle(b,r);
                using(var p=new Pen(selected?YoukaiTheme.Yellow:YoukaiTheme.Muted))e.Graphics.DrawRectangle(p,r);
                if(selected)using(var p=new Pen(YoukaiTheme.Background,2)){e.Graphics.DrawLine(p,r.X+3,r.Y+7,r.X+6,r.Y+10);e.Graphics.DrawLine(p,r.X+6,r.Y+10,r.X+11,r.Y+4);}
            }
            else
            {
                Color accent=e.CellStyle.ForeColor;
                using(var b=new SolidBrush(accent))e.Graphics.FillRectangle(b,e.CellBounds.X+12,e.CellBounds.Y+18,4,6);
                TextRenderer.DrawText(e.Graphics,Convert.ToString(e.Value),e.CellStyle.Font,new Rectangle(e.CellBounds.X+23,e.CellBounds.Y,e.CellBounds.Width-25,e.CellBounds.Height),accent,TextFormatFlags.VerticalCenter|TextFormatFlags.EndEllipsis);
            }
            e.Handled=true;
        }
        protected override void Dispose(bool disposing)
        {
            if(disposing)hints.Dispose();base.Dispose(disposing);
        }
        Label AddLabel(Control parent, string text, int x, int y) { var label = new Label { Text = text, AutoSize = true, Location = new Point(x, y) }; parent.Controls.Add(label); return label; }
        Button ButtonAt(Control parent, string text, int x, int y, int width) { var b = new TechButton { Text = text, Location = new Point(x, y), Size = new Size(width, 34), Font=new Font(Font,FontStyle.Bold) }; parent.Controls.Add(b); return b; }
        void AddColumn(string name, string text, int weight) { grid.Columns.Add(new DataGridViewTextBoxColumn { Name = name, HeaderText = text, FillWeight = weight, ReadOnly = true }); }
        void Error(Exception ex) { MessageBox.Show(this, ex.Message, "请检查", MessageBoxButtons.OK, MessageBoxIcon.Warning); }
        void InvalidatePreview() { if (loading || busy) return; jobs.Clear(); scannedFiles.Clear(); grid.Rows.Clear(); finished = false; run.Enabled = false; UpdateMatchButtons(); summary.Text = "设置已更新，请点击“预览匹配”。"; }
        void LoadTables(List<Sheet> value, string label)
        {
            tables = value; loading = true; sheets.Items.Clear(); foreach (var t in tables) sheets.Items.Add(t.Name); loading = false;
            tableLabel.Text = label; if (tables.Count > 0) sheets.SelectedIndex = 0;
        }
        void Import()
        {
            using (var d = new OpenFileDialog { Filter = "Excel 与文本表格|*.xlsx;*.csv;*.tsv|Excel 工作簿|*.xlsx|CSV / TSV|*.csv;*.tsv", Title = FolderMode ? "导入编号与姓名对照表" : "导入卡号与素材文件名对照表" })
                if (d.ShowDialog() == DialogResult.OK) try { LoadTables(Tables.Read(d.FileName), Path.GetFileName(d.FileName)); } catch (Exception ex) { Error(ex); }
        }
        void Paste()
        {
            using (var dialog = new Form { Text = "粘贴 Excel / WPS 表格", Size = new Size(820, 510), StartPosition = FormStartPosition.CenterParent, Font = Font })
            {
                dialog.BackColor=YoukaiTheme.Background; dialog.ForeColor=YoukaiTheme.Text;dialog.Icon=YoukaiTheme.LoadIcon();dialog.Shown+=delegate{YoukaiTheme.DarkTitle(dialog.Handle);};
                var box = new TextBox { Multiline = true, AcceptsReturn = true, AcceptsTab = true, ScrollBars = ScrollBars.Both, WordWrap = false, Dock = DockStyle.Fill };
                var top = new Label { Text = FolderMode ? "粘贴编号和姓名两列，或只粘贴姓名并选择自动编号。可包含表头。" : "复制包含卡号和素材文件名的表格区域后粘贴。可包含表头，也可粘贴两列数据。", Dock = DockStyle.Top, Height = 40, Padding = new Padding(8) };
                var ok = new TechButton { Text = "导入粘贴内容",Primary=true, Dock = DockStyle.Bottom, Height = 44, DialogResult = DialogResult.OK }; dialog.Controls.Add(box); dialog.Controls.Add(top); dialog.Controls.Add(ok);YoukaiTheme.Apply(dialog);
                try { if (Clipboard.ContainsText()) box.Text = Clipboard.GetText(); } catch { }
                if (dialog.ShowDialog(this) == DialogResult.OK) try { var rows = Tables.Parse(box.Text); if (rows.Count == 0) throw new Exception("请先粘贴表格内容。"); LoadTables(new List<Sheet> { new Sheet { Name = "粘贴内容", Rows = rows } }, "已导入粘贴内容"); } catch (Exception ex) { Error(ex); }
            }
        }
        void ConfigureColumns()
        {
            if (loading || sheets.SelectedIndex < 0) return;
            var sheet = tables[sheets.SelectedIndex]; int[] detected = FolderMode ? FolderRenamer.Detect(sheet) : Tables.Detect(sheet); loading = true;
            int count = sheet.Rows.Count == 0 ? 2 : Math.Max(2, sheet.Rows.Max(r => r.Count));
            cardColumn.Items.Clear(); nameColumn.Items.Clear();
            for (int c = 0; c < count; c++) { string caption = "第 " + (c + 1) + " 列"; if (detected[0] >= 0) caption += " · " + Tables.Cell(sheet.Rows[detected[0]], c); cardColumn.Items.Add(caption); nameColumn.Items.Add(caption); }
            if (FolderMode) cardColumn.Items.Add("自动编号（按表格顺序 001 起）");
            cardColumn.SelectedIndex = detected[1] < 0 ? count : detected[1]; nameColumn.SelectedIndex = detected[2]; startRow.Value = detected[0] + 2; loading = false; InvalidatePreview();
        }
        void Preview()
        {
            try
            {
                grid.EndEdit();
                if (!Directory.Exists(source.Text)) throw new Exception("请选择有效的素材目录。");
                if (!FolderMode && (String.IsNullOrWhiteSpace(output.Text) || !Path.IsPathRooted(output.Text))) throw new Exception("请选择有效的完整输出目录。");
                if (!FolderMode && String.Equals(Path.GetFullPath(source.Text).TrimEnd('\\'), Path.GetFullPath(output.Text).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)) throw new Exception("请选择与素材目录不同的输出目录，以保留原文件。");
                if (mode.SelectedIndex != 2 && (sheets.SelectedIndex < 0 || cardColumn.SelectedIndex == nameColumn.SelectedIndex)) throw new Exception(FolderMode ? "请导入表格，并分别选择编号列、姓名列；无编号列时可选择自动编号。" : "请导入对照表，并分别选择卡号列、素材文件名列。");
                UseWaitCursor = true;
                var files = FolderMode ? new List<string>() : Planner.Scan(source.Text, output.Text, recursive.Checked);
                jobs = FolderMode ? FolderRenamer.Build(tables[sheets.SelectedIndex], (int)startRow.Value - 1, cardColumn.SelectedIndex == cardColumn.Items.Count - 1 ? -1 : cardColumn.SelectedIndex, nameColumn.SelectedIndex, source.Text) : Planner.Build(mode.SelectedIndex == 2 ? null : tables[sheets.SelectedIndex], (int)startRow.Value - 1, cardColumn.SelectedIndex, nameColumn.SelectedIndex, files, output.Text, mode.SelectedIndex);
                scannedFiles = files;
                finished = false; RefreshRows(); if (jobs.Count == 0) summary.Text = "没有可处理的数据。请检查目录、工作表和数据起始行。";
            }
            catch (Exception ex) { Error(ex); }
            finally { UseWaitCursor = false; }
        }
        void RefreshRows()
        {
            loading = true;
            if (grid.Rows.Count != jobs.Count) { grid.Rows.Clear(); foreach (var j in jobs) grid.Rows.Add(j.Selected, j.Card, j.Requested, Path.GetFileName(j.Source), Path.GetFileName(j.Target), j.Status); }
            for (int i = 0; i < jobs.Count; i++)
            {
                var j = jobs[i]; var r = grid.Rows[i]; r.Cells[0].Value = j.Selected; r.Cells[3].Value = Path.GetFileName(j.Source); r.Cells[4].Value = Path.GetFileName(j.Target); r.Cells[5].Value = j.Status;
                r.Cells[3].ToolTipText = j.Source; r.Cells[4].ToolTipText = j.Target; r.Cells[5].ToolTipText = j.Detail;
                r.Cells[5].Style.ForeColor = j.Status == "成功" ? YoukaiTheme.Green : j.Status == "失败" ? YoukaiTheme.Pink : j.Status == "未处理" ? YoukaiTheme.Muted : j.Ready ? YoukaiTheme.Yellow : YoukaiTheme.Orange;
            }
            int good = jobs.Count(j => j.Selected && j.Ready), bad = jobs.Count(j => j.Selected && !j.Ready && j.Status != "已对齐"), missing = jobs.Count(CanFuzzyMatch), aligned = jobs.Count(j => j.Status == "已对齐");
            if (!busy) summary.Text = "共 " + jobs.Count + " 项  ·  可处理 " + good + " 项  ·  需检查 " + bad + " 项" + (aligned > 0 ? "  ·  已对齐 " + aligned + " 项" : missing > 0 ? "  ·  缺失 " + missing + " 项" : "");
            run.Enabled = good > 0 && !busy && !finished; loading = false; UpdateMatchButtons();
        }
        void UpdateMatchButtons()
        {
            var row = grid.CurrentRow; int index = row == null ? -1 : row.Index;
            manualMatch.Enabled = !busy && !finished && index >= 0 && index < jobs.Count;
            fuzzyMatch.Enabled = !busy && !finished && mode.SelectedIndex != 2 && jobs.Any(CanFuzzyMatch);
        }
        bool CanFuzzyMatch(Job job) { return FolderMode ? FolderRenamer.CanFuzzyMatch(job) : Planner.CanFuzzyMatch(job); }
        void Fuzzy()
        {
            if (busy || finished || mode.SelectedIndex == 2 || !jobs.Any(CanFuzzyMatch)) return;
            try
            {
                grid.EndEdit(); UseWaitCursor = true;
                using (var dialog = new FuzzyMatchDialog(jobs, new FuzzyMatcher(FolderMode ? FolderRenamer.Scan(source.Text) : scannedFiles, FolderMode), FolderMode))
                {
                    UseWaitCursor = false;
                    if (dialog.ShowDialog(this) != DialogResult.OK) return;
                    var errors = new List<string>();
                    foreach (var pair in dialog.Choices)
                    {
                        if (!CanFuzzyMatch(pair.Key)) continue;
                        try {
                            if (FolderMode) FolderRenamer.Bind(pair.Key, pair.Value.Path, source.Text, "模糊匹配（已确认）");
                            else Planner.Bind(pair.Key, pair.Value.Path, output.Text, mode.SelectedIndex == 1, "模糊匹配（已确认）");
                        }
                        catch (Exception ex) { errors.Add(pair.Key.Card + "：" + ex.Message); }
                    }
                    Planner.Validate(jobs); RefreshRows();
                    if (errors.Count > 0) throw new IOException(String.Join("\n", errors));
                }
            }
            catch (Exception ex) { Error(ex); }
            finally { UseWaitCursor = false; }
        }
        void SelectRows(bool selected) { if (busy || finished) return; foreach (var j in jobs) j.Selected = selected; Planner.Validate(jobs); RefreshRows(); }
        void Manual(int index)
        {
            if (busy || finished || index < 0 || index >= jobs.Count) return; var j = jobs[index];
            if (FolderMode)
            {
                using (var d = new FolderBrowserDialog { Description = "为 " + j.Card + j.Requested + " 指定直接子文件夹", SelectedPath = source.Text })
                    if (d.ShowDialog(this) == DialogResult.OK) try { FolderRenamer.Bind(j, d.SelectedPath, source.Text); Planner.Validate(jobs); RefreshRows(); } catch (Exception ex) { Error(ex); }
                return;
            }
            if (Planner.ValidCard(j.Card) != null) { MessageBox.Show(this, "请先在表格中修正卡号后重新导入。", "卡号无效"); return; }
            using (var d = new OpenFileDialog { Title = "为 " + j.Card + " 指定素材", InitialDirectory = source.Text, Filter = "素材文件|*.tif;*.tiff;*.psd;*.psb;*.png;*.jpg;*.jpeg;*.bmp;*.webp;*.gif;*.heic;*.ai;*.eps;*.pdf" })
                if (d.ShowDialog() == DialogResult.OK) try { if (mode.SelectedIndex == 2 && !Planner.IsTiff(d.FileName)) throw new Exception("仅转换模式请选择 TIF / TIFF 文件。"); Planner.Bind(j, d.FileName, output.Text, mode.SelectedIndex != 0, "手动匹配"); Planner.Validate(jobs); RefreshRows(); } catch (Exception ex) { Error(ex); }
        }
        void Run()
        {
            grid.EndEdit(); Planner.Validate(jobs); RefreshRows(); var todo = jobs.Where(j => j.Selected && j.Ready).ToList();
            if (todo.Count == 0) return;
            int skipped = jobs.Count(j => j.Selected && !j.Ready);
            bool folderMode = FolderMode;
            string resultDirectory = folderMode ? source.Text : output.Text;
            string msg = folderMode ? "将在以下目录内更改 " + todo.Count + " 个文件夹名称：\n" + source.Text + "\n\n新名称 = 编号 + 表中姓名；原文件夹名会改变。\n文件夹内的文件名和内容保持不变，同名目标不会覆盖。" : "将输出 " + todo.Count + " 个文件到：\n" + output.Text + "\n\n原素材会保留，已有文件不会覆盖。";
            if (skipped > 0) msg += "\n另有 " + skipped + (folderMode ? " 项无需处理或需检查，本次跳过。" : " 项存在问题，本次跳过。");
            if (todo.Any(j => j.Convert)) msg += "\n将调用 Photoshop 原生存储为 PSD，请先完成 Photoshop 的启动或登录。";
            if (MessageBox.Show(this, msg, "确认处理清单", MessageBoxButtons.OKCancel, MessageBoxIcon.Information) != DialogResult.OK) return;
            string report;
            try { Directory.CreateDirectory(resultDirectory); report = Path.Combine(resultDirectory, (folderMode ? "文件夹改名记录_" : "处理记录_") + DateTime.Now.ToString("yyyyMMdd_HHmmss") + "_" + Guid.NewGuid().ToString("N").Substring(0, 6) + ".csv"); using (var log = new StreamWriter(new FileStream(report, FileMode.CreateNew), new UTF8Encoding(true))) log.WriteLine(folderMode ? "编号,表中姓名,原文件夹,新文件夹,结果,说明" : "卡号,表中素材名,源文件,输出文件,结果,说明"); }
            catch (Exception ex) { Error(ex); return; }
            busy = true; stopping = false; settings.Enabled = false; preview.Enabled = false; run.Enabled = false; cancel.Enabled = true; grid.ReadOnly = true; progress.Maximum = todo.Count; progress.Value = 0; UpdateMatchButtons();
            var thread = new Thread(delegate()
            {
                int success = 0, failed = 0, done = 0; string fatal = null;
                try
                {
                    using (var photoshop = new Photoshop())
                    using (var log = new StreamWriter(report, true, new UTF8Encoding(true)))
                    {
                        log.AutoFlush = true;
                        foreach (var j in jobs.Where(j => !j.Selected || !j.Ready)) WriteLog(log, j, "跳过", j.Selected ? j.Status + "：" + j.Detail : "未勾选");
                        foreach (var j in todo)
                        {
                            if (stopping) { j.Status = "未处理"; j.Detail = "用户停止任务"; WriteLog(log, j, j.Status, j.Detail); continue; }
                            Invoke((Action)delegate { j.Status = "处理中"; RefreshRows(); summary.Text = "正在处理 " + (done + 1) + " / " + todo.Count + "：" + Path.GetFileName(j.Target); });
                            try { Processor.Run(j, photoshop); j.Status = "成功"; j.Detail = folderMode ? "已在原位置改名；内部文件保持不变" : "已输出；原素材保留"; success++; }
                            catch (Exception ex) { j.Status = "失败"; j.Detail = ex.Message; failed++; }
                            WriteLog(log, j, j.Status, j.Detail); done++;
                            Invoke((Action)delegate { progress.Value = done; RefreshRows(); });
                        }
                    }
                }
                catch (Exception ex) { fatal = ex.Message; }
                Invoke((Action)delegate
                {
                    busy = false; finished = true; settings.Enabled = true; preview.Enabled = true; cancel.Enabled = false; grid.ReadOnly = false; RefreshRows();
                    summary.Text = "已结束  ·  成功 " + success + " 项  ·  失败 " + failed + " 项  ·  未处理 " + (todo.Count - done) + " 项";
                    string result = summary.Text + "\n\n记录文件：" + report;
                    if (fatal != null) result += "\n任务中断：" + fatal;
                    if (failed > 0) result += "\n可将鼠标停在状态上查看原因，或打开处理记录。";
                    MessageBox.Show(this, result, "处理结果", MessageBoxButtons.OK, failed > 0 || fatal != null ? MessageBoxIcon.Warning : MessageBoxIcon.Information);
                });
            }); thread.IsBackground = true; thread.SetApartmentState(ApartmentState.STA); thread.Start();
        }
        void ExportScript()
        {
            if (FolderMode) return;
            if (busy || finished) { MessageBox.Show(this, "请在处理完成后重新预览，再导出脚本。", "提示"); return; }
            grid.EndEdit(); Planner.Validate(jobs); RefreshRows(); var selected = jobs.Where(j => j.Selected && j.Ready).ToList();
            if (selected.Count == 0) { MessageBox.Show(this, "请先预览，并勾选可处理的素材。", "提示"); return; }
            using (var d = new SaveFileDialog { Filter = "Photoshop 原生脚本|*.jsx", FileName = "卡号素材批处理.jsx", Title = "导出当前预览清单" })
                if (d.ShowDialog(this) == DialogResult.OK) try
                {
                    NativeScript.Export(d.FileName, selected);
                    MessageBox.Show(this, "已导出 " + selected.Count + " 项。\n\n在 Photoshop 中选择：\n文件 → 脚本 → 浏览\n然后选择刚保存的 JSX 文件。\n\n只导出勾选且可处理的项目；原素材保留。", "脚本已导出");
                } catch (Exception ex) { Error(ex); }
        }
        static void WriteLog(StreamWriter log, Job j, string status, string detail) { log.WriteLine(String.Join(",", new[] { j.Card, j.Requested, j.Source, j.Target, status, (j.MatchKind.Length == 0 ? "" : j.MatchKind + "；") + detail }.Select(Tables.Csv))); }
    }
    public static class Program
    {
        [STAThread] public static void Main()
        {
            Application.EnableVisualStyles(); Application.SetCompatibleTextRenderingDefault(false); Application.Run(new MainForm());
        }
    }
}
