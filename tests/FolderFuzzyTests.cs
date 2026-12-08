using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows.Forms;
using CardAssets;

class FolderFuzzyTests
{
    static int checks;
    static object Get(object o, string f) { return o.GetType().GetField(f, BindingFlags.Instance | BindingFlags.NonPublic).GetValue(o); }
    static object Call(object o, string m, params object[] a) { return o.GetType().GetMethod(m, BindingFlags.Instance | BindingFlags.NonPublic).Invoke(o, a); }
    static void Check(bool ok, string name) { if (!ok) throw new Exception("FAIL: " + name); checks++; Console.WriteLine("PASS: " + name); }
    static Sheet Sheet(string text) { return new Sheet { Name = "姓名", Rows = Tables.Parse(text) }; }
    static string Folder(string root, string name) { string p = Path.Combine(root, name); Directory.CreateDirectory(p); return p; }
    static void Show(Form f) { f.StartPosition = FormStartPosition.Manual; f.Location = new Point(-24000, -24000); f.ShowInTaskbar = false; f.Show(); Application.DoEvents(); }
    static void Capture(Form f, string p) { using (var b = new Bitmap(f.Width, f.Height)) { f.DrawToBitmap(b, new Rectangle(0, 0, b.Width, b.Height)); b.Save(p); } }
    [STAThread] static int Main(string[] args)
    {
        Application.EnableVisualStyles(); Application.SetCompatibleTextRenderingDefault(false);
        string artifacts = Path.Combine(args[0], "artifacts"), root = Folder(artifacts, "folder-fuzzy-" + DateTime.Now.ToString("yyyyMMdd-HHmmss"));
        try
        {
            string source = Folder(root, "source");
            string[] names = { "陈艺文", "模特华天比赛服", "099唐钱庭（正装）", "艾力西尔-吾买尔", "王明（正装）", "王明（运动服）", "张.三", "001_黄雨婷-高清", "刘明" };
            foreach (string name in names) File.WriteAllText(Path.Combine(Folder(source, name), "原文件.txt"), "保留内容：" + name);
            File.WriteAllText(Path.Combine(source, "华天.png"), "not a folder"); Folder(Path.Combine(source, "陈艺文"), "华天隐藏子目录");
            var folders = FolderRenamer.Scan(source); var matcher = new FuzzyMatcher(folders, true);
            Check(folders.Count == names.Length && folders.All(p => Path.GetDirectoryName(p) == source), "Only direct folders indexed, no files or descendants");
            Check(matcher.Find("华天").Single().Path.EndsWith("模特华天比赛服"), "Two-character name with folder prefix and suffix");
            var typo = matcher.Find("唐钱婷").Single();
            Check(typo.Path.EndsWith("099唐钱庭（正装）") && !typo.IsNameVariant, "Short-name typo with old number and bracket notes");
            Check(matcher.Find("艾力西尔·吾买尔").First().Path.EndsWith("艾力西尔-吾买尔"), "Ethnic name separator variants");
            Check(matcher.Find("张·三").First().Path.EndsWith("张.三"), "Dot in a folder name is not stripped as an extension");
            Check(matcher.Find("黄雨婷").First().Path.EndsWith("001_黄雨婷-高清"), "Numbered name with unbracketed suffix");
            Check(matcher.Find("王明").Take(2).All(c => c.Score == 98) && matcher.Find("王明").Last().Path.EndsWith("刘明"), "Normalized candidates rank above similar people");
            Check(matcher.Find("王").Count == 0 && matcher.Find("").Count == 0 && matcher.Find("完全不相干的人物").Count == 0, "Empty, one-character and unrelated names rejected");
            var data = Sheet("编号\t姓名\n1\t陈艺文\n2\t华天\n3\t唐钱婷\n4\t艾力西尔·吾买尔\n5\t王明\n6\t张·三\n7\t黄雨婷\n8\t完全不相干的人物");
            var jobs = FolderRenamer.Build(data, 1, 0, 1, source);
            Check(jobs[0].Ready && !FolderRenamer.CanFuzzyMatch(jobs[0]) && jobs.Skip(1).All(FolderRenamer.CanFuzzyMatch), "Only unresolved or ambiguous people enter review");
            Check(!FolderRenamer.CanFuzzyMatch(FolderRenamer.Build(Sheet("1\t../bad"), 0, 0, 1, source)[0]), "Invalid names excluded from fuzzy review");
            var duplicate = FolderRenamer.Build(Sheet("1\t华天\n2\t模特华天"), 0, 0, 1, source);
            foreach (var job in duplicate) FolderRenamer.Bind(job, matcher.Find(job.Requested).First().Path, source, "模糊匹配（已确认）");
            Planner.Validate(duplicate); Check(duplicate.All(j => !j.Ready && j.Status == "重复匹配"), "Duplicate fuzzy folder assignments blocked");
            using (var form = new MainForm())
            {
                Show(form); ((ComboBox)Get(form, "mode")).SelectedIndex = 3; var fuzzy = (Button)Get(form, "fuzzyMatch");
                Check(fuzzy.Visible && !fuzzy.Enabled && fuzzy.Text.Contains("文件夹"), "Folder fuzzy button visible before preview");
                ((TextBox)Get(form, "source")).Text = source; Call(form, "LoadTables", new List<Sheet> { data }, "模糊匹配测试"); Call(form, "Preview");
                jobs = (List<Job>)Get(form, "jobs"); string exact = jobs[0].Source;
                Check(fuzzy.Enabled && jobs.Count == 8, "Preview enables folder fuzzy action"); Capture(form, Path.Combine(artifacts, "YOUKAI_文件夹模糊匹配.png"));
                using (var dialog = new FuzzyMatchDialog(jobs, matcher, true))
                {
                    Show(dialog); var missing = (DataGridView)Get(dialog, "missing"); var candidates = (DataGridView)Get(dialog, "candidates");
                    Check(missing.Rows.Count == 7 && missing.Rows.Cast<DataGridViewRow>().All(r => !Convert.ToBoolean(r.Cells[0].Value)) && !((Button)Get(dialog, "apply")).Enabled, "All folder suggestions require confirmation");
                    Check(missing.Columns[2].HeaderText == "表中姓名" && candidates.Columns[0].HeaderText == "文件夹名", "Folder-specific labels");
                    missing.CurrentCell = missing.Rows[3].Cells[2]; Application.DoEvents(); Check(candidates.Rows.Count == 3, "Ambiguous row includes normalized and typo candidates");
                    candidates.CurrentCell = candidates.Rows.Cast<DataGridViewRow>().Single(r => Convert.ToString(r.Cells[0].Value) == "王明（运动服）").Cells[0]; Call(dialog, "ChooseCandidate");
                    Check(Convert.ToString(missing.Rows[3].Cells[3].Value) == "王明（运动服）" && Convert.ToBoolean(missing.Rows[3].Cells[0].Value), "Alternate candidate selected and confirmed");
                    Capture(dialog, Path.Combine(artifacts, "YOUKAI_文件夹模糊匹配_候选.png")); dialog.Size = dialog.MinimumSize; Application.DoEvents(); Capture(dialog, Path.Combine(artifacts, "YOUKAI_文件夹模糊匹配_候选紧凑.png")); dialog.Close();
                }
                Check(jobs.Skip(1).All(j => j.Source == "") && Directory.Exists(exact), "Cancel leaves preview and disk untouched");
                using (var timer = new Timer { Interval = 80 })
                {
                    int ticks = 0;
                    timer.Tick += delegate {
                        var dialog = Application.OpenForms.Cast<Form>().OfType<FuzzyMatchDialog>().FirstOrDefault();
                        if (dialog == null) { if (++ticks > 30) throw new Exception("Dialog did not open"); return; }
                        timer.Stop(); var missing = (DataGridView)Get(dialog, "missing"); var candidates = (DataGridView)Get(dialog, "candidates");
                        foreach (DataGridViewRow row in missing.Rows) { missing.CurrentCell = row.Cells[2]; Application.DoEvents(); if (candidates.Rows.Count > 0) Call(dialog, "ChooseCandidate"); }
                        ((Button)Get(dialog, "apply")).PerformClick();
                    };
                    timer.Start(); fuzzy.PerformClick();
                }
                Check(jobs.Take(7).All(j => j.Ready) && jobs[7].Status == "未找到", "Actual UI button applies choices, leaving absent people unresolved");
                Check(jobs[0].Source == exact && jobs.Skip(1).Take(6).All(j => j.MatchKind == "模糊匹配（已确认）" && j.Target.EndsWith(j.Card + j.Requested)), "Exact match preserved and table-derived target names retained");
                Check(jobs.Take(7).All(j => Directory.Exists(j.Source) && !Directory.Exists(j.Target)), "Applying candidates updates preview only");
                form.Size = form.MinimumSize; Application.DoEvents(); Capture(form, Path.Combine(artifacts, "YOUKAI_文件夹模糊匹配_紧凑.png"));
                typeof(MainForm).GetField("busy", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(form, true); Call(form, "UpdateMatchButtons"); Check(!fuzzy.Enabled, "Cannot change matching during processing");
                typeof(MainForm).GetField("busy", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(form, false);
                foreach (var job in jobs.Take(7)) { string before = File.ReadAllText(Path.Combine(job.Source, "原文件.txt")); Processor.Run(job, null); Check(File.ReadAllText(Path.Combine(job.Target, "原文件.txt")) == before, "Rename preserves content: " + job.Card); }
                Check(Directory.Exists(Path.Combine(source, "001陈艺文", "华天隐藏子目录")), "Nested folders preserved");
                ((TextBox)Get(form, "source")).Text = root; Check(((List<Job>)Get(form, "jobs")).Count == 0 && !fuzzy.Enabled, "Parent change clears stale matches");
                ((ComboBox)Get(form, "mode")).SelectedIndex = 0; Check(fuzzy.Visible && fuzzy.Text == "模糊匹配缺失项", "File mode restored"); form.Close();
            }
            Console.WriteLine("SUCCESS: " + checks + " folder fuzzy checks. " + root); return 0;
        }
        catch (Exception ex) { Console.WriteLine(ex); return 1; }
    }
}
