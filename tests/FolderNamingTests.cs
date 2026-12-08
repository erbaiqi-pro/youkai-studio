using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using CardAssets;

class FolderNamingTests
{
    static int checks;
    static object Get(object obj, string field) { return obj.GetType().GetField(field, BindingFlags.Instance | BindingFlags.NonPublic).GetValue(obj); }
    static object Call(object obj, string method, params object[] args) { return obj.GetType().GetMethod(method, BindingFlags.Instance | BindingFlags.NonPublic).Invoke(obj, args); }
    static void Check(bool condition, string label) { if (!condition) throw new Exception("FAIL: " + label); checks++; Console.WriteLine("PASS: " + label); }
    static Sheet Sheet(string text) { return new Sheet { Name = "名单", Rows = Tables.Parse(text) }; }
    static string Folder(string root, string name) { string path = Path.Combine(root, name); Directory.CreateDirectory(path); return path; }
    static void Refused(Action action, string label) { bool refused = false; try { action(); } catch (IOException) { refused = true; } Check(refused, label); }
    static void Capture(Form form, string path) { Application.DoEvents(); using (var bitmap = new Bitmap(form.Width, form.Height)) { form.DrawToBitmap(bitmap, new Rectangle(0, 0, form.Width, form.Height)); bitmap.Save(path); } }
    static void RaiseDrop(Control control, string method, DragEventArgs args) { typeof(Control).GetMethod(method, BindingFlags.Instance | BindingFlags.NonPublic).Invoke(control, new object[] { args }); }
    delegate bool WindowCallback(IntPtr window, IntPtr param);
    [DllImport("user32.dll")] static extern bool EnumWindows(WindowCallback callback, IntPtr param);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr window, out uint process);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr window, System.Text.StringBuilder text, int size);
    [DllImport("user32.dll")] static extern bool PostMessage(IntPtr window, uint message, IntPtr wparam, IntPtr lparam);
    [DllImport("user32.dll")] static extern IntPtr GetDlgItem(IntPtr window, int id);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowText(IntPtr window, System.Text.StringBuilder text, int size);
    static void AcceptTestDialogs()
    {
        EnumWindows(delegate(IntPtr window, IntPtr unused) {
            uint process; GetWindowThreadProcessId(window, out process);
            if (process != (uint)System.Diagnostics.Process.GetCurrentProcess().Id) return true;
            var name = new System.Text.StringBuilder(128); GetClassName(window, name, name.Capacity);
            if (name.ToString() == "#32770")
            {
                var title = new System.Text.StringBuilder(256); GetWindowText(window, title, title.Capacity);
                if (title.ToString() == "确认处理清单") PostMessage(GetDlgItem(window, 1), 0xF5, IntPtr.Zero, IntPtr.Zero);
                else if (title.ToString() == "处理结果") PostMessage(window, 0x10, IntPtr.Zero, IntPtr.Zero);
            }
            return true;
        }, IntPtr.Zero);
    }
    [STAThread] static int Main(string[] args)
    {
        Application.EnableVisualStyles(); Application.SetCompatibleTextRenderingDefault(false);
        string project = args[0], root = Folder(Path.Combine(project, "artifacts"), "folder-tests-" + DateTime.Now.ToString("yyyyMMdd-HHmmss"));
        try
        {
            CoreTests(root, project); UiTests(root, project);
            Console.WriteLine("SUCCESS: " + checks + " folder / drag-and-drop checks. " + root); return 0;
        }
        catch (Exception ex) { Console.WriteLine(ex); return 1; }
    }
    static void CoreTests(string root, string project)
    {
        string sample = Folder(root, "sample");
        string[] names = { "唐钱婷", "华天（比赛服）", "陈艺文", "黄雨婷" };
        foreach (string name in names) File.WriteAllText(Path.Combine(Folder(Folder(sample, name), "内部子目录"), "原文件名.txt"), "内容保持不变：" + name);
        var sheet = Tables.Read(Path.Combine(project, "测试", "测试表.xlsx"))[0];
        var jobs = FolderRenamer.Build(sheet, 0, 0, 1, sample);
        Check(jobs.Select(j => Path.GetFileName(j.Target)).SequenceEqual(new[] { "001唐钱婷", "002华天", "003陈艺文", "004黄雨婷" }) && jobs.All(j => j.Ready), "Actual XLSX maps all four names, including trailing notes, in sheet order");
        Check(jobs[1].Source.EndsWith("华天（比赛服）"), "Bracket annotation matches the correct person");
        Check(jobs.All(j => !Planner.CanFuzzyMatch(j)), "Folder plans never enter the file fuzzy matcher");
        foreach (var job in jobs) Processor.Run(job, null);
        Check(jobs.Select((j, i) => !Directory.Exists(j.Source) && File.ReadAllText(Path.Combine(j.Target, "内部子目录", "原文件名.txt")) == "内容保持不变：" + names[i]).All(ok => ok), "Rename preserves nested paths, file names and contents");
        var aligned = FolderRenamer.Build(sheet, 0, 0, 1, sample);
        Check(aligned.All(j => !j.Ready && j.Status == "已对齐"), "Repeated preview recognizes already aligned folders");
        Refused(() => Processor.Run(jobs[0], null), "Stale executed plan cannot run again");

        string edge = Folder(root, "edge");
        Folder(edge, "王明（正装）"); Folder(edge, "王明（运动服）"); Folder(edge, "李华");
        var multi = FolderRenamer.Build(Sheet("1\t王明\n2\t李华\n3\t不存在"), 0, 0, 1, edge);
        Check(multi[0].Status == "多个候选" && !multi[0].Ready && multi[1].Ready && multi[2].Status == "未找到", "Ambiguous and missing people are blocked individually");
        FolderRenamer.Bind(multi[0], Path.Combine(edge, "王明（运动服）"), edge); Planner.Validate(multi);
        Check(multi[0].Ready && multi[0].Target.EndsWith("001王明"), "Manual folder choice resolves ambiguity and pads numeric IDs");
        Refused(() => FolderRenamer.Bind(multi[0], sample, edge), "Manual binding refuses folders outside the selected parent");
        Folder(edge, "王明");
        Check(FolderRenamer.Build(Sheet("1\t王明"), 0, 0, 1, edge)[0].Source.EndsWith("\\王明"), "Exact folder name takes precedence over annotated variants");

        var duplicate = FolderRenamer.Build(Sheet("1\t李华\n2\t李华"), 0, 0, 1, edge);
        Check(duplicate.All(j => !j.Ready && j.Status == "重复匹配"), "One source folder cannot be renamed by multiple selected rows");
        duplicate[1].Selected = false; Planner.Validate(duplicate);
        Check(duplicate[0].Ready, "Unchecking duplicate source restores the remaining row");
        var sameTarget = FolderRenamer.Build(Sheet("1\t李华\n1\t李华"), 0, 0, 1, edge);
        Check(sameTarget.All(j => !j.Ready && j.Status == "命名冲突"), "Duplicate folder targets are blocked");
        File.WriteAllText(duplicate[0].Target, "do not overwrite");
        Planner.Validate(duplicate); Check(!duplicate[0].Ready && duplicate[0].Status == "目标已存在", "Existing file at folder target blocks preview");
        Refused(() => Processor.Run(duplicate[0], null), "Existing target is rechecked at execution");
        Check(File.ReadAllText(duplicate[0].Target) == "do not overwrite" && Directory.Exists(duplicate[0].Source), "Collision preserves both source and existing target");

        var changed = FolderRenamer.Build(Sheet("007\t王明"), 0, 0, 1, edge)[0];
        Directory.SetLastWriteTimeUtc(changed.Source, new DateTime(changed.Modified, DateTimeKind.Utc).AddMinutes(1));
        Refused(() => Processor.Run(changed, null), "Changed source directory invalidates the preview");
        Check(!Directory.Exists(changed.Target), "Stale preview creates no output");
        var invalid = FolderRenamer.Build(Sheet("1\t../bad\nCON\t李华\n\t李华\n3\t"), 0, 0, 1, edge);
        Check(invalid.All(j => !j.Ready && j.Status == "名称无效"), "Invalid paths, reserved IDs and missing cells are rejected");
        var auto = FolderRenamer.Build(Sheet("姓名\n李华\n\n王明\n不存在"), 1, -1, 0, edge);
        Check(auto.Select(j => j.Card).SequenceEqual(new[] { "001", "002", "003" }), "Automatic numbering follows nonblank table rows, including unmatched people");
        Check(FolderRenamer.Detect(Sheet("姓名\n李华")).SequenceEqual(new[] { 0, -1, 0 }) && FolderRenamer.Detect(Sheet("序号\t姓名\n1\t李华")).SequenceEqual(new[] { 0, 0, 1 }), "Header detection supports one-column and numbered name tables");
        Folder(Folder(edge, "不在表中的父目录"), "只有孙明");
        Check(FolderRenamer.Build(Sheet("1\t只有孙明"), 0, 0, 1, edge)[0].Status == "未找到", "Only direct child folders are renamed");
        string reordered = Folder(root, "reordered"); Folder(reordered, "099李华");
        Check(FolderRenamer.Build(Sheet("2\t李华"), 0, 0, 1, reordered)[0].Ready, "Previously numbered names can be aligned to a changed table");
    }
    static void UiTests(string root, string project)
    {
        string source = Folder(root, "ui"), alternative = Folder(root, "alternative"), output = Folder(root, "chosen-output");
        foreach (string name in new[] { "唐钱婷", "华天（比赛服）", "陈艺文", "黄雨婷" }) File.WriteAllText(Path.Combine(Folder(source, name), "素材.txt"), name);
        using (var form = new MainForm())
        {
            form.StartPosition = FormStartPosition.Manual; form.Location = new Point(-24000, -24000); form.ShowInTaskbar = false; form.Show(); Application.DoEvents();
            var input = (TextBox)Get(form, "source"); var target = (TextBox)Get(form, "output"); var mode = (ComboBox)Get(form, "mode");
            var data = new DataObject(DataFormats.FileDrop, new[] { source });
            var drag = new DragEventArgs(data, 0, 0, 0, DragDropEffects.Copy | DragDropEffects.Move, DragDropEffects.None);
            RaiseDrop(input, "OnDragEnter", drag); Check(drag.Effect == DragDropEffects.Copy, "Folder drag is accepted by the path field");
            RaiseDrop(input, "OnDragDrop", drag);
            Check(input.Text == source && target.Text == Path.Combine(source, "卡号命名结果"), "Dropping a source folder fills the path and default output");
            var outputDrop = new DragEventArgs(new DataObject(DataFormats.FileDrop, new[] { output }), 0, 0, 0, DragDropEffects.Copy, DragDropEffects.None);
            RaiseDrop(target, "OnDragDrop", outputDrop);
            RaiseDrop((Control)Get(form, "settings"), "OnDragDrop", new DragEventArgs(new DataObject(DataFormats.FileDrop, new[] { alternative }), 0, 0, 0, DragDropEffects.Copy, DragDropEffects.None));
            Check(input.Text == alternative && target.Text == output, "Settings area accepts folders while preserving a user-selected output");
            Check(MainForm.DroppedFolder(new DataObject(DataFormats.FileDrop, new[] { source, alternative })) == null && MainForm.DroppedFolder(new DataObject(DataFormats.FileDrop, new[] { Path.Combine(project, "测试", "测试表.xlsx") })) == null, "Multiple folders and regular files are not accepted as one directory");
            typeof(MainForm).GetField("busy", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(form, true);
            RaiseDrop(input, "OnDragEnter", drag); RaiseDrop(input, "OnDragDrop", drag);
            Check(drag.Effect == DragDropEffects.None && input.Text == alternative, "Drag-and-drop cannot change a running job");
            typeof(MainForm).GetField("busy", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(form, false);
            input.Text = source; mode.SelectedIndex = 3;
            Check(!target.Visible && !((Button)Get(form, "exportScript")).Enabled && !((CheckBox)Get(form, "recursive")).Enabled, "Folder mode exposes in-place rename settings");
            Call(form, "LoadTables", Tables.Read(Path.Combine(project, "测试", "测试表.xlsx")), "测试表.xlsx"); Call(form, "Preview");
            var jobs = (List<Job>)Get(form, "jobs");
            Check(jobs.Count == 4 && jobs.All(j => j.Ready) && ((Button)Get(form, "run")).Enabled, "Actual spreadsheet reaches a runnable four-folder UI preview");
            Capture(form, Path.Combine(project, "artifacts", "YOUKAI_文件夹批量改名.png"));
            form.Size = form.MinimumSize; Capture(form, Path.Combine(project, "artifacts", "YOUKAI_文件夹批量改名_紧凑.png"));
            using (var timer = new System.Threading.Timer(delegate { AcceptTestDialogs(); }, null, 50, 50))
            {
                Call(form, "Run");
                DateTime deadline = DateTime.UtcNow.AddSeconds(20);
                while (!(bool)Get(form, "finished") && DateTime.UtcNow < deadline) { Application.DoEvents(); System.Threading.Thread.Sleep(10); }
                Application.DoEvents();
            }
            Check((bool)Get(form, "finished") && jobs.All(j => j.Status == "成功") && jobs.All(j => File.Exists(Path.Combine(j.Target, "素材.txt"))), "Full UI workflow confirms and executes all four folder renames");
            var reports = Directory.GetFiles(source, "文件夹改名记录_*.csv");
            Check(reports.Length == 1 && File.ReadAllLines(reports[0]).Length == 5 && File.ReadAllText(reports[0]).Contains("华天（比赛服）"), "Rename report records original and new paths");
            Call(form, "Preview"); Check(((List<Job>)Get(form, "jobs")).All(j => j.Status == "已对齐") && !((Button)Get(form, "run")).Enabled, "Re-preview after completion shows aligned rows and prevents repeated execution");
            Call(form, "LoadTables", new List<Sheet> { Sheet("姓名\n唐钱婷\n华天") }, "单列姓名"); Call(form, "Preview");
            Check(((List<Job>)Get(form, "jobs")).Select(j => j.Card).SequenceEqual(new[] { "001", "002" }), "One-column name table automatically selects table-order numbering in UI");
            mode.SelectedIndex = 0;
            Check(target.Visible && target.Text == output && ((Button)Get(form, "exportScript")).Enabled && ((List<Job>)Get(form, "jobs")).Count == 0, "Switching back restores file mode and clears stale folder jobs");
            form.Close();
        }
    }
}
