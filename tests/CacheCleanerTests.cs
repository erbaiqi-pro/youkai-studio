using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;
using Youkai.Standalone;

[assembly: AssemblyProduct("YOUKAI Studio")]
[assembly: AssemblyCompany("YOUKAI")]
[assembly: AssemblyFileVersion("99.0.0.0")]
class CacheCleanerTests
{
    static string root, apps, currentRoot, shell, version;
    static PayloadManifest current;
    static int checks;
    static string Folder(string path) { Directory.CreateDirectory(path); return path; }
    static void Check(bool ok, string description) { if (!ok) throw new Exception("FAIL: " + description); checks++; Console.WriteLine("PASS: " + description); }
    static PayloadFile Entry(string directory, string path) { string file = Path.Combine(directory, path); return new PayloadFile { Path = path.Replace('\\', '/'), Length = new FileInfo(file).Length, Sha256 = CacheCleaner.Hash(file) }; }
    static string Fixture(bool inventory)
    {
        string id = Guid.NewGuid().ToString("N") + Guid.NewGuid().ToString("N");
        string folder = Folder(Path.Combine(apps, id.Substring(0, 20)));
        File.Copy(shell, Path.Combine(folder, "YOUKAI.exe"));
        Folder(Path.Combine(folder, "runtime")); File.WriteAllText(Path.Combine(folder, "runtime", "module.bin"), "owned runtime");
        File.WriteAllText(Path.Combine(folder, ".complete"), id);
        if (inventory) CacheCleaner.SaveInventory(folder, new PayloadManifest { ContentId = id, Version = version, Files = new[] { Entry(folder, "YOUKAI.exe"), Entry(folder, "runtime/module.bin") } });
        return folder;
    }
    static CacheCleanupEntry Clean(string path) { return CacheCleaner.Clean(apps, currentRoot, current).Entries.Single(e => e.Path == path); }
    static void Retained(string path, string reason) { var result = Clean(path); Check(result.Status == "已保留" && File.Exists(Path.Combine(path, "YOUKAI.exe")), reason); }
    static void Link(string path, string target)
    {
        var info = new ProcessStartInfo("cmd.exe", "/c mklink /J \"" + path + "\" \"" + target + "\"") { UseShellExecute = false, CreateNoWindow = true, WindowStyle = ProcessWindowStyle.Hidden, RedirectStandardOutput = true, RedirectStandardError = true };
        using (var process = Process.Start(info)) { string output = process.StandardOutput.ReadToEnd() + process.StandardError.ReadToEnd(); process.WaitForExit(); if (process.ExitCode != 0) throw new Exception(output); }
    }
    static int Main(string[] args)
    {
        try
        {
            shell = Path.GetFullPath(args[0]); root = Folder(Path.Combine(Path.GetFullPath(args[1]), "cache-tests-" + DateTime.Now.ToString("yyyyMMdd-HHmmss")));
            version = FileVersionInfo.GetVersionInfo(shell).FileVersion;
            apps = Folder(Path.Combine(root, "apps"));
            string work = Folder(Path.Combine(root, "工作数据")), other = Folder(Path.Combine(root, "personal"));
            File.WriteAllText(Path.Combine(work, "成果.psd"), "user result"); File.WriteAllText(Path.Combine(other, "private.txt"), "keep forever");
            currentRoot = Fixture(true);
            current = new JavaScriptSerializer().Deserialize<PayloadManifest>(File.ReadAllText(Path.Combine(currentRoot, CacheCleaner.InventoryName)));
            string owned = Fixture(true); var removed = Clean(owned);
            Check(removed.Status == "已清理" && removed.RemovedBytes > 0 && !Directory.Exists(owned), "Owned old cache is removed after inventory verification");
            string legacy = Fixture(false); Check(Clean(legacy).Status == "已清理" && !Directory.Exists(legacy), "Legacy cache requires matching marker, product and distribution paths");
            Check(Directory.Exists(currentRoot) && File.ReadAllText(Path.Combine(work, "成果.psd")) == "user result" && File.ReadAllText(Path.Combine(other, "private.txt")) == "keep forever", "Current cache, work data and outside files are preserved");

            string unknown = Fixture(true); File.WriteAllText(Path.Combine(unknown, "我的素材.psd"), "personal asset"); Retained(unknown, "An extra file preserves the entire cache");
            Check(File.ReadAllText(Path.Combine(unknown, "我的素材.psd")) == "personal asset", "Extra file content is untouched");
            string unknownDir = Fixture(false); Folder(Path.Combine(unknownDir, "我的空目录")); Retained(unknownDir, "Even an unknown empty directory is preserved");
            string data = Fixture(false); Folder(Path.Combine(data, "工作数据")); File.WriteAllText(Path.Combine(data, "工作数据", "项目.txt"), "user project"); Retained(data, "Work data inside a legacy cache blocks removal");
            string changed = Fixture(true); File.WriteAllText(Path.Combine(changed, "runtime", "module.bin"), "edited runtim"); Retained(changed, "Modified managed file preserves the whole cache");
            string corrupted = Fixture(true); File.WriteAllText(Path.Combine(corrupted, CacheCleaner.InventoryName), "broken json"); Retained(corrupted, "Malformed inventory is preserved");
            string marker = Fixture(false); File.WriteAllText(Path.Combine(marker, ".complete"), new string('0', 64)); Retained(marker, "Mismatched completion marker is preserved");
            string missing = Fixture(false); File.Delete(Path.Combine(missing, ".complete")); Retained(missing, "Missing completion marker is preserved");
            string nonApp = Fixture(false); File.Copy(typeof(object).Assembly.Location, Path.Combine(nonApp, "YOUKAI.exe"), true); Retained(nonApp, "Other products are never removed based on directory name alone");
            string newer = Fixture(false); File.Copy(Assembly.GetExecutingAssembly().Location, Path.Combine(newer, "YOUKAI.exe"), true); Retained(newer, "Newer application versions are preserved on rollback");
            string inUse = Fixture(true); string lockFile = Path.Combine(inUse, CacheCleaner.LeaseName); File.WriteAllText(lockFile, "");
            using (var held = new FileStream(lockFile, FileMode.Open, FileAccess.Read, FileShare.Read)) Retained(inUse, "An active runtime lease prevents removal");
            Check(Clean(inUse).Status == "已清理", "An idle cache is cleaned on the next attempt after the app closes");
            string busy = Fixture(false);
            using (var held = new FileStream(Path.Combine(busy, "runtime", "module.bin"), FileMode.Open, FileAccess.Read, FileShare.Read)) Retained(busy, "A locked legacy payload prevents any removal");
            Check(Clean(busy).Status == "已清理", "Legacy cache can be cleaned after its files unlock");
            string preparing = Fixture(false);
            using (var held = new ManualResetEvent(false)) using (var release = new ManualResetEvent(false))
            {
                var thread = new Thread(delegate() { using (var mutex = new Mutex(false, "Local\\YOUKAI.Prepare." + Path.GetFileName(preparing))) { mutex.WaitOne(); held.Set(); release.WaitOne(); mutex.ReleaseMutex(); } }); thread.Start(); held.WaitOne();
                Retained(preparing, "A cache being prepared by another launcher is skipped"); release.Set(); thread.Join();
            }
            string traversal = Fixture(true);
            var badManifest = new PayloadManifest { ContentId = File.ReadAllText(Path.Combine(traversal, ".complete")), Version = version, Files = new[] { new PayloadFile { Path = "../../personal/private.txt" } } };
            CacheCleaner.SaveInventory(traversal, badManifest); Retained(traversal, "Inventory path traversal is rejected");
            string linked = Fixture(false); Link(Path.Combine(linked, "runtime", "linked"), other); Retained(linked, "Nested junction protects the entire cache and its destination");
            string linkedRoot = Path.Combine(apps, new string('b', 20)); Link(linkedRoot, other);
            Check(Clean(linkedRoot).Status == "已保留" && File.ReadAllText(Path.Combine(other, "private.txt")) == "keep forever", "A cache-root junction cannot escape the app directory");
            string stray = Folder(Path.Combine(apps, "普通文件夹")); File.WriteAllText(Path.Combine(stray, "保留.txt"), "unrelated");
            Check(Clean(stray).Status == "已保留" && File.Exists(Path.Combine(stray, "保留.txt")), "Non-cache directories are untouched");
            bool blocked = false; try { CacheCleaner.Clean(apps, other, current); } catch (IOException) { blocked = true; }
            Check(blocked, "Cleanup requires the current runtime to be a direct cache child");
            File.Delete(Path.Combine(currentRoot, ".complete")); blocked = false;
            try { CacheCleaner.Clean(apps, currentRoot, current); } catch (IOException) { blocked = true; }
            Check(blocked && File.Exists(Path.Combine(unknown, "我的素材.psd")), "Incomplete current runtime cannot trigger cleanup");
            Check(File.ReadAllText(Path.Combine(work, "成果.psd")) == "user result" && File.ReadAllText(Path.Combine(other, "private.txt")) == "keep forever", "All protection tests leave user data unchanged");
            Console.WriteLine("SUCCESS: " + checks + " cleanup checks. " + root); return 0;
        }
        catch (Exception ex) { Console.WriteLine(ex); return 1; }
    }
}
