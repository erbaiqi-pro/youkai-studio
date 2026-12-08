using System;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Web.Script.Serialization;

namespace Youkai.AiPdf
{
    internal sealed class Illustrator : IDisposable
    {
        readonly object application;
        readonly JavaScriptSerializer json = new JavaScriptSerializer();

        public Illustrator()
        {
            const string programId = "Illustrator.Application";
            Type type = Type.GetTypeFromProgID(programId);
            if (type == null) throw new InvalidOperationException("找不到 Adobe Illustrator。请确认已安装并可正常打开。");
            try { application = Marshal.GetActiveObject(programId); }
            catch (COMException ex)
            {
                if (ex.ErrorCode != unchecked((int)0x800401E3)) throw;
                application = Activator.CreateInstance(type);
            }
        }

        public string[] ReadPresets()
        {
            string list = Run(@"(function () {
                var names = app.PDFPresetsList, result = [];
                for (var i = 0; i < names.length; i++) result.push(encodeURIComponent(names[i]));
                return result.join('\n');
            }())");
            string[] presets = list.Split(new[] { '\n' }, StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i < presets.Length; i++) presets[i] = Uri.UnescapeDataString(presets[i]);
            return presets;
        }

        public int ReadArtboardCount(string source)
        {
            string result = RunWithDocument(source, "return String(document.artboards.length);");
            int count;
            if (!Int32.TryParse(result, NumberStyles.None, CultureInfo.InvariantCulture, out count) || count <= 0)
                throw new IOException("Illustrator 未返回有效的画板数量。");
            return count;
        }

        public void SavePdf(string source, string target, string preset, ArtboardRange range)
        {
            string result = RunWithDocument(source, @"
                if (document.artboards.length < " + range.Last.ToString(CultureInfo.InvariantCulture) + @")
                    return 'RANGE|' + document.artboards.length;
                var settings = new PDFSaveOptions();
                settings.pDFPreset = " + JsString(preset) + @";
                settings.artboardRange = " + JsString(range.Value) + @";
                settings.viewAfterSaving = false;
                document.saveAs(new File(" + JsString(target) + @"), settings);
                return 'OK';");
            if (result.StartsWith("RANGE|", StringComparison.Ordinal))
                throw new IOException("所选画板超出范围，当前文件有 " + result.Substring(6) + " 个画板。");
            if (result != "OK") throw new IOException("Illustrator 未确认 PDF 导出完成。");
        }

        string RunWithDocument(string source, string command)
        {
            string script = @"(function (sourcePath) {
                function pathKey(file) { return file.fsName.toLowerCase(); }
                var source = new File(sourcePath), document = null, previous = null;
                var interaction = app.userInteractionLevel, workingFolder = Folder.current;
                var initialCount = app.documents.length;
                try {
                    for (var i = 0; i < initialCount; i++) {
                        var open = app.documents[i], savedPath = null;
                        try { savedPath = open.fullName; } catch (ignored) {}
                        if (savedPath && pathKey(savedPath) === pathKey(source)) return 'OPEN';
                    }
                    if (initialCount) previous = app.activeDocument;
                    app.userInteractionLevel = UserInteractionLevel.DISPLAYALERTS;
                    document = app.open(source);
                    if (!document || app.documents.length <= initialCount) {
                        document = null;
                        return 'OPEN';
                    }
                    " + command + @"
                } catch (error) {
                    return 'ERROR|' + error.message;
                } finally {
                    try {
                        if (document) document.close(SaveOptions.DONOTSAVECHANGES);
                    } finally {
                        app.userInteractionLevel = interaction;
                        Folder.current = workingFolder;
                        if (previous) previous.activate();
                    }
                }
            }(" + JsString(source) + "))";
            string result = Run(script);
            if (result == "OPEN") throw new IOException("源文件已在 Illustrator 中打开。请保存并关闭后重试。");
            if (result.StartsWith("ERROR|", StringComparison.Ordinal)) throw new IOException(result.Substring(6));
            return result;
        }

        string JsString(string value)
        {
            return json.Serialize(value).Replace("\u2028", "\\u2028").Replace("\u2029", "\\u2029");
        }

        string Run(string script)
        {
            dynamic illustrator = application;
            return Convert.ToString(illustrator.DoJavaScript(script, System.Reflection.Missing.Value, 1));
        }

        public void Dispose()
        {
            if (Marshal.IsComObject(application)) Marshal.ReleaseComObject(application);
        }
    }
}
