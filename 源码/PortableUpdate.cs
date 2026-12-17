// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;

namespace EpsReader
{
    // Opt-in portable channel. All state changes run on the WPF dispatcher.
    internal static class PortableUpdate
    {
        const string Api = "https://api.github.com/repos/AidenGlow/EPS-Figure-Studio/releases/latest";
        const string Asset = "EPS-Figure-Studio-Windows-x64.exe";
        const string LegacyAsset = "EPS-Reader-Windows-x64.exe";
        const string Releases = "https://github.com/AidenGlow/EPS-Figure-Studio/releases";
        const string StoreLink = "ms-windows-store://pdp/?productid=9NL3NT25GMFN";
        const int Limit = 256*1024*1024;
        static readonly string Exe=Assembly.GetExecutingAssembly().Location;
        internal static readonly Version Current=VersionOf(Exe);
        [DllImport("kernel32.dll",CharSet=CharSet.Unicode)]
        static extern int GetCurrentPackageFullName(ref int length,IntPtr name);
        static bool Packaged(){
            int length=0;
            try{return GetCurrentPackageFullName(ref length,IntPtr.Zero)!=15700;}
            catch(EntryPointNotFoundException){return false;}
        }
        static readonly bool Store=Packaged();
        internal sealed class Release {
            public string tag_name { get; set; }
            public string body { get; set; }
            public bool draft { get; set; }
            public bool prerelease { get; set; }
            public AssetInfo[] assets { get; set; }
        }
        internal sealed class AssetInfo {
            public string name { get; set; }
            public string digest { get; set; }
            public string state { get; set; }
            public long size { get; set; }
        }
        static Version VersionOf(string path){
            var v=FileVersionInfo.GetVersionInfo(path);
            return new Version(v.FileMajorPart,v.FileMinorPart,v.FileBuildPart,v.FilePrivatePart);
        }
        internal static Version ParseTag(string tag){
            if(!Regex.IsMatch(tag??"", @"^v[0-9]{1,5}(?:[.][0-9]{1,5}){2,3}$"))throw new InvalidDataException();
            var v=new Version(tag.Substring(1));
            return new Version(v.Major,v.Minor,v.Build,Math.Max(0,v.Revision));
        }
        internal static Release Parse(string text){
            var r=new JavaScriptSerializer().Deserialize<Release>(text);
            if(r==null || r.prerelease || r.draft)throw new InvalidDataException();
            ParseTag(r.tag_name);
            return r;
        }
        static AssetInfo Select(Release r){
            var files=r.assets??new AssetInfo[0];
            var a=files.SingleOrDefault(x=>x.name==Asset && x.state=="uploaded")
                ?? files.SingleOrDefault(x=>x.name==LegacyAsset && x.state=="uploaded");
            if(a==null || a.size<=0 || a.size>Limit ||
               !Regex.IsMatch(a.digest??"","^sha256:[0-9a-fA-F]{64}$"))throw new InvalidDataException();
            return a;
        }
        static string Hash(Stream input){
            using(var sha=SHA256.Create())
                return "sha256:"+BitConverter.ToString(sha.ComputeHash(input)).Replace("-","").ToLowerInvariant();
        }
        internal static void Verify(string path,AssetInfo a,Version expected){
            using(var f=File.OpenRead(path)){
                if(f.Length!=a.size || !string.Equals(Hash(f),a.digest,StringComparison.OrdinalIgnoreCase) ||
                   VersionOf(path)!=expected)throw new InvalidDataException();
            }
        }
        // A candidate is always created beside this executable, never at a path from JSON.
        // Restart at the official URL for every attempt. Signed redirect URLs can expire.
        static async Task Transfer(HttpClient client, Uri origin, FileStream dest, long size, CancellationToken token){
            var url=origin;
            for(int step=0;step<4;step++){
                using(var request=new HttpRequestMessage(HttpMethod.Get,url)){
                    if(dest.Position>0)request.Headers.Range=new System.Net.Http.Headers.RangeHeaderValue(dest.Position,null);
                    using(var reply=await client.SendAsync(request,HttpCompletionOption.ResponseHeadersRead,token).ConfigureAwait(false)){
                        int code=(int)reply.StatusCode;
                        if(code>=300 && code<400){
                            if(reply.Headers.Location==null)throw new InvalidDataException();
                            url=new Uri(url,reply.Headers.Location);
                            if(url.Scheme!="https"||!url.IsDefaultPort||url.UserInfo!=""||
                               !(url.Host=="github.com"||url.Host=="release-assets.githubusercontent.com"||
                                 url.Host=="objects.githubusercontent.com"))throw new InvalidDataException();
                            continue;
                        }
                        if(code==408 || code==429 || code>=500)throw new HttpRequestException();
                        var headers=reply.Content.Headers;
                        if(code==206){
                            var range=headers.ContentRange;
                            if(range==null || range.Unit!="bytes" || range.From!=dest.Position ||
                               range.To!=size-1 || range.Length!=size)throw new InvalidDataException();
                        }else if(code==200){
                            // A server may ignore Range. Never append a complete response.
                            if(dest.Position!=0){dest.SetLength(0);dest.Position=0;}
                        }else throw new InvalidDataException();
                        if(headers.ContentLength.HasValue && headers.ContentLength.Value!=size-dest.Position)
                            throw new InvalidDataException();
                        using(var input=await reply.Content.ReadAsStreamAsync().ConfigureAwait(false))
                        using(var idle=CancellationTokenSource.CreateLinkedTokenSource(token))
                        using(idle.Token.Register(()=>input.Dispose())){
                            var buffer=new byte[65536];
                            while(dest.Position<size){
                                idle.CancelAfter(TimeSpan.FromSeconds(45));
                                int n=await input.ReadAsync(buffer,0,buffer.Length,idle.Token).ConfigureAwait(false);
                                idle.CancelAfter(Timeout.Infinite);
                                if(n==0)throw new EndOfStreamException();
                                if(dest.Position+n>size)throw new InvalidDataException();
                                await dest.WriteAsync(buffer,0,n,token).ConfigureAwait(false);
                            }
                        }
                        return;
                    }
                }
            }
            throw new InvalidDataException();
        }
        static async Task Download(HttpClient client,Release r,string path,CancellationToken token){
            var a=Select(r);
            var url=new Uri(Releases+"/download/"+r.tag_name+"/"+a.name);
            token.ThrowIfCancellationRequested();
            using(var dest=new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.Delete,65536,true)){
                for(int attempt=0;;attempt++){
                    token.ThrowIfCancellationRequested();
                    try{
                        await Transfer(client,url,dest,a.size,token).ConfigureAwait(false);
                        break;
                    }catch(Exception ex){
                        token.ThrowIfCancellationRequested();
                        if(attempt>=3 || !(ex is IOException || ex is HttpRequestException ||
                            ex is OperationCanceledException || ex is ObjectDisposedException || ex is WebException))throw;
                    }
                    await Task.Delay(1000<<attempt,token).ConfigureAwait(false);
                }
            }
            token.ThrowIfCancellationRequested();
            Verify(path,a,ParseTag(r.tag_name));
        }
        static string T(string cn,string en){return Language.T(cn,en);}
        static string stage, candidate;
        static Release found;
        static CancellationTokenSource active;
        static event Action Changed;
        static bool closing,failed,started;
        static bool Enabled{get{return !Store && DpiOptions.UpdateValue("AutoUpdate")==1;}}
        static void Notify(){if(Changed!=null)Changed();}
        static void Clean(string path){
            if(path==null)return;
            try{File.Delete(path);}catch(IOException){}catch(UnauthorizedAccessException){}
        }
        static async Task Check(bool install,bool automatic){
            if(Store||active!=null||closing||stage!=null)return;
            var cancel=active=new CancellationTokenSource();
            var token=cancel.Token;
            failed=false;Notify();
            try{
                ServicePointManager.SecurityProtocol|=SecurityProtocolType.Tls12;
                using(var client=new HttpClient(new HttpClientHandler{AllowAutoRedirect=false,UseCookies=false})){
                    client.Timeout=TimeSpan.FromSeconds(20);
                    client.MaxResponseContentBufferSize=1048576;
                    client.DefaultRequestHeaders.UserAgent.ParseAdd("AidenGlow-SciView/"+Current.ToString(3));
                    using(var reply=await client.GetAsync(Api,token)){
                        reply.EnsureSuccessStatusCode();
                        found=Parse(await reply.Content.ReadAsStringAsync());
                    }
                    token.ThrowIfCancellationRequested();
                    if(install && ParseTag(found.tag_name)>Current){
                        candidate=Exe+"."+Guid.NewGuid().ToString("N")+".part";
                        var path=candidate;
                        await Task.Run(()=>Download(client,found,path,token),token);
                        token.ThrowIfCancellationRequested();
                        stage=candidate;candidate=null;
                    }
                    if(automatic)DpiOptions.Remember("UpdateDay",Day());
                }
            }catch(Exception){failed=!closing && !token.IsCancellationRequested;}
            finally{Clean(candidate);candidate=null;active=null;cancel.Dispose();Notify();}
        }
        static int Day(){return (int)(DateTime.UtcNow.Ticks/TimeSpan.TicksPerDay);}
        public static async void Start(Window owner){
            if(Store||started)return;
            started=true;
            while(!closing){
                await Task.Delay(TimeSpan.FromSeconds(5));
                if(closing||!owner.IsVisible)return;
                if(Enabled && DpiOptions.UpdateValue("UpdateDay")!=Day())await Check(true,true);
                await Task.Delay(TimeSpan.FromHours(24));
            }
        }
        internal static string Replace(string exe,string path,Release r){
            var version=ParseTag(r.tag_name);
            if(version<=VersionOf(exe))throw new InvalidDataException();
            string backup=exe+"."+Guid.NewGuid().ToString("N")+".previous";
            using(var locked=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read|FileShare.Delete)){
                Verify(path,Select(r),version);
                // Windows may deny ReplaceFile on a mapped image. Rename it
                // without modifying its contents, then promote the locked file.
                File.Move(exe,backup);
                try { File.Move(path,exe); }
                catch { if(!File.Exists(exe))File.Move(backup,exe); throw; }
            }
            return backup;
        }
        public static void Finish(){
            closing=true;
            if(active!=null)active.Cancel();
            Clean(candidate);
            if(Store||stage==null)return;
            try{
                using(var gate=new FileStream(Exe+".update.lock",FileMode.CreateNew,FileAccess.Write,
                      FileShare.None,1,FileOptions.DeleteOnClose)){
                    if(VersionOf(Exe)!=Current)throw new IOException();
                    Replace(Exe,stage,found);
                }
            }catch(Exception){
                MessageBox.Show(T("未能安装更新。请关闭其他窗口，确认程序目录可写后重试。","Update could not be installed. Close other copies and check folder permissions."),"EPS Figure Studio");
            }finally{Clean(stage);}
        }
        public static void Bind(Window window){
            var enabled=(CheckBox)window.FindName("AutoUpdate");
            var check=(Button)window.FindName("CheckUpdate");
            var install=(Button)window.FindName("InstallUpdate");
            var link=(Button)window.FindName("Releases");
            var cancel=(Button)window.FindName("CancelUpdate");
            var info=(TextBlock)window.FindName("UpdateInfo");
            var notes=(TextBox)window.FindName("Notes");
            link.Click+=delegate{
                try{Process.Start(new ProcessStartInfo(Store?StoreLink:Releases+"/latest"){UseShellExecute=true});}
                catch(Exception ex){info.Text=ex.Message;}
            };
            if(Store){
                enabled.Visibility=check.Visibility=Visibility.Collapsed;
                link.Content="Microsoft Store ↗";
                info.Text=T("由 Microsoft Store 管理更新。","Updates are managed by Microsoft Store.");
                return;
            }
            enabled.IsChecked=Enabled;
            Action show=delegate{
                bool newer=found!=null && ParseTag(found.tag_name)>Current;
                check.IsEnabled=active==null && stage==null;
                cancel.Visibility=stage==null && active==null?Visibility.Collapsed:Visibility.Visible;
                install.Visibility=newer && check.IsEnabled ? Visibility.Visible:Visibility.Collapsed;
                notes.Text=newer ? found.body??"" : "";
                notes.Visibility=notes.Text.Length>0?Visibility.Visible:Visibility.Collapsed;
                info.Text=active!=null?T("正在检查或下载更新…","Checking or downloading updates…"):
                    stage!=null?found.tag_name+T(" 已验证，正常退出后安装。"," verified. Installs on exit."):
                    failed?T("更新失败，请检查网络、文件校验信息和目录权限。","Update failed. Check your connection, release checksum and folder permissions."):
                    found==null?T("从 GitHub 获取正式版，校验后退出时安装。不会上传图片。","Get stable releases from GitHub. Verified updates install on exit. Images stay local."):
                    newer?T("发现新版 ","Update available ")+found.tag_name:
                    Current==ParseTag(found.tag_name)?T("已是最新版本。","Up to date."):
                    T("本地版本较新，GitHub 当前为 ","Local build is newer. GitHub version ")+found.tag_name;
            };
            Changed+=show;show();
            window.Closed+=delegate{Changed-=show;};
            check.Click+=async delegate{await Check(false,false);};
            install.Click+=async delegate{await Check(true,false);};
            cancel.Click+=delegate{if(active!=null)active.Cancel();Clean(stage);stage=null;Notify();};
            enabled.Click+=async delegate{
                bool on=enabled.IsChecked==true;
                DpiOptions.Remember("AutoUpdate",on?1:0);
                if(!on){
                    if(active!=null)active.Cancel();
                    Clean(stage);stage=null;Notify();
                }else await Check(true,true);
            };
        }
    }
}
