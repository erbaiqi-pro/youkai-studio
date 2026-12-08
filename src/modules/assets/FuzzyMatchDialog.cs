using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace CardAssets
{
    public sealed class FuzzyMatchDialog : Form
    {
        sealed class Review
        {
            public Job Job;
            public List<MatchCandidate> Candidates;
            public MatchCandidate Choice;
            public bool Use;
        }
        readonly List<Review> reviews;
        readonly DataGridView missing = MakeGrid(), candidates = MakeGrid();
        readonly Label candidateTitle = new Label(), count = new Label();
        readonly TextBox fullPath = new TextBox();
        readonly TechButton apply = new TechButton(), choose = new TechButton();
        bool updating;
        readonly bool folders;
        public Dictionary<Job, MatchCandidate> Choices { get; private set; }

        public FuzzyMatchDialog(List<Job> jobs, FuzzyMatcher matcher, bool folders = false)
        {
            this.folders = folders;
            reviews = jobs.Where(job => folders ? FolderRenamer.CanFuzzyMatch(job) : Planner.CanFuzzyMatch(job)).Select(job => {
                var found = matcher.Find(job.Requested);
                return new Review { Job = job, Candidates = found, Choice = found.FirstOrDefault(), Use = !folders && found.Count == 1 && found[0].IsNameVariant };
            }).ToList();
            Text = folders ? "模糊匹配文件夹 · 核对姓名候选" : "模糊匹配缺失项 · 核对候选文件"; Size = new Size(1080, 740); MinimumSize = new Size(880, 620);
            StartPosition = FormStartPosition.CenterParent; Font = new Font("Microsoft YaHei UI", 9F);
            BackColor = YoukaiTheme.Background; ForeColor = YoukaiTheme.Text; Icon = YoukaiTheme.LoadIcon();
            ShowInTaskbar = false; MinimizeBox = false; AutoScaleMode = AutoScaleMode.Dpi;
            var layout = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(16), ColumnCount = 1, RowCount = 7 };
            foreach (var style in new[] { new RowStyle(SizeType.Absolute, 62), new RowStyle(SizeType.Percent, 50), new RowStyle(SizeType.Absolute, 38), new RowStyle(SizeType.Percent, 50), new RowStyle(SizeType.Absolute, 36), new RowStyle(SizeType.Absolute, 28), new RowStyle(SizeType.Absolute, 44) }) layout.RowStyles.Add(style);
            Controls.Add(layout);
            layout.Controls.Add(new Label { Text = folders ? "只搜索父目录的直接子文件夹，列出未找到或有多个候选的姓名。\n按匹配程度排列候选；核对后勾选采用，再点击“应用勾选的匹配”。不会自动改名。" : "仅搜索精准匹配未找到的素材。核对后点击“应用勾选的匹配”返回预览。\n单一且仅有备注等差异的候选已勾选；多个候选或近似拼写需手动勾选。", Dock = DockStyle.Fill, AutoSize = false }, 0, 0);
            missing.Columns.Add(new DataGridViewCheckBoxColumn { Name = "use", HeaderText = "采用", Width = 58, AutoSizeMode = DataGridViewAutoSizeColumnMode.None });
            Column(missing, "card", folders ? "编号" : "卡号", 90); Column(missing, "requested", folders ? "表中姓名" : "表中素材名", 180); Column(missing, "choice", folders ? "候选文件夹" : "候选文件", 210); Column(missing, "reason", "匹配依据 / 提示", 240);
            layout.Controls.Add(missing, 0, 1);
            var candidateBar = new Panel { Dock = DockStyle.Fill };
            candidateTitle.Dock = DockStyle.Fill; candidateTitle.TextAlign = ContentAlignment.MiddleLeft; candidateBar.Controls.Add(candidateTitle);
            choose.Text = "采用选中候选"; choose.Dock = DockStyle.Right; choose.Width = 154; candidateBar.Controls.Add(choose); layout.Controls.Add(candidateBar, 0, 2);
            Column(candidates, "file", folders ? "文件夹名" : "文件名", 240); Column(candidates, "reason", "匹配依据", 160); Column(candidates, "path", "完整路径", 420);
            candidates.ReadOnly = true; layout.Controls.Add(candidates, 0, 3);
            fullPath.ReadOnly = true; fullPath.Dock = DockStyle.Fill; layout.Controls.Add(fullPath, 0, 4);
            count.Dock = DockStyle.Fill; layout.Controls.Add(count, 0, 5);
            var buttons = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.RightToLeft };
            var close = new TechButton { Text = "取消", DialogResult = DialogResult.Cancel, Size = new Size(100, 36) };
            apply.Text = "应用勾选的匹配"; apply.Primary = true; apply.Size = new Size(180, 36); buttons.Controls.Add(close); buttons.Controls.Add(apply); layout.Controls.Add(buttons, 0, 6); CancelButton = close;
            YoukaiTheme.Apply(layout);
            missing.CurrentCellChanged += delegate { ShowCandidates(); };
            candidates.CurrentCellChanged += delegate { ShowPath(); };
            candidates.CellDoubleClick += delegate(object sender, DataGridViewCellEventArgs e) { if (e.RowIndex >= 0) ChooseCandidate(); };
            choose.Click += delegate { ChooseCandidate(); };
            missing.CurrentCellDirtyStateChanged += delegate { if (missing.IsCurrentCellDirty) missing.CommitEdit(DataGridViewDataErrorContexts.Commit); };
            missing.CellValueChanged += delegate(object sender, DataGridViewCellEventArgs e) {
                if (updating || e.RowIndex < 0 || e.ColumnIndex != 0) return;
                var review = reviews[e.RowIndex]; review.Use = review.Choice != null && Convert.ToBoolean(missing.Rows[e.RowIndex].Cells[0].Value);
                updating = true; missing.Rows[e.RowIndex].Cells[0].Value = review.Use; updating = false; UpdateCount();
            };
            apply.Click += delegate {
                missing.EndEdit(); Choices = reviews.Where(r => r.Use && r.Choice != null).ToDictionary(r => r.Job, r => r.Choice);
                if (Choices.Count > 0) { DialogResult = DialogResult.OK; Close(); }
            };
            updating = true;
            foreach (var review in reviews)
            {
                string reason = review.Choice == null ? "没有近似候选，可返回手动匹配" : review.Candidates.Count > 1 ? review.Candidates.Count + " 个候选，请在下方选择后采用" : review.Choice.Reason;
                int row = missing.Rows.Add(review.Use, review.Job.Card, review.Job.Requested, review.Choice == null ? "" : Path.GetFileName(review.Choice.Path), reason);
                missing.Rows[row].Cells[2].ToolTipText = review.Job.Requested;
                missing.Rows[row].Cells[3].ToolTipText = review.Choice == null ? "" : review.Choice.Path;
            }
            updating = false; UpdateCount(); ShowCandidates();
            Shown += delegate { YoukaiTheme.DarkTitle(Handle); ShowCandidates(); };
        }
        static DataGridView MakeGrid()
        {
            var grid = new DataGridView { Dock = DockStyle.Fill, BackgroundColor = YoukaiTheme.Surface, BorderStyle = BorderStyle.None, AllowUserToAddRows = false, AllowUserToDeleteRows = false, RowHeadersVisible = false, MultiSelect = false, SelectionMode = DataGridViewSelectionMode.FullRowSelect, AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill, EnableHeadersVisualStyles = false, ColumnHeadersHeight = 34, GridColor = YoukaiTheme.Border };
            grid.RowTemplate.Height = 34; grid.DefaultCellStyle.BackColor = YoukaiTheme.Surface; grid.DefaultCellStyle.ForeColor = YoukaiTheme.Text;
            grid.DefaultCellStyle.SelectionBackColor = Color.FromArgb(47, 49, 29); grid.DefaultCellStyle.SelectionForeColor = YoukaiTheme.Text;
            grid.ColumnHeadersDefaultCellStyle.BackColor = YoukaiTheme.Raised; grid.ColumnHeadersDefaultCellStyle.ForeColor = YoukaiTheme.Muted;
            return grid;
        }
        static void Column(DataGridView grid, string name, string title, int weight) { grid.Columns.Add(new DataGridViewTextBoxColumn { Name = name, HeaderText = title, FillWeight = weight, ReadOnly = true, SortMode = DataGridViewColumnSortMode.NotSortable }); }
        Review Current { get { return missing.CurrentCell == null ? null : reviews[missing.CurrentCell.RowIndex]; } }
        void ShowCandidates()
        {
            if (updating) return;
            var review = Current; candidates.Rows.Clear();
            candidateTitle.Text = review == null ? "请选择上方的待匹配项" : (folders ? "候选文件夹：" : "候选文件：") + review.Candidates.Count + " 个（最多显示前 50 个，双击采用）";
            if (review != null) foreach (var candidate in review.Candidates.Take(50))
            {
                int row = candidates.Rows.Add(Path.GetFileName(candidate.Path), candidate.Reason, candidate.Path); candidates.Rows[row].Tag = candidate;
                foreach (DataGridViewCell cell in candidates.Rows[row].Cells) cell.ToolTipText = candidate.Path;
            }
            choose.Enabled = candidates.Rows.Count > 0; ShowPath();
        }
        void ShowPath() { fullPath.Text = candidates.CurrentRow == null ? "" : ((MatchCandidate)candidates.CurrentRow.Tag == null ? "" : ((MatchCandidate)candidates.CurrentRow.Tag).Path); }
        void ChooseCandidate()
        {
            var review = Current; if (review == null || candidates.CurrentRow == null) return;
            review.Choice = (MatchCandidate)candidates.CurrentRow.Tag; if (review.Choice == null) return;
            review.Use = true; updating = true; var row = missing.CurrentRow;
            row.Cells[0].Value = true; row.Cells[3].Value = Path.GetFileName(review.Choice.Path); row.Cells[3].ToolTipText = review.Choice.Path; row.Cells[4].Value = review.Choice.Reason;
            updating = false; UpdateCount();
        }
        void UpdateCount() { int selected = reviews.Count(r => r.Use); count.Text = (folders ? "待匹配 " : "缺失 ") + reviews.Count + " 项 · 已勾选 " + selected + " 项；应用后仍需在主页面点击“开始处理”。"; apply.Enabled = selected > 0; }
    }
}
