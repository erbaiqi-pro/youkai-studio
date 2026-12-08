using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace Youkai.AiPdf
{
    internal sealed class ArtboardRange
    {
        readonly List<KeyValuePair<int, int>> intervals = new List<KeyValuePair<int, int>>();
        public readonly string Value;
        public readonly int Last;

        public ArtboardRange(string text)
        {
            text = (text ?? "").Trim();
            Value = "";
            if (text.Length == 0 || text == "全部") return;

            var parts = new List<string>();
            foreach (string part in text.Replace('，', ',').Split(','))
            {
                string[] bounds = part.Split('-');
                int start = ParseNumber(bounds[0]), end = start;
                if (bounds.Length == 2) end = ParseNumber(bounds[1]);
                if (bounds.Length > 2 || start > end) throw InvalidRange();
                intervals.Add(new KeyValuePair<int, int>(start, end));
                Last = Math.Max(Last, end);
                parts.Add(start == end ? Number(start) : Number(start) + "-" + Number(end));
            }
            Value = string.Join(",", parts);
        }

        public IEnumerable<int> Select(int count)
        {
            if (Last > count) throw new ArgumentException("所选画板超出范围，当前文件有 " + count + " 个画板。");
            if (intervals.Count == 0) return Enumerable.Range(1, count);

            var result = new SortedSet<int>();
            foreach (var interval in intervals)
                result.UnionWith(Enumerable.Range(interval.Key, interval.Value - interval.Key + 1));
            return result;
        }

        static int ParseNumber(string input)
        {
            int number;
            if (!Int32.TryParse(input.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out number) || number <= 0)
                throw InvalidRange();
            return number;
        }

        static string Number(int number) { return number.ToString(CultureInfo.InvariantCulture); }

        static ArgumentException InvalidRange() { return new ArgumentException("画板请填写「全部」或页码，如 2 或 1-3,5。"); }
    }
}
