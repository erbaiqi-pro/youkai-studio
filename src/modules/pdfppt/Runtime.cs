using System;
namespace PdfImagePpt
{
    public static class PdfRuntime
    {
        static bool initialized;
        public static void Initialize(){if(initialized)return;NativePdf.FPDF_InitLibrary();initialized=true;}
        public static void Shutdown(){if(!initialized)return;NativePdf.FPDF_DestroyLibrary();initialized=false;}
    }
}
