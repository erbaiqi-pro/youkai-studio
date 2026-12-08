using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace CardAssets
{
    public sealed class Photoshop : IDisposable
    {
        object instance;
        Exception connectionFailure;
        public static string Js(string text)
        {
            var b = new StringBuilder("\"");
            foreach (char c in text) { if (c == '\\' || c == '"') b.Append('\\').Append(c); else if (c < 32 || c > 126) b.Append("\\u").Append(((int)c).ToString("x4")); else b.Append(c); }
            return b.Append('"').ToString();
        }
        public void Convert(string source, string target)
        {
            if (connectionFailure != null) throw connectionFailure;
            if (instance == null)
            {
                var type = Type.GetTypeFromProgID("Photoshop.Application");
                if (type == null) throw new InvalidOperationException("没有检测到 Photoshop。请安装并启动 Photoshop 后再试。");
                try
                {
                    try { instance = Marshal.GetActiveObject("Photoshop.Application"); }
                    catch (COMException) { instance = Activator.CreateInstance(type); }
                }
                catch (Exception ex) { connectionFailure = new InvalidOperationException("无法连接 Photoshop。请重新预览后点“导出 PS 脚本”，在 Photoshop 的“文件 → 脚本 → 浏览”中运行。" + ex.Message); throw connectionFailure; }
            }
            string script = @"(function () {
var src = new File(SOURCE), dst = new File(TARGET);
if (dst.exists) throw new Error('目标文件已存在');
for (var i = 0; i < app.documents.length; i++) {
    var openPath = ''; try { openPath = app.documents[i].fullName.fsName; } catch (ignore) {}
    if (openPath.toLowerCase() == src.fsName.toLowerCase()) throw new Error('该素材已在 Photoshop 打开，请保存并关闭此素材后重试');
}
var oldDialogs = app.displayDialogs, doc = null, previous = null;
if (app.documents.length) previous = app.activeDocument;
try {
    app.displayDialogs = DialogModes.NO;
    doc = app.open(src);
    if (doc.width.as('px') > 30000 || doc.height.as('px') > 30000) throw new Error('图片超过 PSD 尺寸限制，请使用 PSB');
    var opt = new PhotoshopSaveOptions();
    opt.layers = true; opt.alphaChannels = true; opt.annotations = true;
    opt.embedColorProfile = true; opt.spotColors = true;
    doc.saveAs(dst, opt, true, Extension.LOWERCASE);
    return 'OK';
} finally {
    try { if (doc) doc.close(SaveOptions.DONOTSAVECHANGES); }
    finally { app.displayDialogs = oldDialogs; if (previous) { try { app.activeDocument = previous; } catch (ignore2) {} } }
}
})()";
            script = System.Text.RegularExpressions.Regex.Replace(script, @"\b(SOURCE|TARGET)\b", m => m.Value == "SOURCE" ? Js(source) : Js(target));
            dynamic app = instance;
            string result = ConvertResult(app.DoJavaScript(script));
            if (result != "OK") throw new IOException("Photoshop 未返回转换成功状态。");
            using (var stream = File.OpenRead(target))
            {
                byte[] header = new byte[6];
                if (stream.Read(header, 0, 6) != 6 || Encoding.ASCII.GetString(header, 0, 4) != "8BPS" || header[4] != 0 || header[5] != 1) throw new IOException("输出不是有效的 PSD 文件。");
            }
        }
        static string ConvertResult(object result) { return System.Convert.ToString(result); }
        public void Dispose() { if (instance != null && Marshal.IsComObject(instance)) Marshal.FinalReleaseComObject(instance); instance = null; }
    }
    public static class Processor
    {
        public static void Run(Job j, Photoshop photoshop)
        {
            if (j.RenameFolder) { FolderRenamer.Run(j); return; }
            var before = new FileInfo(j.Source);
            if (!before.Exists || before.Length != j.Size || before.LastWriteTimeUtc.Ticks != j.Modified) throw new IOException("源素材在预览后发生变化，请重新预览。");
            if (File.Exists(j.Target) || Directory.Exists(j.Target)) throw new IOException("目标已存在，已跳过以避免覆盖。");
            Directory.CreateDirectory(Path.GetDirectoryName(j.Target));
            string temp = Path.Combine(Path.GetDirectoryName(j.Target), ".cardassets-" + Guid.NewGuid().ToString("N") + Path.GetExtension(j.Target));
            try
            {
                if (j.Convert) photoshop.Convert(j.Source, temp);
                else File.Copy(j.Source, temp, false);
                var after = new FileInfo(j.Source);
                if (!after.Exists || after.Length != j.Size || after.LastWriteTimeUtc.Ticks != j.Modified) throw new IOException("处理时源素材发生变化，未输出结果，请重新预览。");
                File.Move(temp, j.Target);
            }
            finally { if (File.Exists(temp)) File.Delete(temp); }
        }
    }
}
