using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows.Forms;

namespace Youkai.Standalone
{
    // The desktop entry contains the entire offline distribution. No installed
    // Python, network connection, or adjacent module folders are required.
    class Launcher
    {
        readonly string storage, apps, versionRoot, data;
        readonly PayloadManifest manifest;
        readonly JavaScriptSerializer json=new JavaScriptSerializer { MaxJsonLength=32*1024*1024 };
        readonly Action<string,int> report;
        readonly Func<bool> cancelled;

        public Launcher(string storageRoot,Action<string,int> progress,Func<bool> isCancelled)
        {
            storage=Path.GetFullPath(storageRoot);apps=Path.Combine(storage,"apps");data=Path.Combine(storage,"工作数据");
            using(var stream=Assembly.GetExecutingAssembly().GetManifestResourceStream("YOUKAI.Manifest"))
            using(var reader=new StreamReader(stream,Encoding.UTF8))manifest=json.Deserialize<PayloadManifest>(reader.ReadToEnd());
            if(manifest==null||manifest.Files==null||manifest.ContentId==null||manifest.ContentId.Length!=64)throw new InvalidDataException("内置程序包信息不完整，请重新获取完整版。");
            versionRoot=Path.Combine(apps,manifest.ContentId.Substring(0,20));
            report=progress;cancelled=isCancelled;
        }
        public string DataRoot { get { return data; } }

        static string ChildPath(string directory,string relative)
        {
            string prefix=Path.GetFullPath(directory).TrimEnd(Path.DirectorySeparatorChar)+Path.DirectorySeparatorChar;
            string result=Path.GetFullPath(Path.Combine(prefix,relative.Replace('/',Path.DirectorySeparatorChar)));
            if(!result.StartsWith(prefix,StringComparison.OrdinalIgnoreCase))throw new InvalidDataException("内置程序包包含无效路径。");
            return result;
        }
        bool Complete()
        {
            string marker=Path.Combine(versionRoot,".complete");
            if(!File.Exists(marker)||File.ReadAllText(marker,Encoding.UTF8)!=manifest.ContentId)return false;
            foreach(var entry in manifest.Files){
                string file=ChildPath(versionRoot,entry.Path);
                if(!File.Exists(file)||new FileInfo(file).Length!=entry.Length)return false;
            }
            return true;
        }
        void ThrowIfCancelled(){if(cancelled())throw new OperationCanceledException();}
        void DeleteStaging(string path)
        {
            string checkedPath=Path.GetFullPath(path),prefix=Path.GetFullPath(apps).TrimEnd(Path.DirectorySeparatorChar)+Path.DirectorySeparatorChar;
            if(!checkedPath.StartsWith(prefix,StringComparison.OrdinalIgnoreCase)||!Path.GetFileName(checkedPath).StartsWith(manifest.ContentId.Substring(0,20)+".preparing-",StringComparison.Ordinal))throw new IOException("临时目录校验失败。");
            if(Directory.Exists(checkedPath))Directory.Delete(checkedPath,true);
        }
        void Prepare()
        {
            string staging=versionRoot+".preparing-"+Guid.NewGuid().ToString("N");
            Directory.CreateDirectory(staging);
            try{
                using(var stream=Assembly.GetExecutingAssembly().GetManifestResourceStream("YOUKAI.Payload"))
                using(var archive=new ZipArchive(stream,ZipArchiveMode.Read)){
                    long total=0,done=0;foreach(var file in manifest.Files)total+=file.Length;
                    int previous=-1;
                    foreach(var entry in archive.Entries){
                        ThrowIfCancelled();
                        if(entry.FullName.EndsWith("/"))continue;
                        if(!entry.FullName.StartsWith("YOUKAI/",StringComparison.Ordinal))throw new InvalidDataException("内置程序包的目录结构不正确。");
                        string destination=ChildPath(staging,entry.FullName.Substring(7));
                        Directory.CreateDirectory(Path.GetDirectoryName(destination));
                        using(var input=entry.Open())using(var output=new FileStream(destination,FileMode.CreateNew,FileAccess.Write,FileShare.None)){
                            byte[] buffer=new byte[128*1024];int count;
                            while((count=input.Read(buffer,0,buffer.Length))>0){ThrowIfCancelled();output.Write(buffer,0,count);done+=count;int value=(int)(done*95/Math.Max(total,1));if(value!=previous){report("正在准备完整工作模块…",value);previous=value;}}
                        }
                    }
                }
                foreach(var entry in manifest.Files){string file=ChildPath(staging,entry.Path);if(!File.Exists(file)||new FileInfo(file).Length!=entry.Length)throw new InvalidDataException("工作模块解包不完整，请重新启动。");}
                ThrowIfCancelled();
                if(!Directory.Exists(versionRoot))Directory.Move(staging,versionRoot);
                else{
                    // Repair missing files without replacing modules that another
                    // running YOUKAI process may currently be using.
                    foreach(var entry in manifest.Files){
                        string destination=ChildPath(versionRoot,entry.Path);
                        if(File.Exists(destination)&&new FileInfo(destination).Length==entry.Length)continue;
                        Directory.CreateDirectory(Path.GetDirectoryName(destination));
                        File.Copy(ChildPath(staging,entry.Path),destination,true);
                    }
                }
                File.WriteAllText(Path.Combine(versionRoot,".complete"),manifest.ContentId,Encoding.UTF8);
            }finally{DeleteStaging(staging);}
        }
        public int Start(string[] args,bool verifyOnly)
        {
            CacheCleaner.RequirePlainPath(storage);
            using(var gate=new Mutex(false,CacheCleaner.MutexName(apps)))
            {
                bool owned=false;
                try
                {
                    while(!owned){ThrowIfCancelled();try{owned=gate.WaitOne(250);}catch(AbandonedMutexException){owned=true;}}
                    return StartLocked(args,verifyOnly);
                }
                finally{if(owned)gate.ReleaseMutex();}
            }
        }
        int StartLocked(string[] args,bool verifyOnly)
        {
            CacheCleaner.RequirePlainPath(apps);CacheCleaner.RequirePlainPath(data);CacheCleaner.RequirePlainPath(versionRoot);
            Directory.CreateDirectory(apps);Directory.CreateDirectory(data);
            bool reused=false;
            using(var mutex=new Mutex(false,"Local\\YOUKAI.Prepare."+manifest.ContentId.Substring(0,20))){
                bool acquired=false;
                try{
                    while(!acquired){ThrowIfCancelled();try{acquired=mutex.WaitOne(250);}catch(AbandonedMutexException){acquired=true;}if(!acquired)report("另一个 YOUKAI 正在准备模块，请稍候…",0);}
                    report("正在检查工作模块…",0);
                    reused=Complete();if(!reused)Prepare();
                    if(!Complete())throw new InvalidDataException("模块检查未通过，请重新启动 YOUKAI。");
                }finally{if(acquired)mutex.ReleaseMutex();}
            }
            ThrowIfCancelled();report("准备完成，正在打开 YOUKAI…",100);
            File.WriteAllText(Path.Combine(data,"launcher-result.json"),json.Serialize(new{version=manifest.Version,complete=true,cacheReused=reused,runtime=versionRoot,entry=Application.ExecutablePath}),Encoding.UTF8);
            CacheCleaner.SaveInventory(versionRoot,manifest);
            if(verifyOnly)return 0;
            string lease=Path.Combine(versionRoot,CacheCleaner.LeaseName);CacheCleaner.RequirePlainPath(lease);
            if(!File.Exists(lease))using(var file=new FileStream(lease,FileMode.CreateNew,FileAccess.Write,FileShare.Read)){}
            string arguments=String.Join(" ",Array.ConvertAll(args,Quote));
            var info=new ProcessStartInfo(Path.Combine(versionRoot,"YOUKAI.exe"),arguments){UseShellExecute=false,WorkingDirectory=versionRoot};
            info.EnvironmentVariables["YOUKAI_DATA_ROOT"]=data;
            bool smoke=Array.IndexOf(args,"--smoke-test")>=0;
            string result=Path.Combine(data,"smoke-result.json");
            if(smoke){info.WindowStyle=ProcessWindowStyle.Hidden;info.CreateNoWindow=true;if(File.Exists(result))File.Delete(result);}
            string readyName="Local\\YOUKAI.Ready."+Guid.NewGuid().ToString("N");
            info.EnvironmentVariables["YOUKAI_READY_EVENT"]=readyName;
            using(var ready=new EventWaitHandle(false,EventResetMode.ManualReset,readyName))
            using(var process=Process.Start(info)){
                DateTime deadline=DateTime.UtcNow.AddSeconds(30);bool started=false;
                while(DateTime.UtcNow<deadline){if(ready.WaitOne(100)){started=true;break;}if(process.HasExited)break;}
                if(!started)throw new IOException("新版窗口未能就绪，旧版本缓存已保留。请重新启动。");
                if(smoke){
                    process.WaitForExit();
                    if(process.ExitCode!=0||!File.Exists(result))return 2;
                    var state=json.Deserialize<Dictionary<string,object>>(File.ReadAllText(result,Encoding.UTF8));
                    if(!state.ContainsKey("ok")||!Convert.ToBoolean(state["ok"]))return 2;
                }
                else if(process.HasExited)return 2;
                try{
                    var cleanup=CacheCleaner.Clean(apps,versionRoot,manifest);
                    if(cleanup.Entries.Count>0)File.WriteAllText(Path.Combine(data,"cache-cleanup.json"),json.Serialize(cleanup),new UTF8Encoding(false));
                }
                catch(Exception ex){try{File.WriteAllText(Path.Combine(data,"cache-cleanup-error.log"),ex.ToString(),new UTF8Encoding(false));}catch{}}
                return 0;
            }
        }
        static string Quote(string value){return "\""+value.Replace("\"","\\\"")+"\"";}
    }
    class PreparingForm:Form
    {
        readonly Label status=new Label();readonly ProgressBar progress=new ProgressBar();
        readonly string storage;readonly string[] forwarded;readonly bool test,verifyOnly;
        public volatile bool Cancelled;bool finished;
        public int Result;
        public PreparingForm(string storageRoot,string[] args,bool quiet,bool onlyPrepare)
        {
            storage=storageRoot;forwarded=args;test=quiet;verifyOnly=onlyPrepare;
            Text="YOUKAI · 准备工作空间";ClientSize=new Size(520,242);FormBorderStyle=FormBorderStyle.FixedDialog;MaximizeBox=false;MinimizeBox=false;StartPosition=FormStartPosition.CenterScreen;BackColor=Color.FromArgb(16,17,19);ForeColor=Color.FromArgb(241,241,237);Font=new Font("Microsoft YaHei UI",10);ShowInTaskbar=!test;
            using(var stream=Assembly.GetExecutingAssembly().GetManifestResourceStream("CardAssets.youkai.ico"))using(var icon=new Icon(stream))Icon=(Icon)icon.Clone();
            Controls.Add(new Label{Text="YOUKAI",Font=new Font("Impact",32),AutoSize=true,ForeColor=Color.FromArgb(245,255,0),Location=new Point(30,23)});
            Controls.Add(new Label{Text="第一次启动会自动准备六个工具，之后可直接打开。",AutoSize=true,Location=new Point(33,91),ForeColor=Color.FromArgb(160,166,174)});
            status.SetBounds(33,136,454,32);status.Text="正在准备工作空间…";Controls.Add(status);
            progress.SetBounds(36,187,448,9);Controls.Add(progress);
            if(test){Opacity=0;Location=new Point(-20000,-20000);}
            Shown+=delegate{
                var worker=new Thread(delegate(){
                    try{var launcher=new Launcher(storage,UpdateProgress,delegate{return Cancelled;});Result=launcher.Start(forwarded,verifyOnly);}
                    catch(OperationCanceledException){Result=3;}
                    catch(Exception ex){Result=1;Directory.CreateDirectory(storage);File.WriteAllText(Path.Combine(storage,"启动错误.log"),ex.ToString(),Encoding.UTF8);if(!test)BeginInvoke((Action)delegate{MessageBox.Show(this,"YOUKAI 未能准备完成：\n"+ex.Message+"\n\n可以重新双击程序重试。","YOUKAI",MessageBoxButtons.OK,MessageBoxIcon.Error);});}
                    finally{if(!IsDisposed)BeginInvoke((Action)delegate{finished=true;Close();});}
                });worker.IsBackground=true;worker.Start();
            };
            FormClosing+=delegate(object sender,FormClosingEventArgs e){if(!finished){Cancelled=true;status.Text="正在取消…";e.Cancel=true;}};
        }
        void UpdateProgress(string message,int value)
        {
            if(IsDisposed)return;
            BeginInvoke((Action)delegate{status.Text=message;progress.Value=Math.Max(0,Math.Min(100,value));if(test)return;if(value==100){Hide();}});
        }
    }
    static class Program
    {
        [STAThread]static int Main(string[] args)
        {
            Application.EnableVisualStyles();Application.SetCompatibleTextRenderingDefault(false);
            string storage=Environment.GetEnvironmentVariable("YOUKAI_CACHE_ROOT");
            if(String.IsNullOrWhiteSpace(storage))storage=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"YOUKAI Studio");
            var forwarded=new List<string>();bool verifyOnly=false;
            for(int i=0;i<args.Length;i++){if(args[i]=="--cache-root"&&i+1<args.Length){storage=args[++i];continue;}if(args[i]=="--verify-only"){verifyOnly=true;continue;}forwarded.Add(args[i]);}
            bool quiet=forwarded.Contains("--smoke-test")||verifyOnly;
            using(var form=new PreparingForm(storage,forwarded.ToArray(),quiet,verifyOnly)){Application.Run(form);return form.Result;}
        }
    }
}
