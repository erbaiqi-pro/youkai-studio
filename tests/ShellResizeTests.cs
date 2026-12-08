using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using Youkai;

class ShellResizeTests
{
    [StructLayout(LayoutKind.Sequential)] struct Rect { public int Left, Top, Right, Bottom; }
    [DllImport("user32.dll")] static extern bool GetClientRect(IntPtr window, out Rect rect);
    static object Field(object obj, string name) { return obj.GetType().GetField(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic).GetValue(obj); }
    static void Navigate(Shell shell, int page) { typeof(Shell).GetMethod("Navigate", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(shell, new object[] { page }); }
    static void Pump(int ms) { var clock = Stopwatch.StartNew(); do { Application.DoEvents(); Thread.Sleep(1); } while (clock.ElapsedMilliseconds < ms); }
    static void Check(bool ok, string message) { if (!ok) throw new Exception(message); Console.WriteLine("PASS: " + message); }
    static object Module(Shell shell, int page) { return ((Array)Field(shell, "modules")).GetValue(page); }
    static Size NativeSize(IntPtr window) { Rect rect; if (!GetClientRect(window, out rect)) throw new Exception("Embedded window disappeared"); return new Size(rect.Right - rect.Left, rect.Bottom - rect.Top); }
    [STAThread] static int Main(string[] args)
    {
        Application.EnableVisualStyles(); Application.SetCompatibleTextRenderingDefault(false);
        string output = Path.GetFullPath(args[0]), label = args[1]; bool baseline = label == "before";
        Directory.CreateDirectory(output);
        string data = Path.Combine(output, "resize-" + label + "-" + DateTime.Now.ToString("yyyyMMdd-HHmmss"));
        Environment.SetEnvironmentVariable("YOUKAI_DATA_ROOT", data);
        try
        {
            var results = new List<object>(); var workers = new List<Process>();
            using (var shell = new Shell(new string[0]))
            {
                shell.StartPosition = FormStartPosition.Manual; shell.Location = new Point(-24000, -24000); shell.ShowInTaskbar = false; shell.Show(); Pump(30);
                if (!baseline)
                {
                    var brand = (Button)Field(shell, "brand");
                    string opened = null;
                    typeof(Shell).GetField("openWebsite", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(shell, (Action<string>)(url => opened = url));
                    brand.PerformClick();
                    Check(opened == "https://erbaiqi.pages.dev/" && brand.Text == "YOUKAI" && brand.Image == null && brand.Cursor == Cursors.Hand, "Text brand activates the exact personal-site link");
                    using (var bitmap = new Bitmap(shell.Width, shell.Height)) { shell.DrawToBitmap(bitmap, shell.ClientRectangle); bitmap.Save(Path.Combine(output, "YOUKAI_纯文字标题.png")); }
                }
                foreach (int page in new[] { 3, 2, 4 })
                {
                    Navigate(shell, page); var module = Module(shell, page); var wait = Stopwatch.StartNew();
                    while (!(bool)Field(module, "Ready") && wait.ElapsedMilliseconds < 30000) Pump(10);
                    Check((bool)Field(module, "Ready"), "Embedded page " + page + " loads");
                    workers.Add((Process)Field(module, "Process"));
                    var canvas = (Panel)Field(module, "Canvas"); IntPtr window = (IntPtr)Field(module, "Window");
                    Pump(280);
                    var latencies = new List<double>(); var hostTimes = new List<double>();
                    for (int step = 0; step < 18; step++)
                    {
                        Pump(17); var timer = Stopwatch.StartNew();
                        shell.ClientSize = new Size(1480 + (step % 2) * 120, 940 + (step % 2) * 80);
                        hostTimes.Add(timer.Elapsed.TotalMilliseconds);
                        Size expected = canvas.ClientSize;
                        while (NativeSize(window) != expected && timer.ElapsedMilliseconds < 1500) Pump(1);
                        Check(NativeSize(window) == expected, "Page " + page + " resize " + step + " reaches exact canvas size");
                        latencies.Add(timer.Elapsed.TotalMilliseconds);
                    }
                    var sorted = latencies.OrderBy(n => n).ToArray();
                    double median = sorted[sorted.Length / 2], p95 = sorted[(int)((sorted.Length - 1) * .95)];
                    results.Add(new { page, medianMs = median, p95Ms = p95, maxMs = sorted.Last(), hostMaxMs = hostTimes.Max(), samples = latencies });
                    Console.WriteLine("TIMING: page=" + page + " median=" + median.ToString("F2") + "ms p95=" + p95.ToString("F2") + "ms");
                    if (!baseline) Check(median < 100 && p95 < 160, "Page " + page + " follows resizing without the old 250 ms polling delay");
                    // Moving a window without resizing must preserve child geometry.
                    Size prior = canvas.ClientSize; shell.Location = new Point(shell.Left + 10, shell.Top + 10); Pump(35);
                    Check(canvas.ClientSize == prior && NativeSize(window) == prior, "Moving the host does not reflow page " + page);
                }
                // Switching pages after a resize must catch hidden pages up before interaction.
                Navigate(shell, 1); shell.ClientSize = new Size(1280, 800); Pump(35);
                foreach (int page in new[] { 3, 4, 2 })
                {
                    Navigate(shell, page); var module = Module(shell, page); var canvas = (Panel)Field(module, "Canvas"); var timer = Stopwatch.StartNew();
                    while (NativeSize((IntPtr)Field(module, "Window")) != canvas.ClientSize && timer.ElapsedMilliseconds < 1500) Pump(1);
                    Check(NativeSize((IntPtr)Field(module, "Window")) == canvas.ClientSize, "Page " + page + " catches up when shown at compact size");
                }
                shell.Close(); Pump(100);
            }
            foreach (var worker in workers) { Check(worker.WaitForExit(10000), "Embedded worker exits with its host"); worker.Dispose(); }
            File.WriteAllText(Path.Combine(output, "resize-" + label + ".json"), new JavaScriptSerializer().Serialize(results));
            Console.WriteLine("SUCCESS: " + label + " resizing verification."); return 0;
        }
        catch (Exception ex) { Console.WriteLine(ex); return 1; }
    }
}
