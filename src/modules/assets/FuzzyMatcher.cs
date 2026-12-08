using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace CardAssets
{
    public sealed class MatchCandidate
    {
        public string Path, Reason;
        public int Score;
        public bool IsNameVariant;
    }

    public sealed class FuzzyMatcher
    {
        sealed class Entry { public string Path, Extension, Name, Bare, Code; }
        readonly List<Entry> entries;
        readonly bool folders;
        static string Normalize(string value) { return Regex.Replace(Planner.Clean(value).Normalize(NormalizationForm.FormKC), @"\s+", "").ToLowerInvariant(); }
        static string WithoutNotes(string value) { return Regex.Replace(value, @"(?:\([^()]*\)|\[[^\[\]]*\]|【[^【】]*】|\{[^{}]*\})+$", ""); }
        static string Code(string value) { return Regex.Match(value, @"^[a-z]*\d+[a-z]*").Value; }
        public FuzzyMatcher(IEnumerable<string> files, bool folders = false)
        {
            this.folders = folders;
            entries = files.Distinct(StringComparer.OrdinalIgnoreCase).Select(path => {
                string name = folders ? FolderName(System.IO.Path.GetFileName(path)) : Normalize(System.IO.Path.GetFileNameWithoutExtension(path));
                return new Entry { Path = path, Extension = System.IO.Path.GetExtension(path).ToLowerInvariant(), Name = name, Bare = WithoutNotes(name), Code = Code(name) };
            }).ToList();
        }
        public List<MatchCandidate> Find(string requested)
        {
            if (folders) return FindFolders(requested);
            string extension = System.IO.Path.GetExtension(requested).ToLowerInvariant();
            bool explicitExtension = Planner.Extensions.Contains(extension);
            string name = Normalize(explicitExtension ? System.IO.Path.GetFileNameWithoutExtension(requested) : requested);
            string bare = WithoutNotes(name), code = Code(name);
            var candidates = new List<MatchCandidate>();
            if (name.Length == 0) return candidates;
            foreach (var entry in entries)
            {
                if (explicitExtension && entry.Extension != extension) continue;
                // Similar card codes are different assets, even when the remaining title is identical.
                if (code.Length > 0 && entry.Code.Length > 0 && code != entry.Code) continue;
                int score = 0; string reason = ""; bool variant = true;
                if (name == entry.Name) { score = 100; reason = "忽略空格 / 全半角差异"; }
                else if (bare.Length > 0 && bare == entry.Bare) { score = 98; reason = "忽略末尾括号备注"; }
                else if (name.Length >= 4 && entry.Name.Contains(name)) { score = 94; reason = "文件名包含表中素材名"; }
                else if (entry.Name.Length >= 4 && name.Contains(entry.Name)) { score = 90; reason = "表中素材名包含文件名"; }
                else
                {
                    variant = false;
                    int length = Math.Max(name.Length, entry.Name.Length);
                    if (Math.Min(name.Length, entry.Name.Length) < 4 || length > 512) continue;
                    int limit = length / 5;
                    int distance = Distance(name, entry.Name, limit);
                    if (distance > limit) continue;
                    score = (int)Math.Round(100.0 * (length - distance) / length); reason = "名称近似 " + score + "%";
                }
                candidates.Add(new MatchCandidate { Path = entry.Path, Score = score, Reason = reason, IsNameVariant = variant });
            }
            return candidates.OrderByDescending(c => c.Score).ThenBy(c => c.Path, StringComparer.OrdinalIgnoreCase).ToList();
        }
        // A dot belongs to a folder's name; never treat it as a file extension.
        static string FolderName(string value) { return Regex.Replace(Normalize(value), @"^\d+[\s._-]*", ""); }
        static string PersonKey(string value) { return Regex.Replace(WithoutNotes(value), @"[·•・._\-—–]+", ""); }
        List<MatchCandidate> FindFolders(string requested)
        {
            string name = Normalize(requested), person = PersonKey(name);
            var found = new List<MatchCandidate>();
            if (person.Length == 0) return found;
            foreach (var entry in entries)
            {
                string other = PersonKey(entry.Name);
                if (other.Length == 0) continue;
                int score; string reason; bool variant = true;
                if (name == entry.Name) { score = 100; reason = "忽略原编号 / 空格 / 全半角差异"; }
                else if (person == other) { score = 98; reason = "忽略括号备注 / 姓名分隔符"; }
                else if (person.Length >= 2 && other.Contains(person)) { score = 94; reason = "文件夹名包含表中姓名"; }
                else if (other.Length >= 2 && person.Contains(other)) { score = 90; reason = "表中姓名包含文件夹名"; }
                else
                {
                    // Two- and three-character names can have a one-character typo.
                    // These are suggestions only: the folder dialog always requires confirmation.
                    int length = Math.Max(person.Length, other.Length);
                    if (Math.Min(person.Length, other.Length) < 2 || length > 512) continue;
                    int limit = Math.Max(1, length / 5), distance = Distance(person, other, limit);
                    if (distance > limit) continue;
                    score = (int)Math.Round(100.0 * (length - distance) / length);
                    reason = "姓名近似 " + score + "%（需核对）"; variant = false;
                }
                found.Add(new MatchCandidate { Path = entry.Path, Score = score, Reason = reason, IsNameVariant = variant });
            }
            return found.OrderByDescending(c => c.Score).ThenBy(c => c.Path, StringComparer.OrdinalIgnoreCase).ToList();
        }
        // Banded edit distance keeps unrelated long filenames inexpensive to reject.
        static int Distance(string a, string b, int limit)
        {
            if (Math.Abs(a.Length - b.Length) > limit) return limit + 1;
            int[] previous = Enumerable.Range(0, b.Length + 1).ToArray(), current = new int[b.Length + 1];
            for (int i = 1; i <= a.Length; i++)
            {
                int first = Math.Max(1, i - limit), last = Math.Min(b.Length, i + limit), best = limit + 1;
                current[0] = i;
                if (first > 1) current[first - 1] = limit + 1;
                for (int j = first; j <= last; j++)
                {
                    current[j] = Math.Min(Math.Min(previous[j] + 1, current[j - 1] + 1), previous[j - 1] + (a[i - 1] == b[j - 1] ? 0 : 1));
                    best = Math.Min(best, current[j]);
                }
                if (best > limit) return limit + 1;
                if (last < b.Length) current[last + 1] = limit + 1;
                var swap = previous; previous = current; current = swap;
            }
            return previous[b.Length];
        }
    }
}
