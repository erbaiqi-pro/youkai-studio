using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Forms;

namespace Youkai
{
    static class ReleaseUpdates
    {
        public const string InstallerName="YOUKAI-Setup-x64.exe";
        const long MaxAssetSize=2L*1024*1024*1024-1;

        public static string DisplayVersion(Version version)
        {
            return version.ToString(version.Build>0?3:2);
        }

        static Version ComparableVersion(Version version)
        {
            return new Version(version.Major,version.Minor,Math.Max(0,version.Build));
        }

        sealed class Release
        {
            public string tag_name { get; set; }
            public bool draft { get; set; }
            public bool prerelease { get; set; }
            public Asset[] assets { get; set; }
        }

        public sealed class Asset
        {
            public string name { get; set; }
            public string digest { get; set; }
            public long size { get; set; }
            public string state { get; set; }
        }

        public sealed class Update
        {
            public Version Version;
            public Uri Download;
            public Asset Installer;
        }

        public static string Repository(string input)
        {
            string value=input.Trim().TrimEnd('/');
            const string prefix="https://github.com/";
            if(value.StartsWith(prefix,StringComparison.OrdinalIgnoreCase))value=value.Substring(prefix.Length);
            if(!Regex.IsMatch(value,@"\A[A-Za-z0-9][A-Za-z0-9-]{0,38}/[A-Za-z0-9_.-]{1,100}\z") || value.EndsWith("/.") || value.EndsWith("/.."))
                throw new ArgumentException("请输入公开 GitHub 仓库的链接，或填写 用户名/仓库名。");
            return value;
        }

        static T Request<T>(Uri uri,bool download,CancellationToken cancellation,Func<Stream,T> read)
        {
            ServicePointManager.SecurityProtocol|=SecurityProtocolType.Tls12;
            for(int redirects=0;redirects<=4;redirects++){
                cancellation.ThrowIfCancellationRequested();
                string host=uri.Host;
                bool allowed=download?host=="github.com" || host=="release-assets.githubusercontent.com" || host=="objects.githubusercontent.com":host=="api.github.com";
                if(uri.Scheme!="https" || !uri.IsDefaultPort || uri.UserInfo.Length>0 || !allowed)throw new IOException("GitHub 返回了无效的更新地址。");
                var request=(HttpWebRequest)WebRequest.Create(uri);
                request.AllowAutoRedirect=false;
                request.UserAgent="YOUKAI-Studio";
                request.Accept=download?"application/octet-stream":"application/vnd.github+json";
                if(!download)request.Headers["X-GitHub-Api-Version"]="2022-11-28";
                request.Timeout=20000;
                request.ReadWriteTimeout=30000;
                using(cancellation.Register(request.Abort))
                using(var response=(HttpWebResponse)request.GetResponse()){
                    int status=(int)response.StatusCode;
                    if(status>=300 && status<400){
                        string location=response.Headers[HttpResponseHeader.Location];
                        Uri next;
                        if(!Uri.TryCreate(uri,location,out next))throw new IOException("GitHub 返回了无效的重定向。");
                        uri=next;
                        continue;
                    }
                    if(status!=200)throw new IOException("GitHub 返回了意外的更新响应。");
                    using(var stream=response.GetResponseStream())return read(stream);
                }
            }
            throw new IOException("GitHub 更新地址重定向次数过多。");
        }

        public static Update Check(string repository,Version installed,CancellationToken cancellation)
        {
            var url=new Uri("https://api.github.com/repos/"+repository+"/releases/latest");
            Release release=Request(url,false,cancellation,stream=>{
                using(var buffer=new MemoryStream()){
                    byte[] bytes=new byte[16*1024]; int count;
                    while((count=stream.Read(bytes,0,bytes.Length))>0){
                        if(buffer.Length+count>1024*1024)throw new IOException("GitHub 版本信息过大。");
                        buffer.Write(bytes,0,count);
                    }
                    return new JavaScriptSerializer().Deserialize<Release>(Encoding.UTF8.GetString(buffer.ToArray()));
                }
            });
            Version version;
            string tag=release==null?null:release.tag_name;
            if(release==null || release.draft || release.prerelease || tag==null || !Regex.IsMatch(tag,@"\Av?[0-9]+\.[0-9]+(?:\.[0-9]+)?\z") || !Version.TryParse(tag.TrimStart('v'),out version))
                throw new IOException("正式版本标签应使用 v1.0 或 v1.0.1 这样的格式。");
            if(ComparableVersion(version)<=ComparableVersion(installed))return null;
            var asset=(release.assets??new Asset[0]).SingleOrDefault(item=>item.name==InstallerName && item.state=="uploaded");
            if(asset==null || asset.size<=0 || asset.size>MaxAssetSize || !Regex.IsMatch(asset.digest??"",@"\Asha256:[0-9a-fA-F]{64}\z"))
                throw new IOException("新版缺少可校验的 "+InstallerName+" 安装包。");
            return new Update{Version=version,Installer=asset,Download=new Uri("https://github.com/"+repository+"/releases/download/"+tag+"/"+InstallerName)};
        }

        public static string Download(Update update,IProgress<int> progress,CancellationToken cancellation)
        {
            string folder=Path.Combine(Path.GetTempPath(),"YOUKAI-update-"+Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            string file=Path.Combine(folder,InstallerName);
            try{
                Request(update.Download,true,cancellation,stream=>{
                    long received=0; int shown=-1,count;
                    byte[] buffer=new byte[128*1024];
                    using(var output=new FileStream(file,FileMode.CreateNew,FileAccess.Write,FileShare.None))
                    using(var sha=SHA256.Create()){
                        while((count=stream.Read(buffer,0,buffer.Length))>0){
                            cancellation.ThrowIfCancellationRequested();
                            received+=count;
                            if(received>update.Installer.size)throw new IOException("安装包大小与 GitHub 记录不一致。");
                            output.Write(buffer,0,count);
                            sha.TransformBlock(buffer,0,count,buffer,0);
                            int percent=(int)(received*100/update.Installer.size);
                            if(shown!=percent){shown=percent;progress.Report(percent);}
                        }
                        sha.TransformFinalBlock(buffer,0,0);
                        string digest=BitConverter.ToString(sha.Hash).Replace("-","");
                        if(received!=update.Installer.size || !String.Equals(digest,update.Installer.digest.Substring(7),StringComparison.OrdinalIgnoreCase))
                            throw new IOException("安装包校验失败，请重新下载。");
                    }
                    return true;
                });
                cancellation.ThrowIfCancellationRequested();
                return file;
            }catch{
                try{File.Delete(file);Directory.Delete(folder);}catch(IOException){}catch(UnauthorizedAccessException){}
                throw;
            }
        }
    }

    sealed class UpdateDialog : Form
    {
        readonly string settings;
        readonly Version installed;
        readonly TextBox repository=new TextBox();
        readonly Label status=new Label();
        readonly InkButton check=new InkButton{Text="检查更新"},download=new InkButton{Text="下载更新",Primary=true,Enabled=false};
        readonly ProgressBar progress=new ProgressBar();
        CancellationTokenSource operation;
        ReleaseUpdates.Update update;
        string verifiedInstaller;

        public UpdateDialog(string data,string appRoot,Version installed)
        {
            this.installed=installed;
            settings=Path.Combine(data,"update-repository.txt");
            Text="YOUKAI · 检查更新"; ClientSize=new Size(510,244); BackColor=V.Bg; ForeColor=V.Text; Font=V.Font(15);
            FormBorderStyle=FormBorderStyle.FixedDialog; StartPosition=FormStartPosition.CenterParent; MaximizeBox=MinimizeBox=false; ShowInTaskbar=false;
            Controls.Add(new Label{Text="GitHub 更新仓库",Location=new Point(22,18),AutoSize=true});
            repository.SetBounds(22,45,466,29);repository.BackColor=V.Surface;repository.ForeColor=V.Text;
            try{
                string file=File.Exists(settings)?settings:Path.Combine(appRoot,"update-repository.txt");
                if(File.Exists(file))repository.Text=File.ReadAllText(file,Encoding.UTF8).Trim();
            }catch(IOException){}catch(UnauthorizedAccessException){}
            status.SetBounds(22,88,466,56);status.ForeColor=V.Muted;
            status.Text="当前版本 "+ReleaseUpdates.DisplayVersion(installed)+"。填写公开仓库链接后检查更新。";
            if(repository.TextLength>0)status.Text="当前版本 "+ReleaseUpdates.DisplayVersion(installed)+"。";
            progress.SetBounds(22,153,466,8);progress.Visible=false;
            check.SetBounds(224,183,126,40);download.SetBounds(362,183,126,40);
            Controls.AddRange(new Control[]{repository,status,progress,check,download});
            AcceptButton=check;
            repository.TextChanged+=delegate{update=null;verifiedInstaller=null;download.Enabled=false;download.Text="下载更新";};
            check.Click+=Check;
            download.Click+=Download;
        }

        void StartOperation()
        {
            operation=new CancellationTokenSource();
            repository.Enabled=check.Enabled=download.Enabled=false;
        }

        void FinishOperation()
        {
            bool cancelled=operation.IsCancellationRequested;
            operation.Dispose(); operation=null;
            repository.Enabled=check.Enabled=true;
            download.Enabled=update!=null;
            if(cancelled)Close();
        }

        async void Check(object sender,EventArgs e)
        {
            string name;
            try{name=ReleaseUpdates.Repository(repository.Text);File.WriteAllText(settings,name,new UTF8Encoding(false));}
            catch(Exception ex){status.Text=ex.Message;return;}
            update=null;verifiedInstaller=null;download.Text="下载更新";progress.Visible=false;
            StartOperation();status.Text="正在检查 GitHub Releases…";
            try{
                var token=operation.Token;
                update=await Task.Run(()=>ReleaseUpdates.Check(name,installed,token));
                status.Text=update==null?"已是最新正式版 "+ReleaseUpdates.DisplayVersion(installed)+"。":"发现版本 "+ReleaseUpdates.DisplayVersion(update.Version)+" · "+(update.Installer.size/1048576.0).ToString("0")+" MB";
            }catch(Exception ex){ShowFailure(ex);}
            finally{FinishOperation();}
        }

        async void Download(object sender,EventArgs e)
        {
            if(verifiedInstaller!=null){
                try{Process.Start(new ProcessStartInfo(verifiedInstaller){UseShellExecute=true});Close();}
                catch(Exception ex){status.Text="无法打开安装包。"+ex.Message;}
                return;
            }
            var release=update;
            StartOperation();progress.Value=0;progress.Visible=true;status.Text="正在下载并校验安装包…";
            try{
                var token=operation.Token;
                var progressReporter=new Progress<int>(value=>progress.Value=value);
                verifiedInstaller=await Task.Run(()=>ReleaseUpdates.Download(release,progressReporter,token));
                status.Text="安装包已通过 SHA-256 校验。可以运行安装程序。";
                download.Text="运行安装包";
            }catch(Exception ex){progress.Visible=false;ShowFailure(ex);}
            finally{FinishOperation();}
        }

        void ShowFailure(Exception error)
        {
            if(operation.IsCancellationRequested)return;
            var network=error as WebException;
            var response=network==null?null:network.Response as HttpWebResponse;
            status.Text=response!=null && response.StatusCode==HttpStatusCode.NotFound
                ?"未找到公开仓库或正式 Release。请确认仓库地址和发布状态。"
                :"更新暂不可用。"+error.Message;
            if(response!=null)response.Dispose();
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if(operation!=null){e.Cancel=true;operation.Cancel();status.Text="正在取消…";}
            base.OnFormClosing(e);
        }
    }
}
