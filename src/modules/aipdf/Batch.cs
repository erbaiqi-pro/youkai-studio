using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

namespace Youkai.AiPdf
{
    internal sealed class FolderPair
    {
        public readonly string Source, Output;
        public readonly ArtboardRange Range;
        public readonly bool Split;

        public FolderPair(string source, string output, ArtboardRange range, bool split)
        {
            Source = Normalize(source);
            Output = Normalize(output);
            Range = range;
            Split = split;
        }

        static string Normalize(string path)
        {
            path = (path ?? "").Trim().Trim('"');
            if (path.Length < 3 || !(path[1] == ':' && IsSeparator(path[2]) || IsSeparator(path[0]) && IsSeparator(path[1])))
                throw new ArgumentException("请输入完整的文件夹路径。");
            return Path.GetFullPath(path);
        }

        static bool IsSeparator(char c) { return c == '\\' || c == '/'; }
    }

    internal sealed class Batch
    {
        public enum Result { Exported, Skipped, Failed }

        sealed class Job
        {
            public readonly string Source, Target;
            public readonly FolderPair Folder;

            public Job(string source, FolderPair folder)
            {
                Source = source;
                Folder = folder;
                Target = Path.Combine(folder.Output, Path.GetFileNameWithoutExtension(source) + ".pdf");
            }

            public string ArtboardTarget(int number)
            {
                return Path.Combine(Folder.Output, Path.GetFileNameWithoutExtension(Source) + "-画板" + number.ToString("D2", CultureInfo.InvariantCulture) + ".pdf");
            }
        }

        public static string Run(IList<FolderPair> folders, string preset, Func<bool> stopped, Action<string> log, Action<int, int> progress)
        {
            var jobs = new List<Job>();
            var targets = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var conflicts = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            int folderErrors = 0, exported = 0, skipped = 0, failed = 0, processed = 0;
            foreach (FolderPair folder in folders)
            {
                if (stopped()) break;
                try
                {
                    string[] files = Directory.EnumerateFiles(folder.Source)
                        .Where(file => String.Equals(Path.GetExtension(file), ".ai", StringComparison.OrdinalIgnoreCase))
                        .OrderBy(file => file, StringComparer.OrdinalIgnoreCase).ToArray();
                    if (files.Length == 0) log("没有找到 AI 文件｜" + folder.Source);
                    foreach (string file in files)
                    {
                        var job = new Job(file, folder);
                        jobs.Add(job);
                        if (!targets.Add(job.Target)) conflicts.Add(job.Target);
                    }
                }
                catch (Exception ex)
                {
                    folderErrors++;
                    log("读取文件夹失败｜" + folder.Source + "｜" + ex.Message);
                }
            }

            progress(0, jobs.Count);
            Illustrator illustrator = null;
            try
            {
                foreach (var job in jobs)
                {
                    if (stopped()) break;
                    if (conflicts.Contains(job.Target))
                    {
                        failed++;
                        log("目标文件主名冲突｜" + job.Source + " → " + job.Folder.Output);
                    }
                    else if (!job.Folder.Split && OutputExists(job.Target))
                    {
                        skipped++;
                        log("已存在，跳过｜" + job.Target);
                    }
                    else
                    {
                        if (illustrator == null)
                        {
                            illustrator = new Illustrator();
                            if (!illustrator.ReadPresets().Contains(preset, StringComparer.Ordinal))
                                throw new InvalidOperationException("Illustrator 中已找不到当前预设，请重新读取并选择。");
                        }
                        if (stopped()) break;
                        log("正在导出｜" + job.Source);
                        foreach (Result result in ExportJob(job, preset, illustrator, stopped, log))
                        {
                            if (result == Result.Exported) exported++;
                            else if (result == Result.Skipped) skipped++;
                            else failed++;
                        }
                    }
                    progress(++processed, jobs.Count);
                }
            }
            finally { if (illustrator != null) illustrator.Dispose(); }

            string summary = (stopped() ? "已停止" : "批次结束") + " · 成功 " + exported + " · 跳过 " + skipped + " · 失败 " + failed;
            if (folderErrors > 0) summary += " · 文件夹读取失败 " + folderErrors;
            if (stopped() && processed < jobs.Count) summary += " · 未处理 " + (jobs.Count - processed);
            return summary;
        }

        static IEnumerable<Result> ExportJob(Job job, string preset, Illustrator illustrator, Func<bool> stopped, Action<string> log)
        {
            if (!job.Folder.Split)
            {
                yield return Export(job.Source, job.Target, preset, job.Folder.Range, illustrator, log);
                yield break;
            }

            IEnumerable<int> numbers;
            try { numbers = job.Folder.Range.Select(illustrator.ReadArtboardCount(job.Source)); }
            catch (Exception ex)
            {
                log("读取画板失败｜" + job.Source + "｜" + ex.Message);
                numbers = null;
            }
            if (numbers == null)
            {
                yield return Result.Failed;
                yield break;
            }

            foreach (int number in numbers)
            {
                if (stopped()) yield break;
                string target = job.ArtboardTarget(number);
                if (OutputExists(target))
                {
                    log("已存在，跳过｜" + target);
                    yield return Result.Skipped;
                    continue;
                }
                var range = new ArtboardRange(number.ToString(CultureInfo.InvariantCulture));
                yield return Export(job.Source, target, preset, range, illustrator, log);
            }
        }

        static bool OutputExists(string target) { return File.Exists(target) || Directory.Exists(target); }

        static Result Export(string source, string target, string preset, ArtboardRange range, Illustrator illustrator, Action<string> log)
        {
            string tempFolder = Path.Combine(Path.GetDirectoryName(target), ".youkai-" + Guid.NewGuid().ToString("N"));
            string tempPdf = Path.Combine(tempFolder, Path.GetFileName(target));
            try
            {
                Directory.CreateDirectory(tempFolder);
                illustrator.SavePdf(source, tempPdf, preset, range);
                using (FileStream stream = File.OpenRead(tempPdf))
                {
                    if (stream.ReadByte() != '%' || stream.ReadByte() != 'P' || stream.ReadByte() != 'D' ||
                        stream.ReadByte() != 'F' || stream.ReadByte() != '-')
                        throw new IOException("Illustrator 输出的文件缺少 PDF 文件头。");
                }
                try { File.Move(tempPdf, target); }
                catch (IOException)
                {
                    if (!OutputExists(target)) throw;
                    log("已存在，跳过｜" + target);
                    return Result.Skipped;
                }
                log("成功｜" + target);
                return Result.Exported;
            }
            catch (Exception ex)
            {
                log("失败｜" + source + " → " + target + "｜" + ex.Message);
                return Result.Failed;
            }
            finally
            {
                try
                {
                    if (File.Exists(tempPdf)) File.Delete(tempPdf);
                    if (Directory.Exists(tempFolder)) Directory.Delete(tempFolder);
                }
                catch (IOException ex) { log("无法清理临时文件夹｜" + tempFolder + "｜" + ex.Message); }
                catch (UnauthorizedAccessException ex) { log("无法清理临时文件夹｜" + tempFolder + "｜" + ex.Message); }
            }
        }
    }
}
