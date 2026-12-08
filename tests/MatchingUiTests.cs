using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows.Forms;
using CardAssets;

class MatchingUiTests
{
    static int checks;
    static object Get(object obj, string field) { return obj.GetType().GetField(field, BindingFlags.Instance | BindingFlags.NonPublic).GetValue(obj); }
    static object Call(object obj, string method, params object[] args) { return obj.GetType().GetMethod(method, BindingFlags.Instance | BindingFlags.NonPublic).Invoke(obj, args); }
    static void Check(bool result, string title) { if (!result) throw new Exception("FAIL: " + title); checks++; Console.WriteLine("PASS: " + title); }
    static void HideForm(Form form) { form.StartPosition = FormStartPosition.Manual; form.Location = new Point(-24000, -24000); form.ShowInTaskbar = false; form.Show(); Application.DoEvents(); }
    static void Capture(Form form, string path) { using (var bitmap = new Bitmap(form.Width, form.Height)) { form.DrawToBitmap(bitmap, new Rectangle(0, 0, form.Width, form.Height)); bitmap.Save(path); } }
    [STAThread] static int Main(string[] args)
    {
        Application.EnableVisualStyles(); Application.SetCompatibleTextRenderingDefault(false);
        string root = Path.Combine(args[0], "matching-ui-" + DateTime.Now.ToString("yyyyMMddHHmmss")); Directory.CreateDirectory(root);
        string source = Path.Combine(root, "source"), output = Path.Combine(root, "output"); Directory.CreateDirectory(source);
        string[] names = { "WHY00878精准素材.tif", "WHY00879荷官是上帝（稀有）.tif", "WHY00880星光（稀有）.tif", "WHY00880星光（典藏）.psd", "春日街头的少女.png" };
        foreach (string name in names) File.WriteAllText(Path.Combine(source, name), "fixture");
        try
        {
            using (var form = new MainForm())
            {
                HideForm(form);
                var manual = (Button)Get(form, "manualMatch"); var fuzzy = (Button)Get(form, "fuzzyMatch");
                Check(!manual.Enabled && !fuzzy.Enabled, "Matching actions disabled before preview");
                ((TextBox)Get(form, "source")).Text = source; ((TextBox)Get(form, "output")).Text = output;
                var sheet = new Sheet { Name = "匹配回归", Rows = Tables.Parse("卡号\t素材文件名\nP01\tWHY00878精准素材\nP02\tWHY00879荷官是上帝\nP03\tWHY00880星光\nP04\t春日街角的少女\nP05\t不存在的素材") };
                Call(form, "LoadTables", new List<Sheet> { sheet }, "匹配回归"); Call(form, "Preview");
                var jobs = (List<Job>)Get(form, "jobs"); var files = (List<string>)Get(form, "scannedFiles");
                Check(jobs.Count == 5 && jobs[0].Ready && jobs.Skip(1).All(Planner.CanFuzzyMatch) && manual.Enabled && fuzzy.Enabled, "Exact preview exposes both recovery actions");
                string preciseSource = jobs[0].Source;
                Capture(form, Path.Combine(args[0], "YOUKAI_素材命名_模糊匹配.png"));
                using (var dialog = new FuzzyMatchDialog(jobs, new FuzzyMatcher(files)))
                {
                    HideForm(dialog); var missing = (DataGridView)Get(dialog, "missing"); var candidates = (DataGridView)Get(dialog, "candidates");
                    Check(missing.Rows.Count == 4 && Convert.ToBoolean(missing.Rows[0].Cells[0].Value) && !Convert.ToBoolean(missing.Rows[1].Cells[0].Value) && !Convert.ToBoolean(missing.Rows[2].Cells[0].Value) && !Convert.ToBoolean(missing.Rows[3].Cells[0].Value), "Unique suffix selected; ambiguous, typo and absent files require review");
                    missing.CurrentCell = missing.Rows[1].Cells[2]; Application.DoEvents();
                    Check(candidates.Rows.Count == 2, "Selecting missing row displays every ambiguous candidate");
                    candidates.CurrentCell = candidates.Rows[1].Cells[0]; Call(dialog, "ChooseCandidate");
                    Check(Convert.ToBoolean(missing.Rows[1].Cells[0].Value) && Convert.ToString(missing.Rows[1].Cells[3].Value) == Convert.ToString(candidates.Rows[1].Cells[0].Value), "Choosing alternate candidate updates row and confirmation");
                    Capture(dialog, Path.Combine(args[0], "YOUKAI_模糊匹配候选.png"));
                    dialog.ClientSize = new Size(880, 600); Application.DoEvents(); Capture(dialog, Path.Combine(args[0], "YOUKAI_模糊匹配候选_紧凑.png"));
                    dialog.Close();
                    Check(jobs.Skip(1).All(j => j.Source == ""), "Closing candidate review leaves original preview untouched");
                }
                // Exercise the actual modal entry point and apply the default unique suffix choice.
                using (var timer = new Timer { Interval = 80 })
                {
                    int ticks = 0;
                    timer.Tick += delegate {
                        var dialog = Application.OpenForms.Cast<Form>().OfType<FuzzyMatchDialog>().FirstOrDefault();
                        if (dialog == null) { if (++ticks > 30) throw new Exception("Candidate dialog did not open"); return; }
                        timer.Stop(); ((Button)Get(dialog, "apply")).PerformClick();
                    };
                    timer.Start(); Call(form, "Fuzzy");
                }
                Check(jobs[1].Ready && jobs[1].MatchKind == "模糊匹配（已确认）" && jobs[0].Source == preciseSource && jobs.Skip(2).All(j => j.Source == ""), "Applying fuzzy results fills only confirmed missing row and preserves exact match");
                Check(jobs[1].Target.EndsWith("P02.tif") && fuzzy.Enabled, "Applied choice updates output name while other missing rows remain searchable");
                typeof(MainForm).GetField("busy", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(form, true); Call(form, "UpdateMatchButtons");
                Check(!fuzzy.Enabled && !manual.Enabled, "Matching disabled during output processing");
                typeof(MainForm).GetField("busy", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(form, false);
                ((TextBox)Get(form, "output")).Text = Path.Combine(root, "changed-output");
                Check(jobs.Count == 0 && !fuzzy.Enabled && !manual.Enabled && files.Count == 0, "Changing settings clears preview and stale candidate index");
                form.Close();
            }
            Console.WriteLine("SUCCESS: " + checks + " UI checks."); return 0;
        }
        catch (Exception ex) { Console.WriteLine(ex); return 1; }
    }
}
