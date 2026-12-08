using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using CardAssets;
class Tests
{
    static int checks;
    static string root;
    static void Check(bool condition, string name) { if (!condition) throw new Exception("FAIL: " + name); checks++; Console.WriteLine("PASS: " + name); }
    static void Entry(ZipArchive z, string name, string xml) { using (var w = new StreamWriter(z.CreateEntry(name).Open())) w.Write(xml); }
    [STAThread] static int Main(string[] args)
    {
        root = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "run-" + DateTime.Now.ToString("yyyyMMddHHmmss")); Directory.CreateDirectory(root);
        try
        {
            string src = Path.Combine(root, "source"), dst = Path.Combine(root, "output"); Directory.CreateDirectory(src); Directory.CreateDirectory(dst);
            string a = Path.Combine(src, "20250811-Y0811_074.tif"), b = Path.Combine(src, "赵今麦.tif"); File.WriteAllText(a, "first"); File.WriteAllText(b, "second");
            var table = new Sheet { Rows = Tables.Parse("序号\t卡号\t角色\t素材文件名\n1\t01RR001\t徐迟\t20250811-Y0811_074\n2\t01RR004\t徐迟\t赵今麦") };
            Check(Tables.Detect(table).SequenceEqual(new[] { 0, 1, 3 }), "Chinese header recognition");
            var files = Planner.Scan(src, dst, false); var jobs = Planner.Build(table, 1, 1, 3, files, dst, 0);
            Check(jobs.Count == 2 && jobs.All(j => j.Ready) && Path.GetFileName(jobs[0].Target) == "01RR001.tif", "Chinese and extensionless matching, leading zeros");
            using (var ps = new Photoshop()) Processor.Run(jobs[0], ps);
            Check(File.ReadAllText(a) == "first" && File.ReadAllText(jobs[0].Target) == "first", "Copy preserves source content");
            bool refused = false; try { using (var ps = new Photoshop()) Processor.Run(jobs[0], ps); } catch (IOException) { refused = true; }
            Check(refused, "No overwrite at execution");
            File.AppendAllText(b, "changed"); refused = false; try { using (var ps = new Photoshop()) Processor.Run(jobs[1], ps); } catch (IOException) { refused = true; }
            Check(refused && !File.Exists(jobs[1].Target), "Changed source blocks stale preview");
            var duplicates = new Sheet { Rows = Tables.Parse("01RR010\t赵今麦\n01RR010\t20250811-Y0811_074") };
            jobs = Planner.Build(duplicates, 0, 0, 1, files, dst, 0); Check(jobs.All(j => !j.Ready && j.Status == "命名冲突"), "Duplicate targets blocked");
            jobs[1].Selected = false; Planner.Validate(jobs); Check(jobs[0].Ready, "Unchecking duplicate resolves collision");
            File.WriteAllText(Path.Combine(src, "赵今麦.psd"), "psd"); files = Planner.Scan(src, dst, false);
            jobs = Planner.Build(new Sheet { Rows = Tables.Parse("A\t赵今麦\nB\t赵今麦.tif\nC\t赵今麦.png\nD\t不存在\nCON\t赵今麦.tif\n../bad\t赵今麦.tif") }, 0, 0, 1, files, dst, 1);
            Check(jobs[0].Status == "多个候选" && jobs[1].Ready && jobs[1].Convert && jobs[1].Target.EndsWith("B.psd"), "Ambiguous stems and explicit extensions");
            Check(jobs[2].Status == "未找到" && jobs[3].Status == "未找到", "Initial preview stays exact and honors explicit extensions");
            Check(jobs[4].Status == "卡号无效" && jobs[5].Status == "卡号无效", "Reserved names and traversal rejected");
            var parsed = Tables.Parse("卡号,素材文件名\r\n01RR001,\"hello,\"\"world\"\"\r\nnext\"\r\n");
            Check(parsed[1][1] == "hello,\"world\"\r\nnext", "Quoted CSV commas, escaped quotes and linebreaks");
            Check(Planner.Clean(" 20250811-Y08\r\n11_074 ") == "20250811-Y0811_074", "Wrapped filename normalization");
            Directory.CreateDirectory(Path.Combine(src, "nested")); File.WriteAllText(Path.Combine(src, "nested", "child.tif"), "test");
            string excluded = Path.Combine(src, "results"); Directory.CreateDirectory(excluded); File.WriteAllText(Path.Combine(excluded, "skip.tif"), "test");
            Check(!Planner.Scan(src, excluded, true).Any(f => f.EndsWith("skip.tif")) && Planner.Scan(src, excluded, true).Any(f => f.EndsWith("child.tif")), "Recursive scanning excludes output");
            string xlsx = Path.Combine(root, "test.xlsx");
            using (var z = ZipFile.Open(xlsx, ZipArchiveMode.Create))
            {
                Entry(z, "xl/workbook.xml", "<workbook xmlns='http://schemas.openxmlformats.org/spreadsheetml/2006/main' xmlns:r='http://schemas.openxmlformats.org/officeDocument/2006/relationships'><sheets><sheet name='卡表' sheetId='1' r:id='rId1'/></sheets></workbook>");
                Entry(z, "xl/_rels/workbook.xml.rels", "<Relationships xmlns='http://schemas.openxmlformats.org/package/2006/relationships'><Relationship Id='rId1' Target='worksheets/sheet1.xml'/></Relationships>");
                Entry(z, "xl/sharedStrings.xml", "<sst xmlns='http://schemas.openxmlformats.org/spreadsheetml/2006/main'><si><t>卡号</t></si><si><r><t>素材</t></r><r><t>文件名</t></r></si></sst>");
                Entry(z, "xl/worksheets/sheet1.xml", "<worksheet xmlns='http://schemas.openxmlformats.org/spreadsheetml/2006/main'><sheetData><row r='1'><c r='B1' t='s'><v>0</v></c><c r='F1' t='s'><v>1</v></c></row><row r='2'><c r='B2' t='inlineStr'><is><t>01RR001</t></is></c><c r='F2' t='inlineStr'><is><t>赵今麦</t></is></c></row></sheetData></worksheet>");
            }
            var read = Tables.Read(xlsx); Check(read.Count == 1 && Tables.Detect(read[0]).SequenceEqual(new[] { 0, 1, 5 }) && read[0].Rows[1][1] == "01RR001", "XLSX sparse cells, rich text, shared and inline strings");
            FuzzyTests(src, dst);
            if (args.Contains("--photoshop")) PhotoshopTest(src, dst);
            Console.WriteLine("SUCCESS: " + checks + " checks. Artifacts: " + root); return 0;
        }
        catch (Exception ex) { Console.WriteLine(ex); return 1; }
    }
    static void FuzzyTests(string src, string dst)
    {
        string folder = Path.Combine(src, "fuzzy"); Directory.CreateDirectory(folder);
        string[] names = { "WHY00879荷官是上帝（稀有）.tif", "WHY00878荷官是上帝（稀有）.tif", "WHY008790荷官是上帝.tif", "WHY00880夜色【典藏】.psd", "WHY00881星光(稀有).tif", "WHY00881星光（典藏）.psd", "春日街头的少女.png", "清晨 阳光（稀有）.png" };
        foreach (string name in names) File.WriteAllText(Path.Combine(folder, name), name);
        var files = Planner.Scan(folder, dst, false); var matcher = new FuzzyMatcher(files);
        var table = new Sheet { Rows = Tables.Parse("F01\tWHY00879荷官是上帝\nF02\tWHY00880夜色.psd\nF03\tWHY00881星光\nF04\t根本不存在\nCON\tWHY00879荷官是上帝") };
        var jobs = Planner.Build(table, 0, 0, 1, files, dst, 1);
        Check(jobs.Take(4).All(j => !j.Ready && j.Source == "") && jobs[0].Status == "未找到", "Annotated filenames remain missing after exact preview");
        Check(jobs.Take(4).All(Planner.CanFuzzyMatch) && !Planner.CanFuzzyMatch(jobs[4]), "Only valid missing rows enter fuzzy matching");
        var found = matcher.Find(jobs[0].Requested);
        Check(found.Count == 1 && Path.GetFileName(found[0].Path) == names[0] && found[0].Reason.Contains("括号"), "Chinese rarity suffix found; different asset codes excluded");
        Check(matcher.Find("WHY00879荷官是上帝.png").Count == 0 && matcher.Find("WHY00880夜色.psd").Count == 1, "Fuzzy matching honors explicit extensions");
        Check(matcher.Find("WHY00881星光").Count == 2 && matcher.Find("WHY00881星光.tif").Count == 1, "Multiple suffixes and formats remain separate candidates");
        Check(matcher.Find("春日街角的少女").Count == 1 && matcher.Find("春日街角的少女")[0].Score < 90, "Near spelling offered for review");
        Check(matcher.Find("清晨阳光").Count == 1 && matcher.Find("ＷＨＹ００８７９荷官是上帝").Count == 1, "Whitespace and fullwidth variants supported in fuzzy search");
        Check(matcher.Find("根本不存在").Count == 0 && matcher.Find("").Count == 0 && matcher.Find("少女").Count == 0, "Unrelated, empty and short fragments yield no guesses");
        Planner.Bind(jobs[0], found[0].Path, dst, true, "模糊匹配（已确认）"); Planner.Validate(jobs);
        Check(jobs[0].Ready && jobs[0].Convert && jobs[0].Target.EndsWith("F01.psd") && jobs[0].Detail.Contains("已确认") && !Planner.CanFuzzyMatch(jobs[0]), "Confirmed fuzzy choice uses normal conversion and validation");
        string exact = Path.Combine(folder, "WHY00879荷官是上帝.tif"); File.WriteAllText(exact, "exact"); files.Add(exact);
        var precise = Planner.Build(table, 0, 0, 1, files, dst, 0);
        Check(precise[0].Source == exact && !Planner.CanFuzzyMatch(precise[0]), "Exact file takes priority even when annotated alternatives exist");
        Planner.Bind(precise[3], Path.Combine(folder, names[0]), dst, false, "手动匹配");
        Check(!Planner.CanFuzzyMatch(precise[3]) && precise[3].MatchKind == "手动匹配", "Manually bound rows excluded from fuzzy pass");
        string originalSource = precise[0].Source; bool refused = false;
        try { Planner.Bind(precise[0], Path.Combine(folder, "已删除.tif"), dst, false); } catch (IOException) { refused = true; }
        Check(refused && precise[0].Source == originalSource, "Disappearing candidate does not corrupt the previous match");
        File.WriteAllText(jobs[0].Target, "existing"); Planner.Validate(jobs);
        Check(!jobs[0].Ready && jobs[0].Status == "目标已存在", "Confirmed fuzzy match retains overwrite protection");
        var duplicate = new Job { Card = "F03" }; Planner.Bind(duplicate, Path.Combine(folder, names[0]), dst, false, "模糊匹配（已确认）");
        Planner.Bind(jobs[2], Path.Combine(folder, names[4]), dst, false, "模糊匹配（已确认）"); jobs.Add(duplicate); Planner.Validate(jobs);
        Check(jobs[2].Status == "命名冲突" && duplicate.Status == "命名冲突", "Fuzzy bindings participate in duplicate target validation");
    }
    static void PhotoshopTest(string src, string dst)
    {
        string tif = Path.Combine(src, "原生图层测试.tif");
        dynamic app = System.Runtime.InteropServices.Marshal.GetActiveObject("Photoshop.Application");
        string create = "(function(){ var d=null; var old=app.displayDialogs; try {app.displayDialogs=DialogModes.NO; d=app.documents.add(UnitValue(32,'px'),UnitValue(24,'px'),300,'CardAssetsTest',NewDocumentMode.RGB,DocumentFill.TRANSPARENT); d.artLayers[0].name='透明底层'; var l=d.artLayers.add(); l.name='测试图层'; d.selection.select([[4,4],[16,4],[16,16],[4,16]]); var c=new SolidColor(); c.rgb.red=210;c.rgb.green=80;c.rgb.blue=40; d.selection.fill(c); d.selection.deselect(); var o=new TiffSaveOptions();o.layers=true;o.transparency=true;o.embedColorProfile=true; d.saveAs(new File(" + Photoshop.Js(tif) + "),o,true,Extension.LOWERCASE); return 'OK';} finally {if(d)d.close(SaveOptions.DONOTSAVECHANGES);app.displayDialogs=old;}})()";
        Check((string)app.DoJavaScript(create) == "OK", "Create native layered TIFF fixture");
        var j = new Job { Card = "01RR099" }; Planner.Bind(j, tif, dst, true);
        using (var ps = new Photoshop()) Processor.Run(j, ps);
        Check(File.Exists(tif) && File.Exists(j.Target) && Path.GetFileName(j.Target) == "01RR099.psd", "Native Photoshop conversion preserves source and card filename");
        string inspect = "(function(){var d=null;try{d=app.open(new File(" + Photoshop.Js(j.Target) + "));return [d.layers.length,d.width.as('px'),d.height.as('px'),d.resolution,d.layers[0].name,d.layers[1].name,d.layers[1].isBackgroundLayer].join('|');}finally{if(d)d.close(SaveOptions.DONOTSAVECHANGES);}})()";
        string result = (string)app.DoJavaScript(inspect); Console.WriteLine("PSD inspection: " + result);
        Check(result == "2|32|24|300|测试图层|透明底层|false", "PSD reopens with two named layers, transparency, dimensions and DPI");
        System.Runtime.InteropServices.Marshal.FinalReleaseComObject(app);
    }
}
