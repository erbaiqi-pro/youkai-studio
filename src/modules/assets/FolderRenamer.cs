using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace CardAssets
{
    public static class FolderRenamer
    {
        static string Normalize(string value)
        {
            return Regex.Replace(Planner.Clean(value).Normalize(NormalizationForm.FormKC), @"\s+", "").ToLowerInvariant();
        }
        static string Person(string value)
        {
            return Regex.Replace(Normalize(value), @"(?:\([^()]*\)|\[[^\[\]]*\]|【[^【】]*】)+$", "");
        }
        static bool Matches(string folder, string name)
        {
            string person = Person(folder), requested = Person(name);
            return requested.Length > 0 && (person == requested || Regex.Replace(person, @"^\d+[\s._-]*", "") == requested);
        }
        public static int[] Detect(Sheet sheet)
        {
            for (int r = 0; r < Math.Min(30, sheet.Rows.Count); r++)
            {
                int number = -1, name = -1;
                for (int c = 0; c < sheet.Rows[r].Count; c++)
                {
                    string value = Normalize(sheet.Rows[r][c]);
                    if (new[] { "编号", "序号", "顺序", "卡号", "card", "cardid", "number" }.Contains(value)) number = c;
                    if (new[] { "姓名", "人名", "名字", "名称", "文件夹名", "文件夹名称", "素材名称", "素材文件名", "name" }.Contains(value)) name = c;
                }
                if (name >= 0) return new[] { r, number, name };
            }
            int columns = sheet.Rows.Count == 0 ? 0 : sheet.Rows.Max(r => r.Count);
            return new[] { -1, columns <= 1 ? -1 : 0, columns <= 1 ? 0 : 1 };
        }
        public static List<string> Scan(string root)
        {
            return Directory.GetDirectories(Path.GetFullPath(root))
                .Where(p => (File.GetAttributes(p) & FileAttributes.ReparsePoint) == 0)
                .OrderBy(p => p, StringComparer.OrdinalIgnoreCase).ToList();
        }
        public static bool CanFuzzyMatch(Job job)
        {
            return job.RenameFolder && job.Source.Length == 0 && NameError(job) == null
                && (job.Status == "未找到" || job.Status == "多个候选");
        }
        public static List<Job> Build(Sheet sheet, int start, int numberColumn, int nameColumn, string root)
        {
            root = Path.GetFullPath(root);
            // Only immediate children: never rename parents and their descendants in one batch.
            var folders = Scan(root);
            var jobs = new List<Job>(); int sequence = 0;
            foreach (var row in sheet.Rows.Skip(start))
            {
                string name = Planner.Clean(Tables.Cell(row, nameColumn));
                string number = numberColumn < 0 ? "" : Planner.Clean(Tables.Cell(row, numberColumn));
                if (name.Length == 0 && number.Length == 0) continue;
                sequence++;
                if (numberColumn < 0) number = sequence.ToString("D3", CultureInfo.InvariantCulture);
                else if (Regex.IsMatch(number, @"^[0-9]+$")) number = number.PadLeft(3, '0');
                var job = new Job { RenameFolder = true, Card = number, Requested = name }; jobs.Add(job);
                string error = NameError(job);
                if (error != null) { job.Status = "名称无效"; job.Detail = error; continue; }
                // Prefer an exact name; only use normalized names / trailing notes when unique.
                var candidates = folders.Where(p => String.Equals(Planner.Clean(Path.GetFileName(p)), name, StringComparison.OrdinalIgnoreCase)).ToList();
                string kind = "姓名精准匹配";
                if (candidates.Count == 0)
                {
                    candidates = folders.Where(p => Matches(Path.GetFileName(p), name)).ToList();
                    kind = "姓名匹配（忽略编号 / 括号备注 / 空格）";
                }
                if (candidates.Count == 0) { job.Status = "未找到"; job.Detail = "没有对应的子文件夹，可双击此行手动选择。"; }
                else if (candidates.Count > 1) { job.Status = "多个候选"; job.Detail = "请双击此行指定文件夹：" + String.Join("；", candidates.Select(Path.GetFileName)); }
                else try { Bind(job, candidates[0], root, kind); }
                    catch (IOException ex) { job.Status = "无法匹配"; job.Detail = ex.Message; }
            }
            Validate(jobs); return jobs;
        }
        static string NameError(Job job)
        {
            if (job.Card.Length == 0) return "编号为空，请选择编号列，或选择按表格顺序自动编号。";
            if (job.Requested.Length == 0) return "表中姓名为空。";
            if (Planner.ValidCard(job.Card) != null || Planner.ValidCard(job.Requested) != null || Planner.ValidCard(job.Card + job.Requested) != null)
                return "编号或姓名含无效字符、保留名称，或名称过长。";
            return null;
        }
        static bool SamePath(string a, string b)
        {
            return String.Equals(Path.GetFullPath(a).TrimEnd('\\', '/'), Path.GetFullPath(b).TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase);
        }
        public static void Bind(Job job, string source, string root, string kind = "手动匹配")
        {
            string error = NameError(job);
            if (error != null) throw new IOException(error);
            source = Path.GetFullPath(source);
            if (!SamePath(Path.GetDirectoryName(source), root)) throw new IOException("请选择素材目录内的直接子文件夹。");
            var info = new DirectoryInfo(source);
            if (!info.Exists) throw new IOException("所选文件夹不存在。");
            if ((info.Attributes & FileAttributes.ReparsePoint) != 0) throw new IOException("不支持链接文件夹，请选择实际文件夹。");
            job.RenameFolder = true; job.Convert = false; job.Source = source;
            job.Target = Path.Combine(Path.GetFullPath(root), job.Card + job.Requested);
            job.Size = info.CreationTimeUtc.Ticks; job.Modified = info.LastWriteTimeUtc.Ticks; job.MatchKind = kind;
        }
        public static void Validate(List<Job> jobs)
        {
            foreach (var job in jobs.Where(j => j.RenameFolder && j.Source.Length > 0))
            {
                job.Ready = false;
                string error = NameError(job);
                if (error != null) { job.Status = "名称无效"; job.Detail = error; }
                else if (!Directory.Exists(job.Source)) { job.Status = "源目录已变化"; job.Detail = "文件夹已移动或删除，请重新预览。"; }
                else if (SamePath(job.Source, job.Target)) { job.Status = "已对齐"; job.Detail = "文件夹已经使用目标名称，无需重复处理。"; }
                else if (job.Target.Length >= 248) { job.Status = "路径过长"; job.Detail = "请缩短父目录或名称。"; }
                else if (File.Exists(job.Target) || Directory.Exists(job.Target)) { job.Status = "目标已存在"; job.Detail = "不会合并或覆盖已有文件、文件夹。"; }
                else { job.Ready = true; job.Status = "待改名"; job.Detail = job.MatchKind + "；在原位置改名，文件夹内的文件名和内容保持不变。"; }
            }
            foreach (var group in jobs.Where(j => j.RenameFolder && j.Selected && j.Source.Length > 0).GroupBy(j => j.Source, StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1))
                foreach (var job in group) { job.Ready = false; job.Status = "重复匹配"; job.Detail = "多行对应同一文件夹，请取消勾选重复行。"; }
            foreach (var group in jobs.Where(j => j.RenameFolder && j.Selected && j.Target.Length > 0).GroupBy(j => j.Target, StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1))
                foreach (var job in group) { job.Ready = false; job.Status = "命名冲突"; job.Detail = "多行生成同一文件夹名，请取消勾选重复行。"; }
        }
        public static void Run(Job job)
        {
            string error = NameError(job);
            if (error != null) throw new IOException(error);
            if (!SamePath(Path.GetDirectoryName(job.Source), Path.GetDirectoryName(job.Target)) || Path.GetFileName(job.Target) != job.Card + job.Requested)
                throw new IOException("目标必须位于原目录，且与预览名称一致。");
            var info = new DirectoryInfo(job.Source);
            if (!info.Exists || info.CreationTimeUtc.Ticks != job.Size || info.LastWriteTimeUtc.Ticks != job.Modified || (info.Attributes & FileAttributes.ReparsePoint) != 0)
                throw new IOException("源文件夹在预览后发生变化，请重新预览。");
            if (File.Exists(job.Target) || Directory.Exists(job.Target)) throw new IOException("目标已存在，已跳过以避免覆盖。");
            Directory.Move(job.Source, job.Target);
        }
    }
}
