using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;
using System.Xml;
using PdfImagePpt;

class ImagePlacementTests
{
    const string A="http://schemas.openxmlformats.org/drawingml/2006/main";
    const string P="http://schemas.openxmlformats.org/presentationml/2006/main";
    static string output, source;
    static readonly List<object> results=new List<object>();
    static int failures;
    sealed class Geometry { public long Cx,Cy,X,Y,W,H; public int PixelW,PixelH; }
    static void Check(bool condition,string message){if(!condition)throw new Exception(message);}
    static long Attr(XmlNode node,string name){return long.Parse(node.Attributes[name].Value,NumberStyles.Integer,CultureInfo.InvariantCulture);}
    static XmlDocument ReadXml(ZipArchive zip,string path){XmlDocument doc=new XmlDocument();using(Stream s=zip.GetEntry(path).Open())doc.Load(s);return doc;}
    static Geometry Read(string path)
    {
        using(FileStream file=File.OpenRead(path)) using(ZipArchive zip=new ZipArchive(file,ZipArchiveMode.Read))
        {
            XmlDocument doc=ReadXml(zip,"ppt/presentation.xml");XmlNamespaceManager ns=new XmlNamespaceManager(doc.NameTable);ns.AddNamespace("p",P);
            XmlNode size=doc.SelectSingleNode("/p:presentation/p:sldSz",ns);
            Geometry g=new Geometry {Cx=Attr(size,"cx"),Cy=Attr(size,"cy")};
            doc=ReadXml(zip,"ppt/slides/slide1.xml");ns=new XmlNamespaceManager(doc.NameTable);ns.AddNamespace("p",P);ns.AddNamespace("a",A);
            XmlNode transform=doc.SelectSingleNode("/p:sld/p:cSld/p:spTree/p:pic/p:spPr/a:xfrm",ns);
            XmlNode offset=transform.SelectSingleNode("a:off",ns),extent=transform.SelectSingleNode("a:ext",ns);
            g.X=Attr(offset,"x");g.Y=Attr(offset,"y");g.W=Attr(extent,"cx");g.H=Attr(extent,"cy");
            using(Stream s=zip.GetEntry("ppt/media/page1.png").Open())using(Image image=Image.FromStream(s)){g.PixelW=image.Width;g.PixelH=image.Height;}
            return g;
        }
    }
    static ConversionOptions Custom(){return new ConversionOptions{Dpi=72,Aspect="16:9",CustomImageSize=true,ImageWidthCm=15,ImageHeightCm=10.67};}
    static Geometry ConvertOne(string name,ConversionOptions options)
    {
        string path=Path.Combine(output,name+".pptx");
        ConversionResult result=Converter.Convert(new string[]{source},path,options,null,CancellationToken.None);
        Check(result.Slides==1,"Expected one slide");return Read(path);
    }
    static void Centered(Geometry g){Check(g.X==(g.Cx-g.W)/2&&g.Y==(g.Cy-g.H)/2,"Picture is not centered");Check(g.X>=0&&g.Y>=0&&g.W>0&&g.H>0,"Picture is outside slide or empty");}
    static void Fit(Geometry g,long boxW,long boxH)
    {
        double scale=Math.Min(boxW/(double)g.PixelW,boxH/(double)g.PixelH);
        Check(g.W==(long)Math.Round(g.PixelW*scale)&&g.H==(long)Math.Round(g.PixelH*scale),"Aspect fit differs from source image");Centered(g);
    }
    static void Reject(string name,ConversionOptions options)
    {
        string directory=Path.Combine(output,name);Directory.CreateDirectory(directory);bool rejected=false;
        try{Converter.Convert(new string[]{source},Path.Combine(directory,"invalid.pptx"),options,null,CancellationToken.None);}
        catch(InvalidOperationException){rejected=true;}
        Check(rejected,"Invalid dimensions were accepted");Check(Directory.GetFiles(directory).Length==0,"Invalid conversion left an output or temporary file");
    }
    static void Run(string name,Action test){try{test();results.Add(new {name=name,passed=true});}catch(Exception ex){failures++;results.Add(new {name=name,passed=false,error=ex.ToString()});}}
    static int Main(string[] args)
    {
        output=Path.GetFullPath(args[0]);Directory.CreateDirectory(output);source=Path.Combine(args[1],"TVB-江湖 PPT首页.pdf");
        PdfRuntime.Initialize();
        try
        {
            Run("custom_exact_15x10_67_cm",delegate {Geometry g=ConvertOne("exact",Custom());Check(g.Cx==12192000&&g.Cy==6858000,"Unexpected 16:9 slide size");Check(g.W==5400000&&g.H==3841200&&g.X==3396000&&g.Y==1508400,"Exact centimeters or centered offsets differ");Centered(g);});
            Run("keep_aspect_contained_and_centered",delegate {ConversionOptions o=Custom();o.KeepImageAspect=true;Geometry g=ConvertOne("keep-aspect",o);Fit(g,5400000,3841200);Check(g.W<=5400000&&g.H<=3841200,"Picture exceeds size box");});
            Run("default_preserves_automatic_fit",delegate {Geometry g=ConvertOne("default",new ConversionOptions{Dpi=72});Fit(g,g.Cx,g.Cy);});
            Run("reject_zero_no_residue",delegate {ConversionOptions o=Custom();o.ImageWidthCm=0;Reject("invalid-zero",o);});
            Run("reject_nan_no_residue",delegate {ConversionOptions o=Custom();o.ImageHeightCm=double.NaN;Reject("invalid-nan",o);});
            Run("reject_exceeds_slide_no_residue",delegate {ConversionOptions o=Custom();o.ImageWidthCm=40;Reject("invalid-oversize",o);});
            Run("fr_FR_XML_integer_geometry",delegate {CultureInfo previous=Thread.CurrentThread.CurrentCulture;try{Thread.CurrentThread.CurrentCulture=new CultureInfo("fr-FR");Geometry g=ConvertOne("fr-FR",Custom());Check(g.W==5400000&&g.H==3841200,"Culture changed XML dimensions");Centered(g);}finally{Thread.CurrentThread.CurrentCulture=previous;}});
        }
        finally{PdfRuntime.Shutdown();}
        File.WriteAllText(Path.Combine(output,"image-placement-test.json"),new JavaScriptSerializer().Serialize(new {passed=failures==0,total=results.Count,failures=failures,checks=results}),new UTF8Encoding(false));
        Console.WriteLine("Image placement tests: "+(results.Count-failures)+" / "+results.Count+" passed");return failures==0?0:1;
    }
}
