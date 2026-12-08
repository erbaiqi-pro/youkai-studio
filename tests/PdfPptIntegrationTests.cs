using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using System.Xml;
using Youkai;

class PdfPptIntegrationTests
{
    static List<string> checks=new List<string>();
    static object Field(object value,string name){return value.GetType().GetField(name,BindingFlags.Instance|BindingFlags.NonPublic).GetValue(value);}
    static object Call(object value,string name,params object[] args){return value.GetType().GetMethod(name,BindingFlags.Instance|BindingFlags.NonPublic).Invoke(value,args);}
    static void Check(bool value,string name){if(!value)throw new Exception(name);checks.Add(name);}
    static void Wait(PdfImagePpt.MainWindow page)
    {
        Stopwatch elapsed=Stopwatch.StartNew();
        while(page.IsBusy){Application.DoEvents();Thread.Sleep(20);if(elapsed.Elapsed.TotalSeconds>120)throw new TimeoutException("Conversion did not complete");}
        Application.DoEvents();
    }
    [STAThread] static int Main(string[] args)
    {
        string output=args[0];Directory.CreateDirectory(output);
        try
        {
            Application.EnableVisualStyles();Application.SetCompatibleTextRenderingDefault(false);
            Application.ThreadException+=delegate(object sender,ThreadExceptionEventArgs ev){File.WriteAllText(Path.Combine(output,"ui-thread-error.txt"),ev.Exception.ToString());};
            Shell shell=new Shell(new string[0]);
            {
                shell.Opacity=0;shell.ShowInTaskbar=false;shell.Show();Application.DoEvents();Call(shell,"Navigate",5);Application.DoEvents();
                PdfImagePpt.MainWindow page=(PdfImagePpt.MainWindow)Field(shell,"pdfPpt");
                Check(page!=null&&!page.TopLevel&&page.Parent!=null,"PDF converter is embedded in YOUKAI");
                CheckBox custom=(CheckBox)Field(page,"customImageSize"),keepAspect=(CheckBox)Field(page,"keepImageAspect");
                NumericUpDown width=(NumericUpDown)Field(page,"imageWidth"),height=(NumericUpDown)Field(page,"imageHeight");
                Check(!custom.Checked&&!width.Enabled&&!height.Enabled&&!keepAspect.Enabled,"Default mode automatically fits images and disables custom dimensions");
                string[] inputs={Path.Combine(args[1],"TVB-江湖 PPT首页.pdf"),Path.Combine(args[1],"TVB江湖-凤栖梧-效果图-1020-2.pdf")};
                Call(page,"AddPaths",new object[]{inputs});
                ListView files=(ListView)Field(page,"files");Check(files.Items.Count==2&&files.Items[1].SubItems[2].Text=="24","PDF files are loaded with page counts");
                string pptx=Path.Combine(output,"YOUKAI集成测试_25页.pptx");((TextBox)Field(page,"output")).Text=pptx;
                SynchronizationContext.SetSynchronizationContext(new WindowsFormsSynchronizationContext());
                Call(page,"Start",null,EventArgs.Empty);Check(page.IsBusy,"Conversion starts asynchronously");
                Check(!((Button)Field(page,"convert")).Enabled&&((Button)Field(page,"cancel")).Enabled,"Busy controls prevent duplicate conversion and allow cancellation");
                Call(shell,"Navigate",0);Call(shell,"Navigate",1);Application.DoEvents();Call(shell,"Navigate",5);Application.DoEvents();
                Check(object.ReferenceEquals(page,Field(shell,"pdfPpt"))&&files.Items.Count==2,"Navigating to other tools retains the conversion page and input list");
                Wait(page);
                File.WriteAllText(Path.Combine(output,"completed-state.json"),new JavaScriptSerializer().Serialize(new{exists=File.Exists(pptx),status=page.StatusText,busy=page.IsBusy,path=pptx}));
                Check(File.Exists(pptx)&&page.StatusText.StartsWith("完成"),"The actual YOUKAI page completes the 25-slide conversion: "+page.StatusText+"; exists="+File.Exists(pptx));
                using(ZipArchive zip=ZipFile.OpenRead(pptx))
                {
                    var slides=zip.Entries.Where(e=>e.FullName.StartsWith("ppt/slides/slide")&&e.FullName.EndsWith(".xml")).ToArray();
                    Check(slides.Length==25,"Output has exactly 25 slides");
                    bool allPictures=true;
                    foreach(var slide in slides)
                    {
                        XmlDocument document=new XmlDocument();using(Stream stream=slide.Open())document.Load(stream);
                        XmlNamespaceManager ns=new XmlNamespaceManager(document.NameTable);ns.AddNamespace("p","http://schemas.openxmlformats.org/presentationml/2006/main");ns.AddNamespace("a","http://schemas.openxmlformats.org/drawingml/2006/main");
                        allPictures&=document.SelectNodes("//p:pic",ns).Count==1&&document.SelectNodes("//a:t",ns).Count==0;
                    }
                    Check(allPictures,"Every slide contains one embedded picture and no editable text");
                }
                Check(((Button)Field(page,"openFolder")).Enabled,"Completed output folder action is available");
                using(Bitmap screenshot=new Bitmap(shell.Width,shell.Height)){shell.DrawToBitmap(screenshot,new Rectangle(Point.Empty,shell.Size));screenshot.Save(Path.Combine(output,"YOUKAI_PDF转PPT_完成.png"));}
                custom.Checked=true;width.Value=15M;height.Value=10.67M;
                ((ComboBox)Field(page,"aspect")).SelectedIndex=1;
                Check(width.Enabled&&height.Enabled&&keepAspect.Enabled,"Custom dimensions can be edited before conversion");
                PdfImagePpt.ConversionOptions options=(PdfImagePpt.ConversionOptions)Call(page,"Options");
                Check(options.CustomImageSize&&!options.KeepImageAspect&&options.ImageWidthCm==15&&options.ImageHeightCm==10.67,"UI values reach the conversion options without unit changes");
                string customPptx=Path.Combine(output,"YOUKAI_15x10.67cm_25页.pptx");((TextBox)Field(page,"output")).Text=customPptx;
                SynchronizationContext.SetSynchronizationContext(new WindowsFormsSynchronizationContext());
                Call(page,"Start",null,EventArgs.Empty);
                Check(page.IsBusy&&!custom.Enabled&&!width.Enabled&&!height.Enabled&&!keepAspect.Enabled,"All image size controls are disabled during conversion");
                Call(shell,"Navigate",0);Application.DoEvents();Call(shell,"Navigate",5);Application.DoEvents();
                Check(custom.Checked&&width.Value==15M&&height.Value==10.67M,"Navigation retains the image size settings");
                Wait(page);
                Check(File.Exists(customPptx)&&page.StatusText.StartsWith("完成"),"Custom-sized conversion completes from the real UI");
                using(ZipArchive zip=ZipFile.OpenRead(customPptx))
                {
                    var slides=zip.Entries.Where(e=>e.FullName.StartsWith("ppt/slides/slide")&&e.FullName.EndsWith(".xml")).ToArray();
                    Check(slides.Length==25,"Custom output retains all 25 slides");
                    bool allCentered=true;
                    foreach(var slide in slides)
                    {
                        XmlDocument document=new XmlDocument();using(Stream stream=slide.Open())document.Load(stream);
                        XmlNamespaceManager ns=new XmlNamespaceManager(document.NameTable);ns.AddNamespace("p","http://schemas.openxmlformats.org/presentationml/2006/main");ns.AddNamespace("a","http://schemas.openxmlformats.org/drawingml/2006/main");
                        XmlNode transform=document.SelectSingleNode("//p:pic/p:spPr/a:xfrm",ns);
                        XmlNode size=transform.SelectSingleNode("a:ext",ns),position=transform.SelectSingleNode("a:off",ns);
                        allCentered&=size.Attributes["cx"].Value=="5400000"&&size.Attributes["cy"].Value=="3841200"&&position.Attributes["x"].Value=="3396000"&&position.Attributes["y"].Value=="1508400";
                        allCentered&=document.SelectNodes("//p:pic",ns).Count==1&&document.SelectNodes("//a:t",ns).Count==0;
                    }
                    Check(allCentered,"Every image is exactly 15 x 10.67 cm and centered horizontally and vertically");
                }
                Check(custom.Enabled&&width.Enabled&&height.Enabled&&keepAspect.Enabled,"Image size controls recover after completion");
                ((ComboBox)Field(page,"crop")).SelectedIndex=2;
                foreach(int windowWidth in new int[]{1480,1280})
                {
                    shell.Size=new Size(windowWidth,windowWidth==1480?940:800);Application.DoEvents();
                    using(Bitmap screenshot=new Bitmap(shell.Width,shell.Height)){shell.DrawToBitmap(screenshot,new Rectangle(Point.Empty,shell.Size));screenshot.Save(Path.Combine(output,"YOUKAI_图片尺寸_"+windowWidth+".png"));}
                }
                ((ComboBox)Field(page,"crop")).SelectedIndex=0;
                string cancelled=Path.Combine(output,"不应生成_已取消.pptx");((TextBox)Field(page,"output")).Text=cancelled;
                SynchronizationContext.SetSynchronizationContext(new WindowsFormsSynchronizationContext());
                Call(page,"Start",null,EventArgs.Empty);((Button)Field(page,"cancel")).PerformClick();Wait(page);
                Check(!File.Exists(cancelled)&&page.StatusText.StartsWith("已取消"),"Cancelling leaves no incomplete PPTX: "+page.StatusText+"; exists="+File.Exists(cancelled));
                Check(custom.Enabled&&width.Enabled&&height.Enabled&&keepAspect.Enabled,"Image size controls recover after cancellation");
                custom.Checked=false;
                Check(!width.Enabled&&!height.Enabled&&!keepAspect.Enabled&&!((PdfImagePpt.ConversionOptions)Call(page,"Options")).CustomImageSize,"Switching back to automatic mode ignores the custom dimensions");
                shell.Close();
            }
            File.WriteAllText(Path.Combine(output,"integration-test.json"),new JavaScriptSerializer().Serialize(new{ok=true,checks=checks}),new UTF8Encoding(false));
            return 0;
        }
        catch(Exception error){File.WriteAllText(Path.Combine(output,"integration-test-error.txt"),error.ToString()+"\nChecks: "+String.Join(" | ",checks),new UTF8Encoding(false));return 1;}
    }
}
