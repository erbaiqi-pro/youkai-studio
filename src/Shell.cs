using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Web.Script.Serialization;
using System.Windows.Forms;

namespace Youkai
{
    static class Native
    {
        [DllImport("user32.dll")] public static extern bool ReleaseCapture();
        [DllImport("user32.dll")] public static extern IntPtr SendMessage(IntPtr h,int m,IntPtr w,IntPtr l);
        [DllImport("user32.dll")] public static extern bool PostMessage(IntPtr h,int m,IntPtr w,IntPtr l);
        [DllImport("user32.dll")] public static extern bool IsWindow(IntPtr h);
        [DllImport("user32.dll")] public static extern IntPtr GetParent(IntPtr h);
        [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
        [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr window,IntPtr after,int x,int y,int width,int height,uint flags);
    }
    class Module
    {
        public Panel View,Canvas;public Process Process;public IntPtr Window;public string Session,Status="准备启动…";public bool Busy,Ready,Failed;public DateTime Started;
        public Label Loading;public InkButton Retry;
        public Size LastEmbeddedSize;public IntPtr LastEmbeddedWindow;
    }
    public class Shell:Form
    {
        readonly string root=AppDomain.CurrentDomain.BaseDirectory;
        const int AiPdfPage=6, CardGuidePage=7, GuidePage=8;
        static readonly Version AppVersion=new Version(typeof(Shell).Assembly.GetName().Version.ToString(3));
        const string ReadyStatus="全部模块已就绪  /  按 1、2、3、4、5、6、7 快速进入工具";
        readonly string[] titles={"快捷工作台","素材命名","自动铺量","PDF 自检","PDF 批量删页","PDF 转 PPT","AI 批量导出 PDF","卡鉴","使用指南"};
        readonly string[] english={"WORKSTATION","ASSET RENAME","PHOTOSHOP AUTOMATION","PDF PROOF CHECK","SMART PAGE REMOVER","PDF TO POWERPOINT","ILLUSTRATOR TO PDF","CARD CATALOG","FIELD GUIDE"};
        readonly InkButton[] nav=new InkButton[GuidePage+1];readonly Module[] modules=new Module[GuidePage];
        readonly Panel content=new Panel();readonly Home home;readonly Timer pulse=new Timer();
        readonly JavaScriptSerializer json=new JavaScriptSerializer();readonly Label heading=new Label(),subtitle=new Label();
        readonly InkButton dataButton=new InkButton(),helpButton=new InkButton(),updateButton=new InkButton();
        readonly BrandLink brand=new BrandLink();
        readonly ToolTip titleHints=new ToolTip();
        Action<string> openWebsite=delegate(string url){Process.Start(new ProcessStartInfo(url){UseShellExecute=true});};
        bool arranging;
        readonly string data;CardAssets.MainForm naming;PdfImagePpt.MainWindow pdfPpt;AiPdf.Page aiPdf;CardGuide.Page cardGuide;int page;bool shuttingDown,smoke;DateTime smokeStarted;int smokePhase;
        string footer=ReadyStatus;
        public Shell(string[] args)
        {
            smoke=Array.IndexOf(args,"--smoke-test")>=0;
            string configuredData=Environment.GetEnvironmentVariable("YOUKAI_DATA_ROOT");
            data=String.IsNullOrWhiteSpace(configuredData)?Path.Combine(root,"工作数据"):Path.GetFullPath(configuredData);
            Directory.CreateDirectory(data);Directory.CreateDirectory(Path.Combine(data,"sessions"));
            home=new Home(titles,data);
            Text="YOUKAI · 创作工具箱 "+ReleaseUpdates.DisplayVersion(AppVersion);Icon=CardAssets.YoukaiTheme.LoadIcon();AutoScaleMode=AutoScaleMode.None;
            ClientSize=new Size(1480,940);MinimumSize=new Size(1280,800);StartPosition=FormStartPosition.CenterScreen;BackColor=V.Bg;ForeColor=V.Text;Font=V.Font(13);FormBorderStyle=FormBorderStyle.None;DoubleBuffered=true;KeyPreview=true;
            MaximizedBounds=Screen.FromControl(this).WorkingArea;
            brand.SetBounds(22,10,202,50);brand.Click+=delegate{try{openWebsite("https://erbaiqi.pages.dev/");}catch(Exception ex){MessageBox.Show(this,"无法打开个人网站：\n"+ex.Message,"YOUKAI",MessageBoxButtons.OK,MessageBoxIcon.Warning);}};Controls.Add(brand);
            titleHints.SetToolTip(brand,"访问二百七的个人网站 · erbaiqi.pages.dev");
            for(int i=0;i<nav.Length;i++){
                int n=i;
                var button=new InkButton{Text=titles[i],AccessibleName=titles[i]};
                if(i!=GuidePage){
                    button.Symbol=i==CardGuidePage?10:i==AiPdfPage?9:i==5?8:i==4?7:i;
                    button.BackColor=Color.FromArgb(18,19,21);
                }
                button.Click+=delegate{Navigate(n);};
                nav[i]=button;
                Controls.Add(button);
            }
            dataButton.Text="工作目录";dataButton.Click+=delegate{OpenFolder(data);};Controls.Add(dataButton);
            updateButton.Text="检查更新";updateButton.Click+=delegate{using(var dialog=new UpdateDialog(data,root,AppVersion))dialog.ShowDialog(this);};Controls.Add(updateButton);
            helpButton.Text="使用说明";helpButton.Symbol=5;helpButton.Click+=delegate{Navigate(GuidePage);};Controls.Add(helpButton);
            var min=new InkButton{WindowAction="min",BackColor=Color.FromArgb(13,14,16),AccessibleName="最小化"};min.Click+=delegate{WindowState=FormWindowState.Minimized;};min.Tag="min";Controls.Add(min);
            var max=new InkButton{WindowAction="max",BackColor=Color.FromArgb(13,14,16),AccessibleName="最大化或还原"};max.Click+=delegate{WindowState=WindowState==FormWindowState.Maximized?FormWindowState.Normal:FormWindowState.Maximized;};max.Tag="max";Controls.Add(max);
            var close=new InkButton{WindowAction="close",BackColor=Color.FromArgb(13,14,16),ForeColor=Color.FromArgb(255,99,50),AccessibleName="关闭 YOUKAI"};close.Click+=delegate{Close();};close.Tag="close";close.Font=V.Font(30,true);Controls.Add(close);
            Controls.Add(content);content.BackColor=V.Bg;home.Dock=DockStyle.Fill;home.OpenModule=Navigate;content.Controls.Add(home);
            heading.Font=V.Font(25,true);heading.ForeColor=V.Text;heading.AutoSize=true;Controls.Add(heading);
            subtitle.Font=V.Font(10,true);subtitle.ForeColor=V.Muted;subtitle.AutoSize=true;Controls.Add(subtitle);
            pulse.Interval=250;pulse.Tick+=Tick; pulse.Start();Resize+=delegate{Arrange();};Shown+=delegate{CardAssets.YoukaiTheme.DarkTitle(Handle);Arrange();if(smoke){smokeStarted=DateTime.UtcNow;Navigate(1);}};
            MouseDown+=delegate(object s,MouseEventArgs e){if(e.Y<70&&e.Button==MouseButtons.Left){Native.ReleaseCapture();Native.SendMessage(Handle,0xA1,new IntPtr(2),IntPtr.Zero);}};
            MouseDoubleClick+=delegate(object s,MouseEventArgs e){if(e.Y<70)WindowState=WindowState==FormWindowState.Maximized?FormWindowState.Normal:FormWindowState.Maximized;};
            FormClosing+=OnShellClosing;FormClosed+=delegate{titleHints.Dispose();pulse.Dispose();PdfImagePpt.PdfRuntime.Shutdown();};Navigate(0);Arrange();
        }
        void Arrange()
        {
            if(arranging||WindowState==FormWindowState.Minimized)return;
            arranging=true;SuspendLayout();content.SuspendLayout();
            try{
            int w=ClientSize.Width,h=ClientSize.Height;
            for(int i=0;i<GuidePage;i++)nav[i].SetBounds(17,138+i*52,174,48);
            updateButton.SetBounds(17,h-239,174,40);nav[GuidePage].SetBounds(17,h-190,174,40);dataButton.SetBounds(17,h-141,174,40);helpButton.SetBounds(w-148,86,119,36);
            foreach(Control c in Controls){string tag=c.Tag as string;if(tag=="min")c.SetBounds(w-144,18,34,31);if(tag=="max")c.SetBounds(w-101,18,34,31);if(tag=="close")c.SetBounds(w-57,13,40,40);}
            bool main=page==0;heading.Visible=subtitle.Visible=helpButton.Visible=!main;
            heading.Location=new Point(237,85);subtitle.Location=new Point(239,119);
            content.SetBounds(216,main?72:153,w-231,h-(main?109:190));
            }finally{content.ResumeLayout(true);ResumeLayout(true);arranging=false;}
            // Hidden workspaces catch up when shown.
            if(page>0&&page<modules.Length&&modules[page]!=null)ResizeModule(modules[page]);
            Invalidate();
        }
        void ResizeModule(Module m)
        {
            int minW=760,minH=640;
            // Each canvas retains its own minimum dimensions when it is hidden.
            int id=Array.IndexOf(modules,m);if(id==3||id==5||id==AiPdfPage||id==CardGuidePage){m.View.AutoScroll=false;m.Canvas.Dock=DockStyle.Fill;m.Loading.SetBounds(30,40,Math.Max(350,m.View.ClientSize.Width-60),90);m.Retry.SetBounds(33,143,170,42);return;}else if(id==4){minW=1040;minH=720;}else if(id==1){minW=1140;minH=680;}else if(id==2){minW=760;minH=640;}else{minW=1120;minH=680;}
            m.Canvas.Size=new Size(Math.Max(minW,m.View.ClientSize.Width-2),Math.Max(minH,m.View.ClientSize.Height-2));
            m.Loading.SetBounds(30,40,Math.Max(350,m.Canvas.Width-60),90);m.Retry.SetBounds(33,143,170,42);
            SyncEmbeddedSize(m);
        }
        void SyncEmbeddedSize(Module m)
        {
            if(!m.Ready||m.Window==IntPtr.Zero||!Native.IsWindow(m.Window)||Native.GetParent(m.Window)!=m.Canvas.Handle)return;
            Size size=m.Canvas.ClientSize;
            if(size.Width<=0||size.Height<=0||(m.LastEmbeddedWindow==m.Window&&m.LastEmbeddedSize==size))return;
            // ASYNCWINDOWPOS avoids waiting for a separate workspace's UI thread.
            // Keep focus and stacking unchanged, and retain valid pixels during resizing.
            if(Native.SetWindowPos(m.Window,IntPtr.Zero,0,0,size.Width,size.Height,0x4000|0x0004|0x0010|0x0200)){
                m.LastEmbeddedWindow=m.Window;m.LastEmbeddedSize=size;
            }
        }
        void Navigate(int next)
        {
            if(shuttingDown)return;page=next;for(int i=0;i<nav.Length;i++){nav[i].Selected=i==page;nav[i].Invalidate();}
            heading.Text=titles[page];subtitle.Text=english[page]+"  /  YOUKAI STUDIO";
            foreach(Control c in content.Controls)c.Visible=false;
            if(next==0){home.Visible=true;home.BringToFront();}
            else if(next==GuidePage){ShowGuide();}
            else {if(modules[next]==null)StartModule(next);modules[next].View.Visible=true;modules[next].View.BringToFront();}
            Arrange();
        }
        void StartModule(int id)
        {
            var m=new Module{View=new Panel{Dock=DockStyle.Fill,AutoScroll=true,BackColor=V.Bg},Canvas=new Panel{BackColor=V.Bg},Started=DateTime.UtcNow};modules[id]=m;
            m.Canvas.SizeChanged+=delegate{if(page==id)SyncEmbeddedSize(m);};
            m.View.Controls.Add(m.Canvas);content.Controls.Add(m.View);m.Loading=new Label{Text="正在准备 "+titles[id]+"…\n首次载入可能需要几秒。",Font=V.Font(16,true),ForeColor=V.Muted};m.Canvas.Controls.Add(m.Loading);
            m.Retry=new InkButton{Text="重新载入  ↻",Primary=true,Visible=false};m.Retry.Click+=delegate{if(m.Process!=null&&!m.Process.HasExited)return;m.View.Dispose();modules[id]=null;StartModule(id);Arrange();};m.Canvas.Controls.Add(m.Retry);
            ResizeModule(m);
            try{
                if(id==1){naming=new CardAssets.MainForm{TopLevel=false,FormBorderStyle=FormBorderStyle.None,MinimumSize=Size.Empty,Dock=DockStyle.Fill};m.Loading.Visible=false;m.Canvas.Controls.Add(naming);naming.Show();m.Ready=true;m.Status="导入表格与素材目录，预览后开始处理。";}
                else if(id==5){pdfPpt=new PdfImagePpt.MainWindow(true){TopLevel=false,MinimumSize=Size.Empty,Dock=DockStyle.Fill};m.Loading.Visible=false;m.Canvas.Controls.Add(pdfPpt);pdfPpt.Show();m.Ready=true;m.Status="导入 PDF 并排序，设置图片宽高与居中效果，预览后输出纯图片 PPT。";}
                else if(id==AiPdfPage){aiPdf=new AiPdf.Page(!smoke);m.Loading.Visible=false;m.Canvas.Controls.Add(aiPdf);m.Ready=true;m.Status=aiPdf.StatusText;}
                else if(id==CardGuidePage){cardGuide=new CardGuide.Page();m.Loading.Visible=false;m.Canvas.Controls.Add(cardGuide);m.Ready=true;m.Status=cardGuide.StatusText;}
                else{
                    string exe=Path.Combine(root,"runtime",id==4?"remover\\YOUKAI.Remover.exe":"YOUKAI.Worker.exe");
                    if(!File.Exists(exe)){
                        File.WriteAllText(Path.Combine(data,"启动诊断.txt"),"主程序："+Application.ExecutablePath+"\r\n缺少运行文件："+exe+"\r\n请使用 YOUKAI 完整单文件版启动。",Encoding.UTF8);
                        throw new FileNotFoundException("此文件是界面主程序，需要配套运行文件。\n请改用 YOUKAI 完整单文件版。\n详细路径已保存到工作目录的“启动诊断.txt”。",exe);
                    }
                    string mode=id==2?"autoalign":id==3?"pdf":"remover";m.Session=Path.Combine(data,"sessions",mode+"-"+Guid.NewGuid().ToString("N")+".json");
                    string arguments="--module "+mode+" --parent "+m.Canvas.Handle.ToInt64()+" --data "+Quote(data)+" --session "+Quote(m.Session)+" --engine "+Quote(Path.Combine(root,"modules","autoalign","YOUKAI.exe"));
                    m.Process=Process.Start(new ProcessStartInfo(exe,arguments){UseShellExecute=false,CreateNoWindow=true,WorkingDirectory=root});
                }
            }catch(Exception ex){Fail(m,ex.Message);}
        }
        void Fail(Module m,string text){m.Failed=true;m.Ready=false;m.Busy=false;m.Status="模块未能载入";m.Loading.Visible=true;m.Loading.Text="载入失败\n"+text;m.Retry.Visible=true;}
        void Tick(object sender,EventArgs e)
        {
            for(int i=1;i<modules.Length;i++){
                var m=modules[i];if(m==null)continue;
                if(i==1){m.Busy=naming!=null&&naming.IsBusy;continue;}
                if(i==5){m.Busy=pdfPpt!=null&&pdfPpt.IsBusy;if(pdfPpt!=null)m.Status=pdfPpt.StatusText;continue;}
                if(i==AiPdfPage){m.Busy=aiPdf!=null&&aiPdf.IsBusy;if(aiPdf!=null)m.Status=aiPdf.StatusText;continue;}
                if(i==CardGuidePage){m.Busy=cardGuide!=null&&cardGuide.IsBusy;if(cardGuide!=null)m.Status=cardGuide.StatusText;continue;}
                try{
                    if(m.Process!=null&&m.Process.HasExited&&!m.Failed){Fail(m,"模块已退出。点击重新载入可以继续使用。");continue;}
                    if(File.Exists(m.Session)){
                        var state=json.Deserialize<Dictionary<string,object>>(File.ReadAllText(m.Session,Encoding.UTF8));
                        if(state.ContainsKey("error")){Fail(m,"详情已保存至工作目录中的错误日志。");continue;}
                        if(state.ContainsKey("hwnd")){m.Window=new IntPtr(Convert.ToInt64(state["hwnd"]));m.Ready=Native.IsWindow(m.Window)&&Native.GetParent(m.Window)==m.Canvas.Handle;m.Busy=Convert.ToBoolean(state["busy"]);m.Status=Convert.ToString(state["status"]);if(m.Ready){m.Loading.Visible=false;m.Retry.Visible=false;if(page==i)SyncEmbeddedSize(m);}}
                    }
                    if(!m.Ready&&!m.Failed&&(DateTime.UtcNow-m.Started).TotalSeconds>60)m.Loading.Text="仍在载入，请稍候…\n可切换到其他工具，载入会继续进行。";
                }catch(IOException){}catch(ArgumentException){}catch(InvalidOperationException){}
            }
            string value=page>0&&page<modules.Length&&modules[page]!=null?modules[page].Status:ReadyStatus;
            if(value!=footer){footer=value;Invalidate(new Rectangle(210,ClientSize.Height-35,ClientSize.Width-210,35));}
            if(smoke)SmokeTick();
        }
        void SmokeTick()
        {
            if((DateTime.UtcNow-smokeStarted).TotalSeconds>90){File.WriteAllText(Path.Combine(data,"smoke-result.json"),"{\"ok\":false,\"reason\":\"timeout\"}");smoke=false;Close();return;}
            if(smokePhase==0&&modules[1]!=null&&modules[1].Ready){smokePhase=1;Navigate(2);}
            else if(smokePhase==1&&modules[2]!=null&&modules[2].Ready){smokePhase=2;Navigate(3);}
            else if(smokePhase==2&&modules[3]!=null&&modules[3].Ready){smokePhase=3;Navigate(4);}
            else if(smokePhase==3&&modules[4]!=null&&modules[4].Ready){smokePhase=4;Navigate(5);}
            else if(smokePhase==4&&modules[5]!=null&&modules[5].Ready){smokePhase=5;Navigate(AiPdfPage);}
            else if(smokePhase==5&&modules[AiPdfPage]!=null&&modules[AiPdfPage].Ready){smokePhase=6;Navigate(CardGuidePage);}
            else if(smokePhase==6&&modules[CardGuidePage]!=null&&modules[CardGuidePage].Ready){
                bool ok=cardGuide!=null&&!cardGuide.IsDisposed&&cardGuide.Parent==modules[CardGuidePage].Canvas&&Native.IsWindow(modules[2].Window)&&Native.IsWindow(modules[3].Window)&&Native.IsWindow(modules[4].Window)&&naming.Visible==false;
                bool pptReady=pdfPpt!=null&&!pdfPpt.IsDisposed&&Native.GetParent(pdfPpt.Handle)==modules[5].Canvas.Handle;
                bool aiPdfReady=aiPdf!=null&&!aiPdf.IsDisposed&&Native.GetParent(aiPdf.Handle)==modules[AiPdfPage].Canvas.Handle;
                Navigate(1);ok=ok&&naming!=null&&!naming.IsDisposed&&pptReady&&aiPdfReady;Navigate(5);ok=ok&&pdfPpt!=null&&!pdfPpt.IsDisposed;Navigate(0);
                File.WriteAllText(Path.Combine(data,"smoke-result.json"),json.Serialize(new{ok=ok,naming=!naming.IsDisposed,autoalign=modules[2].Ready,pdf=modules[3].Ready,remover=modules[4].Ready,pdfToPpt=pptReady,aiToPdf=aiPdfReady,cardGuide=cardGuide!=null&&!cardGuide.IsDisposed,embedded=Native.GetParent(modules[2].Window)==modules[2].Canvas.Handle&&Native.GetParent(modules[3].Window)==modules[3].Canvas.Handle&&Native.GetParent(modules[4].Window)==modules[4].Canvas.Handle,processes=new[]{modules[2].Process.Id,modules[3].Process.Id,modules[4].Process.Id}}));smoke=false;Close();
            }
        }
        void OnShellClosing(object sender,FormClosingEventArgs e)
        {
            bool busy=(naming!=null&&naming.IsBusy)||(pdfPpt!=null&&pdfPpt.IsBusy)||(aiPdf!=null&&aiPdf.IsBusy)||(cardGuide!=null&&cardGuide.IsBusy);
            for(int i=2;i<5;i++)if(modules[i]!=null){var m=modules[i];busy|=m.Busy; // Refresh immediately before closing, avoiding the timer's cached state.
                try{if(File.Exists(m.Session)){var s=json.Deserialize<Dictionary<string,object>>(File.ReadAllText(m.Session));if(s.ContainsKey("busy"))busy|=Convert.ToBoolean(s["busy"]);}}catch(IOException){}catch(ArgumentException){}
            }
            if(busy){e.Cancel=true;MessageBox.Show(this,"还有任务正在运行。请先等待处理结束，或在对应工具中停止任务后再退出。","任务进行中",MessageBoxButtons.OK,MessageBoxIcon.Information);return;}
            shuttingDown=true;pulse.Stop();for(int i=2;i<5;i++)if(modules[i]!=null&&modules[i].Window!=IntPtr.Zero)Native.PostMessage(modules[i].Window,0x10,IntPtr.Zero,IntPtr.Zero);
            // Workers also monitor the parent handle and exit if their page disappears.
        }
        Control guide;
        void ShowGuide()
        {
            if(guide!=null){guide.Visible=true;guide.BringToFront();return;}
            var panel=new Panel{Dock=DockStyle.Fill,AutoScroll=true,Padding=new Padding(28),BackColor=V.Bg};guide=panel;content.Controls.Add(panel);
            var text=new Label{Text="七个工具，一套工作流。\n\n01  素材命名\n导入 Excel / CSV，匹配素材与卡号；先预览，再输出命名后的副本。\n支持拖入目录及按编号与姓名批量改文件夹名。TIF 转 PSD 使用 Photoshop 原生另存为。\n\n02  自动铺量\n选择素材目录，离线扫描人脸锚点；打开校对页确认后，\n在 Photoshop 打开底模，再打开铺量面板试铺与批量导出。\n\n03  PDF 自检\n放入新旧 PDF，按需添加反馈，点“核对并生成报告”。\n在结果页打开报告、逐页对照或选择 AI 审稿。发送前确认范围与费用。\n\n04  PDF 批量删页\n导入 Excel 与 PDF，按标记、卡号或序号匹配页面；\n核对勾选项后导出新 PDF。原 PDF 保留。\n\n05  PDF 转 PPT\n添加多个 PDF，调整顺序，按成品边界或手动边距裁切；\n可按厘米设置图片宽高并居中，预览后输出纯图片 PPT。\n\n06  AI 批量导出 PDF\n读取本机 Illustrator 的 Adobe PDF 预设。为每个来源选择输出文件夹，\n开始导出后，Illustrator 会按选定预设逐个生成 PDF。\n\n07  卡鉴\n导入卡鉴表格和素材总目录，自动匹配正面、反面，撕拉卡同时匹配正面内层；\n点击「输出卡鉴」直接导出已勾选且配对完整的卡片和配对清单。\n\n快捷键：工作台按 1 / 2 / 3 / 4 / 5 / 6 / 7 切换工具，Ctrl + Home 返回工作台。\n切换工具会保留当前任务。自动铺量与 TIF 转换需要已安装 Photoshop。\n\n复核结果：工作目录 → 自检结果；运行日志：工作目录 → 自动铺量 → logs。",Font=V.Font(16),ForeColor=V.Text,AutoSize=true,Location=new Point(30,22)};panel.Controls.Add(text);
            var docs=new InkButton{Text="打开完整使用说明  ↗",Primary=true,Size=new Size(224,44),Location=new Point(33,730)};docs.Click+=delegate{OpenFolder(Path.Combine(root,"使用说明"));};docs.Top=text.Top+text.GetPreferredSize(Size.Empty).Height+24;panel.Controls.Add(docs);
        }
        public static string Quote(string value){return "\""+value.Replace("\"","\\\"")+"\"";}
        void OpenFolder(string path){try{Process.Start(new ProcessStartInfo(path){UseShellExecute=true});}catch(Exception ex){MessageBox.Show(this,ex.Message,"无法打开");}}
        protected override bool ProcessCmdKey(ref Message msg,Keys keyData)
        {
            if(keyData==(Keys.Control|Keys.Home)){Navigate(0);return true;}
            if(keyData==(Keys.Control|Keys.K)){if(page!=0)Navigate(0);home.FocusSearch();return true;}
            // Number shortcuts only apply to the workbench so path inputs keep their digits.
            if(page==0&&!home.SearchFocused&&keyData>=Keys.D1&&keyData<=Keys.D7){Navigate((int)keyData-(int)Keys.D0);return true;}
            return base.ProcessCmdKey(ref msg,keyData);
        }
        protected override void WndProc(ref Message m)
        {
            if(m.Msg==0x8036){Navigate(0);return;}
            const int WM_NCHITTEST=0x84; if(m.Msg==WM_NCHITTEST&&WindowState==FormWindowState.Normal){base.WndProc(ref m);Point p=PointToClient(new Point(m.LParam.ToInt32()));int edge=7;bool left=p.X<edge,right=p.X>=ClientSize.Width-edge,top=p.Y<edge,bottom=p.Y>=ClientSize.Height-edge;int hit=left&&top?13:right&&top?14:left&&bottom?16:right&&bottom?17:left?10:right?11:top?12:bottom?15:0;if(hit!=0)m.Result=new IntPtr(hit);return;}base.WndProc(ref m);
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);var g=e.Graphics;g.SmoothingMode=SmoothingMode.AntiAlias;g.TextRenderingHint=System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;int w=ClientSize.Width,h=ClientSize.Height;
            using(var b=new SolidBrush(Color.FromArgb(18,19,21)))g.FillRectangle(b,0,70,208,h-70);
            using(var b=new SolidBrush(Color.FromArgb(13,14,16)))g.FillRectangle(b,0,0,w,70);
            V.Line(g,V.Border,254,23,254,47);V.TextAt(g,"创作工具箱",12,V.Text,274,28,true);V.TextAt(g,"●  本地工作空间",11,V.Muted,w-332,29);
            V.Line(g,V.Border,0,70,w,70);V.Line(g,Color.FromArgb(40,42,46),208,70,208,h);
            V.TextAt(g,"WORKSPACE",10,V.Muted,29,103,true);
            if(h>=850)V.TextAt(g,"创作，从这里出发",10,V.Muted,29,570);
            V.Line(g,V.Border,28,h-252,180,h-252);V.TextAt(g,"●  LOCAL / 离线可用",10,V.Green,29,h-82,true);V.TextAt(g,"YOUKAI STUDIO  /  v"+ReleaseUpdates.DisplayVersion(AppVersion),9,V.Muted,29,h-58,true);
            V.Line(g,V.Border,216,h-36,w-16,h-36);
            string status=footer.Length>100?footer.Substring(0,100)+"…":footer;V.TextAt(g,"●  "+status,10,V.Muted,237,h-24);V.TextAt(g,"Y / K",10,V.Yellow,w-57,h-24,true);
            using(var p=new Pen(V.Border))g.DrawRectangle(p,0,0,w-1,h-1);
        }
    }
    static class Program
    {
        [STAThread]static int Main(string[] args)
        {
            Application.EnableVisualStyles();Application.SetCompatibleTextRenderingDefault(false);
            try
            {
                string readyName=Environment.GetEnvironmentVariable("YOUKAI_READY_EVENT");
                using(var lease=String.IsNullOrEmpty(readyName)?null:new FileStream(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,".in-use"),FileMode.Open,FileAccess.Read,FileShare.Read))
                using(var shell=new Shell(args))
                {
                    if(!String.IsNullOrEmpty(readyName))shell.Shown+=delegate{shell.BeginInvoke((Action)delegate{using(var ready=System.Threading.EventWaitHandle.OpenExisting(readyName))ready.Set();});};
                    Application.Run(shell);
                }
                return 0;
            }
            catch(Exception ex){if(Array.IndexOf(args,"--smoke-test")<0)MessageBox.Show("YOUKAI 未能启动：\n"+ex.Message,"YOUKAI",MessageBoxButtons.OK,MessageBoxIcon.Error);return 1;}
        }
    }
}

