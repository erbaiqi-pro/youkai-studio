using System;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Windows.Forms;
using Youkai;
class Render
{
    [STAThread] static void Main(string[] args)
    {
        Application.EnableVisualStyles();Application.SetCompatibleTextRenderingDefault(false);
        using(var f=new Shell(new string[0])){
            f.StartPosition=FormStartPosition.Manual;f.Location=new Point(-24000,-24000);f.ShowInTaskbar=false;f.Show();Application.DoEvents();
            using(var b=new Bitmap(f.Width,f.Height)){f.DrawToBitmap(b,f.ClientRectangle);b.Save(Path.Combine(args[0],"YOUKAI_工作台.png"));}
            var navigate=typeof(Shell).GetMethod("Navigate",BindingFlags.Instance|BindingFlags.NonPublic);navigate.Invoke(f,new object[]{1});Application.DoEvents();
            using(var b=new Bitmap(f.Width,f.Height)){f.DrawToBitmap(b,f.ClientRectangle);b.Save(Path.Combine(args[0],"YOUKAI_素材命名.png"));}
            f.ClientSize=new Size(1280,800);navigate.Invoke(f,new object[]{0});Application.DoEvents();
            using(var b=new Bitmap(f.Width,f.Height)){f.DrawToBitmap(b,f.ClientRectangle);b.Save(Path.Combine(args[0],"YOUKAI_紧凑窗口.png"));}f.Close();
        }
    }
}
