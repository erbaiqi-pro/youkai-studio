using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Xml;

namespace PdfImagePpt
{
    internal static class NativePdf
    {
        [DllImport("pdfium.dll", CallingConvention=CallingConvention.Cdecl)] internal static extern void FPDF_InitLibrary();
        [DllImport("pdfium.dll", CallingConvention=CallingConvention.Cdecl)] internal static extern void FPDF_DestroyLibrary();
        [DllImport("pdfium.dll", CallingConvention=CallingConvention.Cdecl)] internal static extern IntPtr FPDF_LoadMemDocument64(IntPtr data, UIntPtr length, IntPtr password);
        [DllImport("pdfium.dll", CallingConvention=CallingConvention.Cdecl)] internal static extern uint FPDF_GetLastError();
        [DllImport("pdfium.dll", CallingConvention=CallingConvention.Cdecl)] internal static extern int FPDF_GetPageCount(IntPtr document);
        [DllImport("pdfium.dll", CallingConvention=CallingConvention.Cdecl)] internal static extern IntPtr FPDF_LoadPage(IntPtr document, int index);
        [DllImport("pdfium.dll", CallingConvention=CallingConvention.Cdecl)] internal static extern void FPDF_ClosePage(IntPtr page);
        [DllImport("pdfium.dll", CallingConvention=CallingConvention.Cdecl)] internal static extern void FPDF_CloseDocument(IntPtr document);
        [DllImport("pdfium.dll", CallingConvention=CallingConvention.Cdecl)] internal static extern float FPDF_GetPageWidthF(IntPtr page);
        [DllImport("pdfium.dll", CallingConvention=CallingConvention.Cdecl)] internal static extern float FPDF_GetPageHeightF(IntPtr page);
        [DllImport("pdfium.dll", CallingConvention=CallingConvention.Cdecl)] internal static extern int FPDFPage_GetTrimBox(IntPtr page, out float l, out float b, out float r, out float t);
        [DllImport("pdfium.dll", CallingConvention=CallingConvention.Cdecl)] internal static extern int FPDF_PageToDevice(IntPtr page, int x, int y, int w, int h, int rotation, double px, double py, out int dx, out int dy);
        [DllImport("pdfium.dll", CallingConvention=CallingConvention.Cdecl)] internal static extern IntPtr FPDFBitmap_Create(int w, int h, int alpha);
        [DllImport("pdfium.dll", CallingConvention=CallingConvention.Cdecl)] internal static extern void FPDFBitmap_FillRect(IntPtr bitmap, int l, int t, int w, int h, uint color);
        [DllImport("pdfium.dll", CallingConvention=CallingConvention.Cdecl)] internal static extern void FPDF_RenderPageBitmap(IntPtr bitmap, IntPtr page, int x, int y, int w, int h, int rotation, int flags);
        [DllImport("pdfium.dll", CallingConvention=CallingConvention.Cdecl)] internal static extern IntPtr FPDFBitmap_GetBuffer(IntPtr bitmap);
        [DllImport("pdfium.dll", CallingConvention=CallingConvention.Cdecl)] internal static extern int FPDFBitmap_GetStride(IntPtr bitmap);
        [DllImport("pdfium.dll", CallingConvention=CallingConvention.Cdecl)] internal static extern void FPDFBitmap_Destroy(IntPtr bitmap);
    }

    public sealed class PdfFile : IDisposable
    {
        private GCHandle pinned;
        internal IntPtr Handle;
        public readonly string Path;
        public int Count { get { return NativePdf.FPDF_GetPageCount(Handle); } }
        public PdfFile(string path)
        {
            Path = System.IO.Path.GetFullPath(path);
            byte[] bytes = File.ReadAllBytes(Path);
            pinned = GCHandle.Alloc(bytes, GCHandleType.Pinned);
            Handle = NativePdf.FPDF_LoadMemDocument64(pinned.AddrOfPinnedObject(), new UIntPtr((ulong)bytes.LongLength), IntPtr.Zero);
            if (Handle == IntPtr.Zero)
            {
                uint error = NativePdf.FPDF_GetLastError();
                pinned.Free();
                throw new InvalidOperationException(error == 4 ? "PDF 需要密码，请先解密后再转换：" + System.IO.Path.GetFileName(path) : "无法打开 PDF（错误 " + error + "）：" + System.IO.Path.GetFileName(path));
            }
            if (Count <= 0) { Dispose(); throw new InvalidOperationException("PDF 没有可转换的页面。"); }
        }
        public IntPtr OpenPage(int index)
        {
            IntPtr page = NativePdf.FPDF_LoadPage(Handle, index);
            if (page == IntPtr.Zero) throw new InvalidOperationException("第 " + (index + 1) + " 页无法读取。");
            return page;
        }
        public void Dispose()
        {
            if (Handle != IntPtr.Zero) { NativePdf.FPDF_CloseDocument(Handle); Handle = IntPtr.Zero; }
            if (pinned.IsAllocated) pinned.Free();
        }
    }

    public sealed class ConversionOptions
    {
        public int Dpi = 300;
        public string Crop = "trim";
        public string Aspect = "original";
        public double TopMm, BottomMm, LeftMm, RightMm;
        public bool CustomImageSize, KeepImageAspect;
        public double ImageWidthCm = 15, ImageHeightCm = 10.67;
    }
    internal sealed class PagePlan
    {
        internal int FullWidth, FullHeight, Left, Top, Width, Height;
        internal bool HasTrim;
    }
    public sealed class ConversionResult
    {
        public int Slides, UntrimmedPages;
        public string Output;
        public long Bytes;
    }
    internal sealed class PicturePlacement
    {
        internal long X, Y, Width, Height;
    }
    public static class Converter
    {
        internal static PagePlan Plan(IntPtr page, ConversionOptions options, int dpi)
        {
            double pointsW = NativePdf.FPDF_GetPageWidthF(page), pointsH = NativePdf.FPDF_GetPageHeightF(page);
            if (pointsW <= 0 || pointsH <= 0 || double.IsNaN(pointsW) || double.IsNaN(pointsH)) throw new InvalidOperationException("页面尺寸无效。");
            double scale = dpi / 72.0;
            double fullW = Math.Ceiling(pointsW * scale), fullH = Math.Ceiling(pointsH * scale);
            double limit = Math.Min(1.0, Math.Min(12000.0 / Math.Max(fullW, fullH), Math.Sqrt(60000000.0 / (fullW * fullH))));
            int w = Math.Max(1, (int)Math.Floor(fullW * limit)), h = Math.Max(1, (int)Math.Floor(fullH * limit));
            int l = 0, t = 0, r = w, b = h;
            bool trim = false;
            if (options.Crop == "trim")
            {
                float x0, y0, x1, y1;
                if (NativePdf.FPDFPage_GetTrimBox(page, out x0, out y0, out x1, out y1) != 0 && x1 > x0 && y1 > y0)
                {
                    int minX = int.MaxValue, minY = int.MaxValue, maxX = int.MinValue, maxY = int.MinValue;
                    foreach (double x in new double[] {x0, x1}) foreach (double y in new double[] {y0, y1})
                    {
                        int dx, dy;
                        if (NativePdf.FPDF_PageToDevice(page, 0, 0, w, h, 0, x, y, out dx, out dy) == 0) throw new InvalidOperationException("无法计算成品边界。");
                        minX = Math.Min(minX, dx); maxX = Math.Max(maxX, dx); minY = Math.Min(minY, dy); maxY = Math.Max(maxY, dy);
                    }
                    l = Math.Max(0, minX); t = Math.Max(0, minY); r = Math.Min(w, maxX); b = Math.Min(h, maxY);
                    trim = true;
                }
            }
            else if (options.Crop == "manual")
            {
                l = (int)Math.Round(options.LeftMm / 25.4 * 72 * w / pointsW);
                r = w - (int)Math.Round(options.RightMm / 25.4 * 72 * w / pointsW);
                t = (int)Math.Round(options.TopMm / 25.4 * 72 * h / pointsH);
                b = h - (int)Math.Round(options.BottomMm / 25.4 * 72 * h / pointsH);
            }
            if (l < 0 || t < 0 || r > w || b > h || r-l < 2 || b-t < 2) throw new InvalidOperationException("裁切范围超过页面大小，请减少裁切毫米数。");
            return new PagePlan { FullWidth=w, FullHeight=h, Left=l, Top=t, Width=r-l, Height=b-t, HasTrim=trim };
        }
        internal static byte[] Render(IntPtr page, PagePlan plan)
        {
            IntPtr bitmap = NativePdf.FPDFBitmap_Create(plan.Width, plan.Height, 1);
            if (bitmap == IntPtr.Zero) throw new InvalidOperationException("无法分配页面图像内存，请降低清晰度。");
            try
            {
                NativePdf.FPDFBitmap_FillRect(bitmap, 0, 0, plan.Width, plan.Height, 0xffffffff);
                NativePdf.FPDF_RenderPageBitmap(bitmap, page, -plan.Left, -plan.Top, plan.FullWidth, plan.FullHeight, 0, 1);
                using (Bitmap image = new Bitmap(plan.Width, plan.Height, NativePdf.FPDFBitmap_GetStride(bitmap), PixelFormat.Format32bppArgb, NativePdf.FPDFBitmap_GetBuffer(bitmap)))
                using (MemoryStream stream = new MemoryStream())
                {
                    image.Save(stream, ImageFormat.Png);
                    return stream.ToArray();
                }
            }
            finally { NativePdf.FPDFBitmap_Destroy(bitmap); }
        }
        public static Bitmap Preview(string path, ConversionOptions options)
        {
            using (PdfFile file = new PdfFile(path))
            {
                IntPtr page = file.OpenPage(0);
                try
                {
                    byte[] png = Render(page, Plan(page, options, 120));
                    using (MemoryStream stream = new MemoryStream(png)) using (Bitmap image = new Bitmap(stream)) return new Bitmap(image);
                }
                finally { NativePdf.FPDF_ClosePage(page); }
            }
        }
        public static Bitmap PreviewSlide(IList<string> inputs, string previewPath, ConversionOptions options)
        {
            ValidateOptions(options);
            int total; List<int> counts; long cx,cy;
            PrepareSlides(inputs,options,CancellationToken.None,out counts,out total,out cx,out cy);
            using (PdfFile file=new PdfFile(previewPath))
            {
                IntPtr page=file.OpenPage(0);
                try
                {
                    PagePlan exportPlan=Plan(page,options,options.Dpi);
                    PicturePlacement placement=PptxPackage.GetPlacement(cx,cy,exportPlan.Width,exportPlan.Height,options);
                    byte[] png=Render(page,Plan(page,options,120));
                    double scale=Math.Min(1400.0/cx,1000.0/cy);
                    Bitmap canvas=new Bitmap(Math.Max(1,(int)Math.Round(cx*scale)),Math.Max(1,(int)Math.Round(cy*scale)));
                    try
                    {
                        using (MemoryStream stream=new MemoryStream(png))
                        using (Bitmap image=new Bitmap(stream))
                        using (Graphics graphics=Graphics.FromImage(canvas))
                        {
                            graphics.Clear(Color.White);
                            graphics.InterpolationMode=System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
                            graphics.DrawImage(image,new RectangleF((float)(placement.X*scale),(float)(placement.Y*scale),(float)(placement.Width*scale),(float)(placement.Height*scale)));
                        }
                        return canvas;
                    }
                    catch { canvas.Dispose(); throw; }
                }
                finally { NativePdf.FPDF_ClosePage(page); }
            }
        }
        private static void ValidateOptions(ConversionOptions options)
        {
            if (options.Dpi < 72 || options.Dpi > 600) throw new InvalidOperationException("清晰度应在 72 到 600 DPI 之间。");
            if (options.Crop!="trim" && options.Crop!="none" && options.Crop!="manual") throw new InvalidOperationException("页面裁切设置无效。");
            if (options.Aspect!="original" && options.Aspect!="16:9" && options.Aspect!="4:3") throw new InvalidOperationException("PPT 比例设置无效。");
            if (options.CustomImageSize && (!ValidImageDimension(options.ImageWidthCm) || !ValidImageDimension(options.ImageHeightCm)))
                throw new InvalidOperationException("图片宽度和高度应在 0.01 到 127 厘米之间。");
        }
        private static bool ValidImageDimension(double value) { return !double.IsNaN(value) && !double.IsInfinity(value) && value>=0.01 && value<=127; }
        private static void PrepareSlides(IList<string> inputs,ConversionOptions options,CancellationToken cancel,out List<int> counts,out int total,out long cx,out long cy)
        {
            if (inputs.Count == 0) throw new InvalidOperationException("请先添加 PDF。");
            total=0; int mainCount=0;
            double aspect=16.0/9;
            counts=new List<int>();
            foreach (string source in inputs)
            {
                cancel.ThrowIfCancellationRequested();
                using (PdfFile file = new PdfFile(source))
                {
                    counts.Add(file.Count); total += file.Count;
                    if (file.Count > mainCount)
                    {
                        mainCount = file.Count;
                        IntPtr page = file.OpenPage(0);
                        try { PagePlan plan=Plan(page,options,options.Dpi); aspect=plan.Width/(double)plan.Height; }
                        finally { NativePdf.FPDF_ClosePage(page); }
                    }
                }
            }
            if (options.Aspect == "16:9") aspect=16.0/9;
            else if (options.Aspect == "4:3") aspect=4.0/3;
            double sw=13.3333333333, sh=sw/aspect;
            if (sh > 50) { sh=50; sw=sh*aspect; }
            if (sh < 1 || sw < 1) throw new InvalidOperationException("页面比例过于狭长，建议改用 16:9 画布。");
            cx=(long)Math.Round(sw*914400); cy=(long)Math.Round(sh*914400);
            if (options.CustomImageSize && (Math.Round(options.ImageWidthCm*360000)>cx || Math.Round(options.ImageHeightCm*360000)>cy))
                throw new InvalidOperationException(string.Format(CultureInfo.CurrentCulture,"图片尺寸超过当前 PPT 画布（宽 {0:0.##} × 高 {1:0.##} 厘米），请减小图片尺寸或调整 PPT 比例。",cx/360000.0,cy/360000.0));
        }
        public static ConversionResult Convert(IList<string> inputs, string output, ConversionOptions options, Action<int,int,string> progress, CancellationToken cancel)
        {
            if (inputs.Count == 0) throw new InvalidOperationException("请先添加 PDF。");
            ValidateOptions(options);
            output = Path.GetFullPath(output);
            if (!output.EndsWith(".pptx", StringComparison.OrdinalIgnoreCase)) throw new InvalidOperationException("输出文件应使用 .pptx 扩展名。");
            if (File.Exists(output)) throw new IOException("输出文件已存在，请选择新的文件名。");
            int total; List<int> counts; long cx,cy;
            PrepareSlides(inputs,options,cancel,out counts,out total,out cx,out cy);
            string directory=Path.GetDirectoryName(output);
            Directory.CreateDirectory(directory);
            string temporary=Path.Combine(directory,".pdf-image-ppt-"+Guid.NewGuid().ToString("N")+".tmp");
            int completed=0, missing=0;
            try
            {
                using (FileStream stream=new FileStream(temporary,FileMode.CreateNew,FileAccess.ReadWrite,FileShare.None))
                using (ZipArchive zip=new ZipArchive(stream,ZipArchiveMode.Create,false))
                {
                    PptxPackage.WriteBase(zip,total,cx,cy);
                    for (int f=0; f<inputs.Count; f++) using (PdfFile file=new PdfFile(inputs[f]))
                    {
                        if (file.Count != counts[f]) throw new IOException("转换过程中 PDF 页数发生变化，请重新添加文件。");
                        for (int p=0;p<file.Count;p++)
                        {
                            cancel.ThrowIfCancellationRequested();
                            IntPtr page=file.OpenPage(p);
                            try
                            {
                                PagePlan plan=Plan(page,options,options.Dpi);
                                if (options.Crop=="trim" && !plan.HasTrim) missing++;
                                byte[] image=Render(page,plan);
                                PptxPackage.WriteSlide(zip,completed+1,cx,cy,plan.Width,plan.Height,image,options);
                            }
                            finally { NativePdf.FPDF_ClosePage(page); }
                            completed++;
                            if (progress!=null) progress(completed,total,Path.GetFileName(file.Path));
                        }
                    }
                }
                cancel.ThrowIfCancellationRequested();
                File.Move(temporary,output);
                return new ConversionResult { Slides=completed, UntrimmedPages=missing, Output=output, Bytes=new FileInfo(output).Length };
            }
            finally { if (File.Exists(temporary)) File.Delete(temporary); }
        }
    }

    internal static class PptxPackage
    {
        private const string A="http://schemas.openxmlformats.org/drawingml/2006/main";
        private const string P="http://schemas.openxmlformats.org/presentationml/2006/main";
        private const string R="http://schemas.openxmlformats.org/officeDocument/2006/relationships";
        private const string RelNs="http://schemas.openxmlformats.org/package/2006/relationships";
        private static string Esc(string s) { return System.Security.SecurityElement.Escape(s); }
        private static string Root(string name) { return "<p:"+name+" xmlns:a=\""+A+"\" xmlns:r=\""+R+"\" xmlns:p=\""+P+"\">"; }
        private const string EmptyTree="<p:nvGrpSpPr><p:cNvPr id=\"1\" name=\"\"/><p:cNvGrpSpPr/><p:nvPr/></p:nvGrpSpPr><p:grpSpPr><a:xfrm><a:off x=\"0\" y=\"0\"/><a:ext cx=\"0\" cy=\"0\"/><a:chOff x=\"0\" y=\"0\"/><a:chExt cx=\"0\" cy=\"0\"/></a:xfrm></p:grpSpPr>";
        private static void Xml(ZipArchive z,string name,string text)
        {
            using (Stream s=z.CreateEntry(name,CompressionLevel.Optimal).Open())
            using (StreamWriter w=new StreamWriter(s,new UTF8Encoding(false))) w.Write("<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>"+text);
        }
        private static string Rel(string id,string type,string target) { return "<Relationship Id=\""+id+"\" Type=\""+R+"/"+type+"\" Target=\""+target+"\"/>"; }
        private static string Rels(string body) { return "<Relationships xmlns=\""+RelNs+"\">"+body+"</Relationships>"; }
        internal static void WriteBase(ZipArchive z,int total,long cx,long cy)
        {
            StringBuilder types=new StringBuilder("<Types xmlns=\"http://schemas.openxmlformats.org/package/2006/content-types\"><Default Extension=\"rels\" ContentType=\"application/vnd.openxmlformats-package.relationships+xml\"/><Default Extension=\"xml\" ContentType=\"application/xml\"/><Default Extension=\"png\" ContentType=\"image/png\"/>");
            string[,] parts={ {"/ppt/presentation.xml","application/vnd.openxmlformats-officedocument.presentationml.presentation.main+xml"}, {"/ppt/slideMasters/slideMaster1.xml","application/vnd.openxmlformats-officedocument.presentationml.slideMaster+xml"}, {"/ppt/slideLayouts/slideLayout1.xml","application/vnd.openxmlformats-officedocument.presentationml.slideLayout+xml"}, {"/ppt/theme/theme1.xml","application/vnd.openxmlformats-officedocument.theme+xml"}, {"/docProps/core.xml","application/vnd.openxmlformats-package.core-properties+xml"}, {"/docProps/app.xml","application/vnd.openxmlformats-officedocument.extended-properties+xml"} };
            for(int i=0;i<parts.GetLength(0);i++) types.Append("<Override PartName=\""+parts[i,0]+"\" ContentType=\""+parts[i,1]+"\"/>");
            for(int i=1;i<=total;i++) types.Append("<Override PartName=\"/ppt/slides/slide"+i+".xml\" ContentType=\"application/vnd.openxmlformats-officedocument.presentationml.slide+xml\"/>");
            Xml(z,"[Content_Types].xml",types+"</Types>");
            Xml(z,"_rels/.rels",Rels(Rel("rId1","officeDocument","ppt/presentation.xml")+"<Relationship Id=\"rId2\" Type=\"http://schemas.openxmlformats.org/package/2006/relationships/metadata/core-properties\" Target=\"docProps/core.xml\"/>"+Rel("rId3","extended-properties","docProps/app.xml")));
            Xml(z,"docProps/core.xml","<cp:coreProperties xmlns:cp=\"http://schemas.openxmlformats.org/package/2006/metadata/core-properties\" xmlns:dc=\"http://purl.org/dc/elements/1.1/\"><dc:title>PDF 图片演示文稿</dc:title><dc:creator>PDF 转图片 PPT</dc:creator></cp:coreProperties>");
            Xml(z,"docProps/app.xml","<Properties xmlns=\"http://schemas.openxmlformats.org/officeDocument/2006/extended-properties\" xmlns:vt=\"http://schemas.openxmlformats.org/officeDocument/2006/docPropsVTypes\"><Application>PDF 转图片 PPT</Application><PresentationFormat>Custom</PresentationFormat><Slides>"+total+"</Slides><AppVersion>1.0</AppVersion></Properties>");
            StringBuilder ids=new StringBuilder(), relationships=new StringBuilder(Rel("rId1","slideMaster","slideMasters/slideMaster1.xml"));
            for(int i=1;i<=total;i++) { ids.Append("<p:sldId id=\""+(255+i)+"\" r:id=\"rId"+(i+1)+"\"/>"); relationships.Append(Rel("rId"+(i+1),"slide","slides/slide"+i+".xml")); }
            Xml(z,"ppt/presentation.xml",Root("presentation")+"<p:sldMasterIdLst><p:sldMasterId id=\"2147483648\" r:id=\"rId1\"/></p:sldMasterIdLst><p:sldIdLst>"+ids+"</p:sldIdLst><p:sldSz cx=\""+cx+"\" cy=\""+cy+"\" type=\"custom\"/><p:notesSz cx=\"6858000\" cy=\"9144000\"/></p:presentation>");
            Xml(z,"ppt/_rels/presentation.xml.rels",Rels(relationships.ToString()));
            string colors="<p:clrMap accent1=\"accent1\" accent2=\"accent2\" accent3=\"accent3\" accent4=\"accent4\" accent5=\"accent5\" accent6=\"accent6\" bg1=\"lt1\" bg2=\"lt2\" folHlink=\"folHlink\" hlink=\"hlink\" tx1=\"dk1\" tx2=\"dk2\"/>";
            Xml(z,"ppt/slideMasters/slideMaster1.xml",Root("sldMaster")+"<p:cSld><p:bg><p:bgPr><a:solidFill><a:srgbClr val=\"FFFFFF\"/></a:solidFill><a:effectLst/></p:bgPr></p:bg><p:spTree>"+EmptyTree+"</p:spTree></p:cSld>"+colors+"<p:sldLayoutIdLst><p:sldLayoutId id=\"2147483649\" r:id=\"rId1\"/></p:sldLayoutIdLst><p:txStyles><p:titleStyle/><p:bodyStyle/><p:otherStyle/></p:txStyles></p:sldMaster>");
            Xml(z,"ppt/slideMasters/_rels/slideMaster1.xml.rels",Rels(Rel("rId1","slideLayout","../slideLayouts/slideLayout1.xml")+Rel("rId2","theme","../theme/theme1.xml")));
            Xml(z,"ppt/slideLayouts/slideLayout1.xml",Root("sldLayout").Replace(">"," type=\"blank\" preserve=\"1\">")+"<p:cSld name=\"Blank\"><p:spTree>"+EmptyTree+"</p:spTree></p:cSld><p:clrMapOvr><a:masterClrMapping/></p:clrMapOvr></p:sldLayout>");
            Xml(z,"ppt/slideLayouts/_rels/slideLayout1.xml.rels",Rels(Rel("rId1","slideMaster","../slideMasters/slideMaster1.xml")));
            Xml(z,"ppt/theme/theme1.xml",Theme());
        }
        internal static PicturePlacement GetPlacement(long cx,long cy,int width,int height,ConversionOptions options)
        {
            long iw=options.CustomImageSize?(long)Math.Round(options.ImageWidthCm*360000):cx;
            long ih=options.CustomImageSize?(long)Math.Round(options.ImageHeightCm*360000):cy;
            if (!options.CustomImageSize || options.KeepImageAspect)
            {
                double factor=Math.Min(iw/(double)width,ih/(double)height);
                iw=(long)Math.Round(width*factor); ih=(long)Math.Round(height*factor);
            }
            return new PicturePlacement { X=(cx-iw)/2, Y=(cy-ih)/2, Width=iw, Height=ih };
        }
        internal static void WriteSlide(ZipArchive z,int index,long cx,long cy,int width,int height,byte[] png,ConversionOptions options)
        {
            PicturePlacement placement=GetPlacement(cx,cy,width,height,options);
            long iw=placement.Width,ih=placement.Height,x=placement.X,y=placement.Y;
            string lockAspect=!options.CustomImageSize||options.KeepImageAspect?"1":"0";
            string pic="<p:pic><p:nvPicPr><p:cNvPr id=\"2\" name=\"Page "+index+"\"/><p:cNvPicPr><a:picLocks noChangeAspect=\""+lockAspect+"\"/></p:cNvPicPr><p:nvPr/></p:nvPicPr><p:blipFill><a:blip r:embed=\"rId2\"/><a:stretch><a:fillRect/></a:stretch></p:blipFill><p:spPr><a:xfrm><a:off x=\""+x+"\" y=\""+y+"\"/><a:ext cx=\""+iw+"\" cy=\""+ih+"\"/></a:xfrm><a:prstGeom prst=\"rect\"><a:avLst/></a:prstGeom></p:spPr></p:pic>";
            Xml(z,"ppt/slides/slide"+index+".xml",Root("sld")+"<p:cSld><p:spTree>"+EmptyTree+pic+"</p:spTree></p:cSld><p:clrMapOvr><a:masterClrMapping/></p:clrMapOvr></p:sld>");
            Xml(z,"ppt/slides/_rels/slide"+index+".xml.rels",Rels(Rel("rId1","slideLayout","../slideLayouts/slideLayout1.xml")+Rel("rId2","image","../media/page"+index+".png")));
            using (Stream stream=z.CreateEntry("ppt/media/page"+index+".png",CompressionLevel.NoCompression).Open()) stream.Write(png,0,png.Length);
        }
        private static string Theme()
        {
            string[] names={"dk1","lt1","dk2","lt2","accent1","accent2","accent3","accent4","accent5","accent6","hlink","folHlink"};
            string[] values={"000000","FFFFFF","1F2937","F8FAFC","2563EB","0F766E","C2410C","7C3AED","BE123C","0369A1","0563C1","954F72"};
            StringBuilder colors=new StringBuilder(); for(int i=0;i<names.Length;i++) colors.Append("<a:"+names[i]+"><a:srgbClr val=\""+values[i]+"\"/></a:"+names[i]+">");
            string solid="<a:solidFill><a:schemeClr val=\"phClr\"/></a:solidFill>", line="<a:ln w=\"12700\">"+solid+"<a:prstDash val=\"solid\"/><a:miter lim=\"800000\"/></a:ln>";
            return "<a:theme xmlns:a=\""+A+"\" name=\"Image Presentation\"><a:themeElements><a:clrScheme name=\"Image Presentation\">"+colors+"</a:clrScheme><a:fontScheme name=\"Default\"><a:majorFont><a:latin typeface=\"Arial\"/><a:ea typeface=\"\"/><a:cs typeface=\"\"/></a:majorFont><a:minorFont><a:latin typeface=\"Arial\"/><a:ea typeface=\"\"/><a:cs typeface=\"\"/></a:minorFont></a:fontScheme><a:fmtScheme name=\"Default\"><a:fillStyleLst>"+solid+solid+solid+"</a:fillStyleLst><a:lnStyleLst>"+line+line+line+"</a:lnStyleLst><a:effectStyleLst><a:effectStyle><a:effectLst/></a:effectStyle><a:effectStyle><a:effectLst/></a:effectStyle><a:effectStyle><a:effectLst/></a:effectStyle></a:effectStyleLst><a:bgFillStyleLst>"+solid+solid+solid+"</a:bgFillStyleLst></a:fmtScheme></a:themeElements><a:objectDefaults/><a:extraClrSchemeLst/></a:theme>";
        }
    }
}
