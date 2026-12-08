using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Threading;
using System.Windows.Forms;
using PdfImagePpt;

namespace Youkai.AiPdf
{
    internal sealed class Page : UserControl
    {
        sealed class FolderGrid : DataGridView
        {
            public FolderGrid() { DoubleBuffered=true; }
        }

        readonly YoukaiCombo presets = new YoukaiCombo { DropDownStyle = ComboBoxStyle.DropDownList, MaxDropDownItems = 16, AccessibleName = "Adobe PDF 预设" };
        readonly YoukaiButton refresh = Button("读取预设", 104), add = Button("添加来源", 104),
            choose = Button("选择输出", 104), remove = Button("移除", 70), start = Button("开始导出", 124), stop = Button("停止", 74);
        readonly DataGridView folders = new FolderGrid();
        readonly TextBox log = new TextBox { Dock = DockStyle.Fill, Multiline = true, ReadOnly = true, WordWrap = false, ScrollBars = ScrollBars.Both, BorderStyle = BorderStyle.None, AccessibleName = "导出记录" };
        readonly SignalProgress progress = new SignalProgress { Dock = DockStyle.Fill, Margin = new Padding(0, 4, 0, 0), AccessibleName = "导出进度" };
        readonly Label status = new Label { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, AutoEllipsis = true };
        bool exporting;
        volatile bool stopRequested;
        public bool IsBusy { get; private set; }
        public string StatusText { get { return status.Text; } }

        public Page(bool autoRead)
        {
            Dock = DockStyle.Fill;
            BackColor = V.Bg;
            ForeColor = V.Text;
            Font = V.Font(14);

            var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 7, Padding = new Padding(16, 10, 16, 10) };
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 58));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 52));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 64));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 48));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 15));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 32));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 36));
            Controls.Add(layout);

            var settings = new FlowLayoutPanel { Dock = DockStyle.Fill, BackColor = V.Surface, Padding = new Padding(6, 0, 4, 0), WrapContents = false };
            presets.Width = 330;
            presets.Margin = new Padding(8, 10, 6, 0);
            settings.Controls.AddRange(new Control[] { InlineLabel("Adobe PDF 预设"), presets, refresh });
            layout.Controls.Add(RoundedPanel.Around(settings,V.Surface), 0, 0);

            var toolbar = new FlowLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(0, 5, 0, 0), WrapContents = false };
            toolbar.Controls.AddRange(new Control[] { add, choose, remove, InlineLabel("可拖入多个来源文件夹。每个来源单独指定输出文件夹。") });
            layout.Controls.Add(toolbar, 0, 1);

            ConfigureGrid();
            var foldersCard = RoundedPanel.Around(folders,V.Surface);
            layout.Controls.Add(foldersCard, 0, 2);
            foldersCard.AllowDrop = true;
            foldersCard.DragEnter += OnFolderDragEnter;
            foldersCard.DragDrop += OnFolderDragDrop;

            var actions = new FlowLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(0, 4, 0, 0), WrapContents = false };
            start.Primary = true;
            actions.Controls.AddRange(new Control[] { start, stop, InlineLabel("画板可填「全部」或 2、1-3,5。勾选「逐画板」时每个画板生成一份 PDF。") });
            layout.Controls.Add(actions, 0, 3);
            layout.Controls.Add(progress, 0, 4);
            status.ForeColor = V.Muted;
            layout.Controls.Add(status, 0, 5);
            log.BackColor = V.Surface;
            log.ForeColor = V.Text;
            layout.Controls.Add(RoundedPanel.Around(log,V.Surface), 0, 6);

            refresh.Click += delegate { ReadPresets(); };
            presets.SelectedIndexChanged += delegate { UpdateControls(); };
            add.Click += delegate {
                string path = PickFolder("选择包含 AI 文件的文件夹", "", false);
                if (path != null) AddFolders(new[] { path });
            };
            choose.Click += delegate {
                DataGridViewRow row = folders.CurrentRow;
                if (row == null) return;
                folders.EndEdit();
                string path = PickFolder("选择 PDF 输出文件夹", Convert.ToString(row.Cells[1].Value), true);
                if (path != null) row.Cells[1].Value = path;
            };
            remove.Click += delegate {
                if (folders.CurrentRow != null) folders.Rows.Remove(folders.CurrentRow);
                UpdateControls();
            };
            start.Click += delegate { StartBatch(); };
            stop.Click += delegate {
                stopRequested = true;
                status.Text = "将完成当前 Illustrator 操作，然后停止。";
                UpdateControls();
            };
            status.Text = "读取本机 Illustrator 预设，再添加文件夹。";
            UpdateControls();
            if (autoRead) Load += delegate { BeginInvoke((Action)ReadPresets); };
        }

        static YoukaiButton Button(string text, int width)
        {
            return new YoukaiButton { Text = text, Size = new Size(width, 35), Margin = new Padding(0, 3, 8, 0) };
        }

        static Label InlineLabel(string text)
        {
            return new Label { Text = text, AutoSize = true, ForeColor = V.Muted, Margin = new Padding(8, 13, 0, 0) };
        }

        void ConfigureGrid()
        {
            folders.Dock = DockStyle.Fill;
            folders.BackgroundColor = V.Surface;
            folders.GridColor = V.Border;
            folders.BorderStyle = BorderStyle.None;
            folders.EnableHeadersVisualStyles = false;
            folders.ColumnHeadersBorderStyle = DataGridViewHeaderBorderStyle.Single;
            folders.ColumnHeadersDefaultCellStyle.BackColor = V.Bg;
            folders.ColumnHeadersDefaultCellStyle.ForeColor = V.Text;
            folders.ColumnHeadersHeight = 34;
            folders.RowTemplate.Height = 34;
            folders.DefaultCellStyle.BackColor = V.Surface;
            folders.DefaultCellStyle.ForeColor = V.Text;
            folders.DefaultCellStyle.SelectionBackColor = Color.FromArgb(57, 60, 37);
            folders.DefaultCellStyle.SelectionForeColor = V.Text;
            folders.DefaultCellStyle.Padding = new Padding(6, 0, 6, 0);
            folders.RowHeadersVisible = false;
            folders.AllowUserToResizeRows = false;
            folders.AllowUserToAddRows = false;
            folders.AllowUserToDeleteRows = false;
            folders.MultiSelect = false;
            folders.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill;
            folders.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "来源文件夹（直接包含 AI 文件）", SortMode = DataGridViewColumnSortMode.NotSortable });
            folders.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "PDF 输出文件夹", SortMode = DataGridViewColumnSortMode.NotSortable });
            folders.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "画板范围", AutoSizeMode = DataGridViewAutoSizeColumnMode.None, Width = 110, SortMode = DataGridViewColumnSortMode.NotSortable });
            folders.Columns.Add(new DataGridViewCheckBoxColumn { HeaderText = "逐画板", AutoSizeMode = DataGridViewAutoSizeColumnMode.None, Width = 85, SortMode = DataGridViewColumnSortMode.NotSortable });
            folders.AllowDrop = true;
            folders.DragEnter += OnFolderDragEnter;
            folders.DragDrop += OnFolderDragDrop;
            folders.SelectionChanged += delegate { UpdateControls(); };
        }

        void OnFolderDragEnter(object sender, DragEventArgs args)
        {
            if (!IsBusy && args.Data.GetDataPresent(DataFormats.FileDrop)) args.Effect = DragDropEffects.Copy;
        }

        void OnFolderDragDrop(object sender, DragEventArgs args)
        {
            if (!IsBusy && args.Data.GetDataPresent(DataFormats.FileDrop)) AddFolders((string[])args.Data.GetData(DataFormats.FileDrop));
        }

        string PickFolder(string title, string path, bool canCreate)
        {
            using (var dialog = new FolderBrowserDialog { Description = title, ShowNewFolderButton = canCreate })
            {
                if (Directory.Exists(path)) dialog.SelectedPath = path;
                return dialog.ShowDialog(this) == DialogResult.OK ? dialog.SelectedPath : null;
            }
        }

        void AddFolders(IEnumerable<string> paths)
        {
            foreach (string path in paths)
            {
                if (!Directory.Exists(path)) continue;
                int newRow = folders.Rows.Add(path, "", "全部", false);
                folders.CurrentCell = folders.Rows[newRow].Cells[1];
            }
            UpdateControls();
        }

        void ReadPresets()
        {
            if (IsBusy || IsDisposed) return;
            string selected = presets.SelectedItem as string;
            status.Text = "正在连接 Illustrator 读取预设，首次连接可能需要启动 Illustrator。";
            Work(false, delegate {
                string[] names;
                using (var app = new Illustrator()) names = app.ReadPresets();
                BeginInvoke((Action)delegate {
                    presets.Items.Clear();
                    presets.Items.AddRange(names);
                    presets.SelectedIndex = selected == null ? -1 : presets.Items.IndexOf(selected);
                    status.Text = names.Length == 0 ? "Illustrator 未返回 PDF 预设。" : "已读取 " + names.Length + " 个预设，请选择用于本批次的预设。";
                });
            });
        }

        void StartBatch()
        {
            folders.EndEdit();
            var pairs = new List<FolderPair>();
            foreach (DataGridViewRow row in folders.Rows)
            {
                ArtboardRange range;
                try { range = new ArtboardRange(Convert.ToString(row.Cells[2].Value)); }
                catch (ArgumentException ex) { ShowInputError(row.Cells[2], ex.Message); return; }
                try { pairs.Add(new FolderPair(Convert.ToString(row.Cells[0].Value), Convert.ToString(row.Cells[1].Value), range, Convert.ToBoolean(row.Cells[3].Value))); }
                catch (ArgumentException ex) { ShowInputError(row.Cells[1], ex.Message); return; }
                catch (NotSupportedException ex) { ShowInputError(row.Cells[1], ex.Message); return; }
                catch (PathTooLongException ex) { ShowInputError(row.Cells[1], ex.Message); return; }
            }
            string preset = (string)presets.SelectedItem;
            log.Clear();
            Append("Adobe PDF 预设｜" + preset);
            progress.Value = 0;
            stopRequested = false;
            status.Text = "正在检查来源文件夹…";
            Work(true, delegate {
                string summary = Batch.Run(pairs, preset, () => stopRequested,
                    message => BeginInvoke((Action)(() => Append(message))),
                    (done, total) => BeginInvoke((Action)delegate {
                        progress.Maximum = total;
                        progress.Value = done;
                        if (!stopRequested) status.Text = "已处理 " + done + " / " + total + " 份 AI。如 Illustrator 弹出提示，请切到 Illustrator 处理。";
                    }));
                BeginInvoke((Action)delegate { status.Text = summary; Append(summary); });
            });
        }

        void ShowInputError(DataGridViewCell cell, string message)
        {
            folders.CurrentCell = cell;
            status.Text = "第 " + (cell.RowIndex + 1) + " 行。" + message;
        }

        void Append(string message) { log.AppendText(message + Environment.NewLine); }

        void Work(bool batch, Action action)
        {
            IsBusy = true;
            exporting = batch;
            UpdateControls();
            var worker = new Thread(delegate() {
                try { action(); }
                catch (Exception ex) {
                    BeginInvoke((Action)delegate {
                        if (!batch) presets.Items.Clear();
                        status.Text = batch ? "批次中断，详情见导出记录。" : "读取预设失败。请打开 Illustrator 后点「读取预设」重试。";
                        Append((batch ? "批次中断｜" : "读取预设失败｜") + ex.Message);
                    });
                }
                finally {
                    BeginInvoke((Action)delegate { IsBusy = exporting = false; UpdateControls(); });
                }
            });
            worker.IsBackground = true;
            worker.SetApartmentState(ApartmentState.STA);
            worker.Start();
        }

        void UpdateControls()
        {
            bool canEdit = !IsBusy;
            presets.Enabled = refresh.Enabled = add.Enabled = canEdit;
            folders.ReadOnly = !canEdit;
            choose.Enabled = remove.Enabled = canEdit && folders.CurrentRow != null;
            start.Enabled = canEdit && folders.Rows.Count != 0 && presets.SelectedIndex >= 0;
            stop.Enabled = exporting && !stopRequested;
        }
    }
}
