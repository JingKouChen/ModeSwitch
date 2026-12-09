using System;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace ModeSwitch
{
    internal sealed class UpdatePackage : IDisposable
    {
        internal const int Limit=32*1024*1024;
        internal static readonly Version Current=typeof(UpdatePackage).Assembly.GetName().Version;
        internal static readonly string Folder=Path.Combine(Path.GetDirectoryName(ConfigFile.Location),"Updates");
        internal Version Number;
        internal string Digest;
        private string file;

        internal static UpdatePackage Import(string path)
        {
            var info=new FileInfo(path);
            if (!info.Exists || info.Length<1 || info.Length>Limit) throw new InvalidDataException(L.T("更新包为空或超过 32 MB。", "The update file is empty or larger than 32 MB."));
            using (var input=info.OpenRead())
            {
                if (info.Extension.Equals(".exe",StringComparison.OrdinalIgnoreCase)) return Stage(input,null,null);
                if (!info.Extension.Equals(".zip",StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException(L.T("请选择安装 EXE 或发布 ZIP。", "Select an installer EXE or release ZIP."));
                using (var zip=new ZipArchive(input,ZipArchiveMode.Read))
                {
                    if (zip.Entries.Count>512) throw new InvalidDataException(L.T("压缩包包含过多文件。", "The archive contains too many files."));
                    var candidates=zip.Entries.Where(e=>Regex.IsMatch(e.FullName,@"\AModeSwitch-Setup-\d+\.\d+\.\d+-x64\.exe\z",RegexOptions.IgnoreCase)).ToArray();
                    if (candidates.Length!=1 || candidates[0].Length>Limit) throw new InvalidDataException(L.T("发布 ZIP 根目录应含有一个 ModeSwitch x64 安装程序。", "The release ZIP must contain one ModeSwitch x64 installer at its root."));
                    using (var entry=candidates[0].Open()) return Stage(entry,null,null);
                }
            }
        }
        internal static UpdatePackage Stage(Stream input,Version expected,string hash)
        {
            var item=new UpdatePackage();
            Directory.CreateDirectory(Folder);
            item.file=Path.Combine(Folder,Guid.NewGuid().ToString("N")+".exe");
            try
            {
                using (var output=new FileStream(item.file,FileMode.CreateNew,FileAccess.Write,FileShare.None))
                {
                    byte[] buf=new byte[32768]; int n;
                    while ((n=input.Read(buf,0,buf.Length))>0) {
                        if (output.Length+n>Limit) throw new InvalidDataException(L.T("更新包超过大小限制。", "The update exceeds the size limit."));
                        output.Write(buf,0,n);
                    }
                }
                item.Digest=Hash(item.file);
                if (hash!=null && !String.Equals(hash,item.Digest,StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException(L.T("下载文件与 GitHub 的 SHA-256 不一致。", "The file does not match the SHA-256 on GitHub."));
                var meta=FileVersionInfo.GetVersionInfo(item.file);
                if (meta.ProductName!="ModeSwitch" || meta.FileDescription!="ModeSwitch 安装程序" ||
                    !Version.TryParse(meta.FileVersion,out item.Number)) throw new InvalidDataException(L.T("无法识别此 ModeSwitch 安装程序。", "Could not recognize this ModeSwitch installer."));
                var assembly=AssemblyName.GetAssemblyName(item.file);
                if (assembly.Version!=item.Number || assembly.ProcessorArchitecture!=ProcessorArchitecture.Amd64 ||
                    (expected!=null && expected!=item.Number)) throw new InvalidDataException(L.T("安装包架构或版本不匹配。", "The installer architecture or version does not match."));
                if (item.Number<=Current) throw new InvalidDataException(L.T("已是相同或更新的版本，无需安装。", "This version or a newer version is already installed."));
                // Preserve Windows' downloaded-file prompt even when extracting an EXE from a ZIP.
                var zone=Encoding.ASCII.GetBytes("[ZoneTransfer]\r\nZoneId=3\r\n");
                if (!WriteZone(item.file,zone)) throw new IOException(L.T("无法在更新缓存中保留 Windows 下载文件标记。", "Could not preserve the Windows download marker."));
                return item;
            } catch { item.Dispose(); throw; }
        }
        [System.Runtime.InteropServices.DllImport("kernel32.dll",CharSet=System.Runtime.InteropServices.CharSet.Unicode,SetLastError=true)]
        private static extern Microsoft.Win32.SafeHandles.SafeFileHandle CreateFile(string path,uint access,uint share,IntPtr attributes,uint mode,uint flags,IntPtr template);
        private static bool WriteZone(string path,byte[] zone)
        {
            using (var h=CreateFile(path+":Zone.Identifier",0x40000000,1,IntPtr.Zero,2,0x80,IntPtr.Zero))
            {
                if (h.IsInvalid) return false;
                using (var f=new FileStream(h,FileAccess.Write)) f.Write(zone,0,zone.Length);
                return true;
            }
        }
        internal static string Hash(string path)
        { using (var h=SHA256.Create()) using (var f=File.OpenRead(path)) return BitConverter.ToString(h.ComputeHash(f)).Replace("-","").ToLowerInvariant(); }
        internal void Launch(bool reopen)
        {
            if (file==null || Hash(file)!=Digest) throw new InvalidDataException(L.T("已准备的更新文件发生变化，请重新导入。", "The staged update changed. Import it again."));
            using (var p=Process.GetCurrentProcess())
            using (var child=Process.Start(new ProcessStartInfo(file,(reopen?"--apply-update ":"--auto-update ")+p.Id) {UseShellExecute=true}))
                if (child==null) throw new IOException(L.T("无法启动安装程序。", "Could not start the installer."));
            file=null;
        }
        internal static void CleanOld()
        {
            try {
                if (!Directory.Exists(Folder)) return;
                foreach (var f in new DirectoryInfo(Folder).EnumerateFiles("*.exe"))
                    if (Regex.IsMatch(f.Name,@"\A[a-f0-9]{32}\.exe\z") && f.LastWriteTimeUtc<DateTime.UtcNow.AddDays(-2)) Delete(f.FullName);
            } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
        private static void Delete(string p) { try {File.Delete(p);} catch(IOException){} catch(UnauthorizedAccessException){} }
        public void Dispose() { if (file!=null) Delete(file); file=null; }
    }

    internal sealed class ReleaseAsset { public string name {get;set;} public string digest {get;set;} public long size {get;set;} }
    internal sealed class ReleaseInfo { public string tag_name {get;set;} public bool draft {get;set;} public bool prerelease {get;set;} public ReleaseAsset[] assets {get;set;} }
    internal static class GitHubUpdate
    {
        internal const string Repo="JingKouChen/ModeSwitch";
        private const long PublisherId=144405556;
        internal sealed class OwnerInfo { public long id {get;set;} }
        internal sealed class RepositoryInfo { public string full_name {get;set;} public OwnerInfo owner {get;set;} }
        internal static string CheckPublisher(RepositoryInfo repo)
        {
            if (repo==null || repo.owner==null || repo.owner.id!=PublisherId ||
                !Regex.IsMatch(repo.full_name??"", @"\A[A-Za-z0-9-]+/[A-Za-z0-9._-]+\z"))
                throw new InvalidDataException(L.T("无法核对 GitHub 发布者身份。", "Could not verify the GitHub publisher."));
            return repo.full_name;
        }
        private sealed class MissingRelease : IOException
        { internal MissingRelease() : base(L.T("GitHub 上暂时没有可读取的公开发行版。仍可拖入本地更新包。", "A public GitHub release is not available. You can still drop a local update file.")) {} }
        internal static ReleaseAsset FindAsset(ReleaseInfo release,out Version number)
        {
            number=null;
            if (release==null || release.draft || release.prerelease || !Regex.IsMatch(release.tag_name??"",@"\Av\d+\.\d+\.\d+\z") ||
                !Version.TryParse(release.tag_name.Substring(1)+".0",out number)) throw new InvalidDataException(L.T("未找到可识别的正式版。", "No recognized stable release was found."));
            if (number<=UpdatePackage.Current) return null;
            string name="ModeSwitch-Setup-"+number.ToString(3)+"-x64.exe";
            var choices=(release.assets??new ReleaseAsset[0]).Where(a=>a!=null && a.name==name).ToArray();
            if (choices.Length!=1 || choices[0].size<=0 || choices[0].size>UpdatePackage.Limit ||
                !Regex.IsMatch(choices[0].digest??"", @"\Asha256:[a-fA-F0-9]{64}\z")) throw new InvalidDataException(L.T("该发行版缺少安装包或 SHA-256 校验值。", "The release is missing the installer or its SHA-256."));
            return choices[0];
        }
        internal static async Task<UpdatePackage> Download()
        {
            using (var client=new HttpClient(new HttpClientHandler { AllowAutoRedirect=false, SslProtocols=System.Security.Authentication.SslProtocols.Tls12 }))
            {
                client.DefaultRequestHeaders.UserAgent.ParseAdd("ModeSwitch/"+UpdatePackage.Current.ToString(3));
                client.MaxResponseContentBufferSize=UpdatePackage.Limit; client.Timeout=TimeSpan.FromSeconds(35);
                var repository=await Get(client,new Uri("https://api.github.com/repos/"+Repo)).ConfigureAwait(false);
                var serializer=new JavaScriptSerializer();
                string canonical=CheckPublisher(serializer.Deserialize<RepositoryInfo>(Encoding.UTF8.GetString(repository)));
                var json=await Get(client,new Uri("https://api.github.com/repos/"+canonical+"/releases/latest")).ConfigureAwait(false);
                if (json.Length>2097152) throw new InvalidDataException(L.T("发布信息过大。", "Release metadata is too large."));
                var release=new JavaScriptSerializer().Deserialize<ReleaseInfo>(Encoding.UTF8.GetString(json));
                Version version; var asset=FindAsset(release,out version);
                if (asset==null) return null;
                var bytes=await Get(client,new Uri("https://github.com/"+canonical+"/releases/download/"+release.tag_name+"/"+asset.name)).ConfigureAwait(false);
                if (bytes.LongLength!=asset.size) throw new InvalidDataException(L.T("下载不完整。", "The download is incomplete."));
                using (var input=new MemoryStream(bytes,false)) return UpdatePackage.Stage(input,version,asset.digest.Substring(7));
            }
        }
        private static async Task<byte[]> Get(HttpClient client,Uri uri)
        {
            for (int i=0;i<5;i++)
            {
                using (var response=await client.GetAsync(uri).ConfigureAwait(false))
                {
                    if ((int)response.StatusCode>=300 && (int)response.StatusCode<400 && response.Headers.Location!=null)
                    {
                        uri=new Uri(uri,response.Headers.Location);
                        if (uri.Scheme!="https" || !uri.IsDefaultPort || uri.UserInfo!="" ||
                            !(uri.Host=="github.com" || uri.Host=="api.github.com" || uri.Host.EndsWith(".githubusercontent.com",StringComparison.OrdinalIgnoreCase)))
                            throw new InvalidDataException(L.T("发行版返回了意外下载地址。", "The release returned an unexpected download URL."));
                        continue;
                    }
                    if (response.StatusCode==HttpStatusCode.NotFound) throw new MissingRelease();
                    response.EnsureSuccessStatusCode();
                    return await response.Content.ReadAsByteArrayAsync().ConfigureAwait(false);
                }
            }
            throw new InvalidDataException(L.T("重定向次数过多。", "Too many redirects."));
        }
    }
}
