using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace CardAssets
{
    public class Sheet
    {
        public string Name;
        public List<List<string>> Rows = new List<List<string>>();
    }

    public static class Tables
    {
        static XDocument Xml(ZipArchiveEntry e)
        {
            if (e == null) throw new IOException("表格缺少必要内容，请重新另存为 .xlsx。");
            if (e.Length > 100 * 1024 * 1024) throw new IOException("表格内容过大，请只保留需要的列后重试。");
            using (var s = e.Open())
            using (var r = XmlReader.Create(s, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = 100 * 1024 * 1024 })) return XDocument.Load(r);
        }
        public static List<Sheet> Read(string path)
        {
            if (Path.GetExtension(path).Equals(".xlsx", StringComparison.OrdinalIgnoreCase)) return Xlsx(path);
            byte[] bytes = File.ReadAllBytes(path);
            string value;
            try { value = new UTF8Encoding(false, true).GetString(bytes); }
            catch (DecoderFallbackException) { value = Encoding.GetEncoding(936).GetString(bytes); }
            value = value.TrimStart('\ufeff');
            return new List<Sheet> { new Sheet { Name = Path.GetFileName(path), Rows = Parse(value) } };
        }
        public static List<List<string>> Parse(string text)
        {
            char delimiter = text.IndexOf('\t') >= 0 ? '\t' : ',';
            var rows = new List<List<string>>(); var row = new List<string>(); var cell = new StringBuilder(); bool quoted = false;
            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                if (c == '"' && (quoted || cell.Length == 0))
                {
                    if (quoted && i + 1 < text.Length && text[i + 1] == '"') { cell.Append('"'); i++; }
                    else quoted = !quoted;
                }
                else if (!quoted && c == delimiter) { row.Add(cell.ToString()); cell.Clear(); }
                else if (!quoted && (c == '\n' || c == '\r'))
                {
                    row.Add(cell.ToString()); cell.Clear(); rows.Add(row); row = new List<string>();
                    if (c == '\r' && i + 1 < text.Length && text[i + 1] == '\n') i++;
                }
                else cell.Append(c);
            }
            if (quoted) throw new IOException("粘贴内容或 CSV 中的引号没有闭合。");
            if (cell.Length > 0 || row.Count > 0) { row.Add(cell.ToString()); rows.Add(row); }
            return rows;
        }
        static List<Sheet> Xlsx(string path)
        {
            using (var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            using (var zip = new ZipArchive(file, ZipArchiveMode.Read))
            {
                XNamespace ns = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
                XNamespace rel = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
                var strings = new List<string>();
                var shared = zip.GetEntry("xl/sharedStrings.xml");
                if (shared != null) strings = Xml(shared).Descendants(ns + "si").Select(e => String.Concat(e.Descendants(ns + "t").Select(t => t.Value))).ToList();
                var relationships = Xml(zip.GetEntry("xl/_rels/workbook.xml.rels")).Root.Elements().ToDictionary(e => (string)e.Attribute("Id"), e => (string)e.Attribute("Target"));
                var result = new List<Sheet>();
                foreach (var sh in Xml(zip.GetEntry("xl/workbook.xml")).Descendants(ns + "sheet"))
                {
                    string target = relationships[(string)sh.Attribute(rel + "id")];
                    var uri = new Uri(new Uri("http://local/xl/workbook.xml"), target);
                    var doc = Xml(zip.GetEntry(Uri.UnescapeDataString(uri.AbsolutePath.TrimStart('/'))));
                    var sheet = new Sheet { Name = (string)sh.Attribute("name") };
                    foreach (var row in doc.Descendants(ns + "sheetData").Elements(ns + "row"))
                    {
                        int rowNumber;
                        if (Int32.TryParse((string)row.Attribute("r"), out rowNumber))
                        {
                            if (rowNumber > 100000) throw new IOException("工作表超过 10 万行，请删除多余空行后重试。");
                            while (sheet.Rows.Count < rowNumber - 1) sheet.Rows.Add(new List<string>());
                        }
                        var cells = new List<string>();
                        foreach (var c in row.Elements(ns + "c"))
                        {
                            int col = 0; string address = (string)c.Attribute("r") ?? "A";
                            foreach (char letter in address.TakeWhile(Char.IsLetter)) col = col * 26 + Char.ToUpperInvariant(letter) - 'A' + 1;
                            if (col < 1 || col > 16384) throw new IOException("Excel 列位置无效。");
                            while (cells.Count < col) cells.Add("");
                            string value = (string)c.Element(ns + "v") ?? ""; string type = (string)c.Attribute("t");
                            if (type == "s") { int idx; value = Int32.TryParse(value, out idx) && idx >= 0 && idx < strings.Count ? strings[idx] : ""; }
                            else if (type == "inlineStr") value = String.Concat(c.Descendants(ns + "t").Select(t => t.Value));
                            cells[col - 1] = value;
                        }
                        sheet.Rows.Add(cells);
                        if (sheet.Rows.Count > 100000) throw new IOException("单个工作表超过 10 万行，请拆分后导入。");
                    }
                    result.Add(sheet);
                }
                if (result.Count == 0) throw new IOException("没有找到工作表。请另存为标准 .xlsx。");
                return result;
            }
        }
        public static string Cell(List<string> row, int column) { return column >= 0 && column < row.Count ? row[column] : ""; }
        public static int[] Detect(Sheet sheet)
        {
            for (int r = 0; r < Math.Min(30, sheet.Rows.Count); r++)
            {
                int card = -1, name = -1;
                for (int c = 0; c < sheet.Rows[r].Count; c++)
                {
                    string v = Regex.Replace(sheet.Rows[r][c], @"\s", "").ToLowerInvariant();
                    if (new[] { "卡号", "卡片编号", "卡牌编号", "card", "cardid", "编号" }.Contains(v)) card = c;
                    if (new[] { "素材文件名", "素材名称", "素材名", "原文件名", "文件名", "filename" }.Contains(v)) name = c;
                }
                if (card >= 0 && name >= 0 && card != name) return new[] { r, card, name };
            }
            return new[] { -1, 0, 1 };
        }
        public static string Csv(string value)
        {
            value = value ?? "";
            // Prevent spreadsheet applications from treating report text as a formula.
            if (value.Length > 0 && "=+-@\t\r".IndexOf(value[0]) >= 0) value = "'" + value;
            return "\"" + value.Replace("\"", "\"\"") + "\"";
        }
    }

    public class Job
    {
        public bool Selected = true;
        public string Card = "", Requested = "", Source = "", Target = "", Status = "", Detail = "", MatchKind = "";
        public bool Ready, Convert, RenameFolder;
        public long Size, Modified;
    }
    public static class Planner
    {
        public static readonly string[] Extensions = { ".tif", ".tiff", ".psd", ".psb", ".png", ".jpg", ".jpeg", ".bmp", ".webp", ".gif", ".heic", ".ai", ".eps", ".pdf" };
        public static string Clean(string value) { return (value ?? "").Replace("\r", "").Replace("\n", "").Trim().Normalize(NormalizationForm.FormC); }
        public static bool IsTiff(string path) { return new[] { ".tif", ".tiff" }.Contains(Path.GetExtension(path).ToLowerInvariant()); }
        public static string ValidCard(string card)
        {
            if (String.IsNullOrWhiteSpace(card)) return "卡号为空";
            if (card.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || card.EndsWith(".") || card.EndsWith(" ") || card == "." || card == "..") return "卡号含有 Windows 文件名不允许的字符";
            if (Regex.IsMatch(card, @"^(CON|PRN|AUX|NUL|COM[1-9]|LPT[1-9])($|\.)", RegexOptions.IgnoreCase)) return "卡号属于 Windows 保留名称";
            if (card.Length > 150) return "卡号过长";
            return null;
        }
        public static List<string> Scan(string root, string output, bool recursive)
        {
            root = Path.GetFullPath(root); output = Path.GetFullPath(output);
            var files = new List<string>(); var folders = new Stack<string>(); folders.Push(root);
            while (folders.Count > 0)
            {
                string dir = folders.Pop();
                foreach (string file in Directory.GetFiles(dir)) if (Extensions.Contains(Path.GetExtension(file).ToLowerInvariant())) files.Add(file);
                if (recursive) foreach (string child in Directory.GetDirectories(dir))
                {
                    if (String.Equals(child, output, StringComparison.OrdinalIgnoreCase)) continue;
                    if ((File.GetAttributes(child) & FileAttributes.ReparsePoint) == 0) folders.Push(child);
                }
            }
            return files.OrderBy(f => f, StringComparer.OrdinalIgnoreCase).ToList();
        }
        public static List<Job> Build(Sheet sheet, int start, int cardCol, int nameCol, List<string> files, string output, int mode)
        {
            var jobs = new List<Job>();
            if (mode == 2)
            {
                foreach (string f in files.Where(IsTiff)) { var j = new Job { Card = Path.GetFileNameWithoutExtension(f), Requested = Path.GetFileName(f) }; Bind(j, f, output, true); jobs.Add(j); }
            }
            else
            {
                var full = files.GroupBy(f => Clean(Path.GetFileName(f)), StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.ToList(), StringComparer.OrdinalIgnoreCase);
                var stems = files.GroupBy(f => Clean(Path.GetFileNameWithoutExtension(f)), StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.ToList(), StringComparer.OrdinalIgnoreCase);
                foreach (var row in sheet.Rows.Skip(start))
                {
                    string card = Clean(Tables.Cell(row, cardCol)), name = Clean(Tables.Cell(row, nameCol));
                    if (card.Length == 0 && name.Length == 0) continue;
                    var j = new Job { Card = card, Requested = name }; jobs.Add(j);
                    string error = ValidCard(card);
                    if (error != null) { j.Status = "卡号无效"; j.Detail = error; continue; }
                    if (name.Length == 0) { j.Status = "缺少素材名"; continue; }
                    List<string> candidates;
                    if (!full.TryGetValue(name, out candidates))
                    {
                        string key = Extensions.Contains(Path.GetExtension(name).ToLowerInvariant()) ? Path.GetFileNameWithoutExtension(name) : name;
                        // A supplied extension must be honored; do not silently pick another format.
                        if (Extensions.Contains(Path.GetExtension(name).ToLowerInvariant())) candidates = null;
                        else stems.TryGetValue(key, out candidates);
                    }
                    if (candidates == null || candidates.Count == 0) { j.Status = "未找到"; j.Detail = "精准匹配未找到，可选中后手动匹配，或点击“模糊匹配缺失项”查找候选。"; }
                    else if (candidates.Count > 1) { j.Status = "多个候选"; j.Detail = String.Join("；", candidates); }
                    else Bind(j, candidates[0], output, mode == 1);
                }
            }
            Validate(jobs); return jobs;
        }
        public static void Bind(Job job, string source, string output, bool convert, string matchKind = "精准匹配")
        {
            string fullSource = Path.GetFullPath(source);
            var info = new FileInfo(fullSource); long size = info.Length, modified = info.LastWriteTimeUtc.Ticks;
            string target = Path.Combine(Path.GetFullPath(output), job.Card + (convert && IsTiff(source) ? ".psd" : Path.GetExtension(source)));
            job.Source = fullSource; job.Convert = convert && IsTiff(source);
            job.MatchKind = matchKind;
            job.Target = target; job.Size = size; job.Modified = modified;
            job.Ready = true; job.Status = "待处理"; job.Detail = MatchDetail(job);
        }
        static string MatchDetail(Job job) { return (job.MatchKind.Length == 0 ? "" : job.MatchKind + "；") + (job.Convert ? "Photoshop 转换，保留原文件" : "复制并命名，保留原文件"); }
        public static bool CanFuzzyMatch(Job job) { return !job.RenameFolder && job.Source.Length == 0 && job.Status == "未找到" && job.Requested.Length > 0 && ValidCard(job.Card) == null; }
        public static void Validate(List<Job> jobs)
        {
            FolderRenamer.Validate(jobs);
            foreach (var j in jobs.Where(j => !j.RenameFolder && j.Source.Length > 0))
            {
                j.Ready = true; j.Status = "待处理"; j.Detail = MatchDetail(j);
                string error = ValidCard(j.Card);
                if (error != null) { j.Ready = false; j.Status = "卡号无效"; j.Detail = error; }
                else if (j.Target.Length >= 248) { j.Ready = false; j.Status = "路径过长"; j.Detail = "请使用更短的输出目录或卡号。"; }
                else if (File.Exists(j.Target) || Directory.Exists(j.Target)) { j.Ready = false; j.Status = "目标已存在"; j.Detail = "不会覆盖，请更换输出目录或处理已有文件。"; }
            }
            foreach (var group in jobs.Where(j => j.Selected && j.Target.Length > 0).GroupBy(j => j.Target, StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1))
                foreach (var j in group) { j.Ready = false; j.Status = "命名冲突"; j.Detail = "多行生成同一文件名，请取消勾选重复行。"; }
        }
    }
}
