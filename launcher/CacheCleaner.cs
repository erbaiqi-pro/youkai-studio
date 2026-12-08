using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Web.Script.Serialization;

namespace Youkai.Standalone
{
    public class PayloadFile { public string Path; public long Length; public string Sha256; }
    public class PayloadManifest { public string Version; public string ContentId; public PayloadFile[] Files; }
    public class CacheCleanupEntry
    {
        public string Path, Status, Reason;
        public long RemovedBytes;
    }
    public class CacheCleanupReport
    {
        public string TimeUtc = DateTime.UtcNow.ToString("o");
        public string Current;
        public List<CacheCleanupEntry> Entries = new List<CacheCleanupEntry>();
    }

    public static class CacheCleaner
    {
        public const string InventoryName = ".payload-manifest.json";
        public const string LeaseName = ".in-use";
        static readonly StringComparer Paths = StringComparer.OrdinalIgnoreCase;
        static readonly JavaScriptSerializer Json = new JavaScriptSerializer { MaxJsonLength = 8 * 1024 * 1024 };
        public static string Full(string path) { return System.IO.Path.GetFullPath(path).TrimEnd('\\', '/'); }
        public static string MutexName(string apps)
        {
            using (var sha = SHA256.Create()) return "Local\\YOUKAI.Cache." + BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(Full(apps).ToUpperInvariant()))).Replace("-", "").Substring(0, 24);
        }
        static bool IsLinked(string path) { return (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0; }
        public static void RequirePlainPath(string path)
        {
            for (string probe = System.IO.Path.GetFullPath(path); !String.IsNullOrEmpty(probe); probe = System.IO.Path.GetDirectoryName(probe))
                if ((Directory.Exists(probe) || File.Exists(probe)) && IsLinked(probe)) throw new IOException("路径包含链接，已保留。");
        }
        static string Child(string root, string relative)
        {
            if (String.IsNullOrWhiteSpace(relative) || System.IO.Path.IsPathRooted(relative) || relative.Contains(":")) throw new IOException("缓存清单路径无效。");
            string full = Full(System.IO.Path.Combine(root, relative.Replace('/', '\\')));
            if (!full.StartsWith(Full(root) + "\\", StringComparison.OrdinalIgnoreCase) || relative.Split('/', '\\').Any(p => p == ".." || p == "工作数据")) throw new IOException("缓存清单包含受保护或越界路径。");
            return full;
        }
        static Version VersionOf(string value)
        {
            Version version;
            if (!Version.TryParse(value, out version)) throw new IOException("无法确认缓存版本，已保留。");
            return new Version(version.Major, version.Minor, Math.Max(0, version.Build), Math.Max(0, version.Revision));
        }
        public static string Hash(string file)
        {
            using (var input = File.OpenRead(file)) using (var sha = SHA256.Create()) return BitConverter.ToString(sha.ComputeHash(input)).Replace("-", "").ToLowerInvariant();
        }
        public static void SaveInventory(string root, PayloadManifest manifest)
        {
            RequirePlainPath(root);
            string destination = System.IO.Path.Combine(root, InventoryName);
            RequirePlainPath(destination);
            File.WriteAllText(destination, Json.Serialize(manifest), new UTF8Encoding(false));
        }
        static List<string> EnumeratePlainTree(string root, out List<string> directories)
        {
            var files = new List<string>(); directories = new List<string>();
            var pending = new Stack<string>(); pending.Push(root);
            while (pending.Count > 0)
            {
                string dir = pending.Pop();
                if (IsLinked(dir)) throw new IOException("缓存包含链接，已保留。");
                foreach (string file in Directory.GetFiles(dir)) { if (IsLinked(file)) throw new IOException("缓存包含链接，已保留。"); files.Add(Full(file)); }
                foreach (string child in Directory.GetDirectories(dir)) { if (IsLinked(child)) throw new IOException("缓存包含链接，已保留。"); directories.Add(Full(child)); pending.Push(child); }
            }
            return files;
        }
        static PayloadManifest ReadInventory(string directory, string marker, PayloadManifest current, out bool legacy)
        {
            string path = System.IO.Path.Combine(directory, InventoryName);
            legacy = !File.Exists(path);
            if (legacy) return current; // Older releases: only paths in today's distribution are eligible.
            RequirePlainPath(path);
            if (new FileInfo(path).Length > 8 * 1024 * 1024) throw new IOException("缓存清单异常，已保留。");
            var manifest = Json.Deserialize<PayloadManifest>(File.ReadAllText(path, Encoding.UTF8));
            if (manifest == null || manifest.ContentId != marker || manifest.Files == null || manifest.Files.Length == 0) throw new IOException("缓存清单与版本标记不符，已保留。");
            return manifest;
        }
        static void RemoveOne(string directory, PayloadManifest current, CacheCleanupEntry result)
        {
            string name = System.IO.Path.GetFileName(directory);
            if (!Regex.IsMatch(name, "^[0-9a-f]{20}$")) throw new IOException("非版本缓存目录，已保留。");
            RequirePlainPath(directory);
            string markerPath = System.IO.Path.Combine(directory, ".complete");
            RequirePlainPath(markerPath);
            if (!File.Exists(markerPath) || new FileInfo(markerPath).Length > 128) throw new IOException("缺少有效版本标记，已保留。");
            string marker = File.ReadAllText(markerPath, Encoding.UTF8);
            if (!Regex.IsMatch(marker, "^[0-9a-f]{64}$") || !marker.StartsWith(name, StringComparison.Ordinal)) throw new IOException("版本标记不匹配，已保留。");
            string executable = System.IO.Path.Combine(directory, "YOUKAI.exe");
            RequirePlainPath(executable);
            var product = FileVersionInfo.GetVersionInfo(executable);
            if (product.ProductName != "YOUKAI Studio" || product.CompanyName != "YOUKAI") throw new IOException("无法确认属于创作工具箱，已保留。");
            if (VersionOf(product.FileVersion) > VersionOf(current.Version)) throw new IOException("缓存版本比当前程序新，已保留。");
            bool legacy;
            var inventory = ReadInventory(directory, marker, current, out legacy);
            if (!legacy && VersionOf(inventory.Version) != VersionOf(product.FileVersion)) throw new IOException("清单与程序版本不符，已保留。");
            var allowed = new Dictionary<string, PayloadFile>(Paths);
            var allowedDirs = new HashSet<string>(Paths);
            foreach (var entry in inventory.Files)
            {
                string path = Child(directory, entry.Path);
                if (allowed.ContainsKey(path)) throw new IOException("缓存清单包含重复项。");
                allowed.Add(path, entry);
                for (string dir = System.IO.Path.GetDirectoryName(path); !Paths.Equals(dir, directory); dir = System.IO.Path.GetDirectoryName(dir)) allowedDirs.Add(dir);
            }
            List<string> dirs;
            var files = EnumeratePlainTree(directory, out dirs);
            var controls = new HashSet<string>(new[] { markerPath, System.IO.Path.Combine(directory, InventoryName), System.IO.Path.Combine(directory, LeaseName) }, Paths);
            if (files.Any(f => !allowed.ContainsKey(f) && !controls.Contains(f)) || dirs.Any(d => !allowedDirs.Contains(d))) throw new IOException("发现清单外文件或目录，整份缓存已保留。");
            if (!legacy)
                foreach (string file in files.Where(allowed.ContainsKey))
                {
                    var entry = allowed[file];
                    if (!Regex.IsMatch(entry.Sha256 ?? "", "^[0-9a-f]{64}$") || new FileInfo(file).Length != entry.Length || Hash(file) != entry.Sha256) throw new IOException("缓存文件已被修改，整份缓存已保留。");
                }
            string lease = System.IO.Path.Combine(directory, LeaseName);
            using (var guard = new FileStream(lease, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None))
            {
                // Preflight every payload file before deleting any of them.
                foreach (string file in files.Where(allowed.ContainsKey))
                    using (var probe = new FileStream(file, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) { }
                // Remove the main executable first: a legacy launch racing us cannot start a half-removed app.
                foreach (string file in files.Where(f => allowed.ContainsKey(f)).OrderBy(f => Paths.Equals(f, executable) ? 0 : 1))
                {
                    RequirePlainPath(file);
                    long length = new FileInfo(file).Length;
                    File.Delete(file); result.RemovedBytes += length;
                }
            }
            // Never use recursive deletion. Anything newly added to the cache stays intact.
            foreach (string file in controls) if (File.Exists(file)) { RequirePlainPath(file); long length = new FileInfo(file).Length; File.Delete(file); result.RemovedBytes += length; }
            foreach (string dir in dirs.OrderByDescending(d => d.Length)) if (Directory.Exists(dir) && !Directory.EnumerateFileSystemEntries(dir).Any()) { RequirePlainPath(dir); Directory.Delete(dir, false); }
            if (!Directory.EnumerateFileSystemEntries(directory).Any()) Directory.Delete(directory, false);
            result.Status = "已清理"; result.Reason = legacy ? "旧版程序缓存；版本标记、程序归属及全部路径已核验" : "已核验清单和文件校验值";
        }
        // Caller holds MutexName(apps) across prepare, successful startup and cleanup.
        public static CacheCleanupReport Clean(string apps, string currentRoot, PayloadManifest current)
        {
            apps = Full(apps); currentRoot = Full(currentRoot);
            RequirePlainPath(apps);
            if (!Paths.Equals(System.IO.Path.GetDirectoryName(currentRoot), apps) || System.IO.Path.GetFileName(currentRoot) != current.ContentId.Substring(0, 20)) throw new IOException("当前缓存路径无效，清理已取消。");
            RequirePlainPath(currentRoot);
            string currentMarker = System.IO.Path.Combine(currentRoot, ".complete");
            if (!File.Exists(currentMarker) || File.ReadAllText(currentMarker, Encoding.UTF8) != current.ContentId || !File.Exists(System.IO.Path.Combine(currentRoot, "YOUKAI.exe"))) throw new IOException("当前版本未准备完成，清理已取消。");
            var result = new CacheCleanupReport { Current = currentRoot };
            foreach (string candidate in Directory.GetDirectories(apps))
            {
                string directory = Full(candidate);
                if (Paths.Equals(directory, currentRoot)) continue;
                var entry = new CacheCleanupEntry { Path = directory, Status = "已保留" }; result.Entries.Add(entry);
                try
                {
                    if (!Paths.Equals(System.IO.Path.GetDirectoryName(directory), apps)) throw new IOException("目录超出缓存范围，已保留。");
                    string name = System.IO.Path.GetFileName(directory);
                    if (!Regex.IsMatch(name, "^[0-9a-f]{20}$")) throw new IOException("非版本缓存目录，已保留。");
                    using (var mutex = new Mutex(false, "Local\\YOUKAI.Prepare." + name))
                    {
                        bool owned = false;
                        try { try { owned = mutex.WaitOne(0); } catch (AbandonedMutexException) { owned = true; } if (!owned) throw new IOException("旧版本正在准备模块，已保留。"); RemoveOne(directory, current, entry); }
                        finally { if (owned) mutex.ReleaseMutex(); }
                    }
                }
                catch (Exception ex) { entry.Status = entry.RemovedBytes > 0 ? "部分清理" : "已保留"; entry.Reason = ex.Message; }
            }
            return result;
        }
    }
}
