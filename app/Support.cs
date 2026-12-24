using System.Diagnostics;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

partial class Pilot {
    static class Support {
        const string KeyName="LocalPilot.Support.ipprokopiev.v1";
        const string Repo="ipprokopiev/LocalPilot";
        const string Prefix="LocalPilot diagnostics ";
        const string Marker="LPLOG1.";
        internal const string Issues="https://github.com/"+Repo+"/issues";
        static readonly string Cli=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),"GitHub CLI","gh.exe");
        internal static bool Owner {
            get {
                try{return CngKey.Exists(KeyName);}
                catch(CryptographicException){return false;}
            }
        }
        static byte[] Compress(string text){
            using var buffer=new MemoryStream();
            using(var zip=new GZipStream(buffer,CompressionLevel.Optimal,true))
                zip.Write(Encoding.UTF8.GetBytes(text));
            return buffer.ToArray();
        }
        // LPLOG1: RSA-3072/OAEP-SHA256 wrapped session key, nonce, tag, encrypted gzip.
        static string Seal(byte[] input){
            using var resource=new StreamReader(typeof(Pilot).Assembly.GetManifestResourceStream("support.pub")!);
            using var rsa=RSA.Create();
            rsa.ImportSubjectPublicKeyInfo(Convert.FromBase64String(resource.ReadToEnd()),out _);
            byte[] key=RandomNumberGenerator.GetBytes(32);
            try{
                var wrapped=rsa.Encrypt(key,RSAEncryptionPadding.OaepSHA256);
                var nonce=RandomNumberGenerator.GetBytes(12);
                byte[] tag=new byte[16],cipher=new byte[input.Length];
                using var aes=new AesGcm(key,16);
                aes.Encrypt(nonce,input,cipher,tag,Encoding.ASCII.GetBytes(Marker));
                return Marker+Convert.ToBase64String([..wrapped,..nonce,..tag,..cipher]).TrimEnd('=').Replace('+','-').Replace('/','_');
            }finally{CryptographicOperations.ZeroMemory(key);}
        }
        internal static string Open(string body){
            var token=body.Trim();
            if(token.Length>64000||!token.StartsWith(Marker,StringComparison.Ordinal))throw new InvalidDataException();
            string b64=token[Marker.Length..].Replace('-','+').Replace('_','/');
            byte[] packet=Convert.FromBase64String(b64.PadRight((b64.Length+3)/4*4,'='));
            if(packet.Length<=412)throw new InvalidDataException();
            using var cng=CngKey.Open(KeyName);
            using var rsa=new RSACng(cng);
            byte[] key=rsa.Decrypt(packet[..384],RSAEncryptionPadding.OaepSHA256);
            try{
                using var aes=new AesGcm(key,16);
                var plain=new byte[packet.Length-412];
                aes.Decrypt(packet.AsSpan(384,12),packet.AsSpan(412),packet.AsSpan(396,16),plain,Encoding.ASCII.GetBytes(Marker));
                using var data=new GZipStream(new MemoryStream(plain),CompressionMode.Decompress);
                using var output=new MemoryStream();
                byte[] block=new byte[8192];
                int n;
                while((n=data.Read(block))>0){
                    if(output.Length+n>2*1024*1024)throw new InvalidDataException();
                    output.Write(block,0,n);
                }
                return Encoding.UTF8.GetString(output.ToArray());
            }finally{CryptographicOperations.ZeroMemory(key);}
        }
        internal sealed record Packet(string Title,string Body,bool Shortened){
            internal string WebUrl=>Issues+"/new?title="+Uri.EscapeDataString(Title)+"&body="+Uri.EscapeDataString(Body);
        }
        internal static Packet Prepare(string report,bool web){
            int limit=web?5800:63000;
            var bytes=Compress(report);
            int keep=report.Length;
            bool truncated=false;
            while(Marker.Length+4*((412+bytes.Length+2)/3)>limit){
                truncated=true;
                keep=keep*3/4;
                if(keep<200)throw new InvalidDataException();
                string tail=report[^keep..];
                int line=tail.IndexOf('\n');
                if(line>=0&&line<tail.Length/2)tail=tail[(line+1)..];
                bytes=Compress("LocalPilot "+InstalledVersion.ToString(3)+" · последни събития (съкратено, UTC)\r\n"+tail);
            }
            return new(Prefix+Guid.NewGuid().ToString("N")[..10],Seal(bytes),truncated);
        }

        internal static async Task<string> Gh(string[] args,string? input=null){
            var info=new ProcessStartInfo(Cli){
                CreateNoWindow=true,UseShellExecute=false,WorkingDirectory=Path.GetDirectoryName(Cli)!,
                RedirectStandardOutput=true,RedirectStandardError=true,RedirectStandardInput=true,
                StandardInputEncoding=new UTF8Encoding(false)
            };
            info.Environment["GH_PROMPT_DISABLED"]="1";
            info.Environment["GH_HOST"]="github.com";
            info.Environment["GH_NO_UPDATE_NOTIFIER"]="1";
            foreach(var arg in args)info.ArgumentList.Add(arg);
            using var process=Process.Start(info)!;
            using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(args[0]=="release"?600:input==null?30:60));
            try{
                var output=process.StandardOutput.ReadToEndAsync();
                var errors=process.StandardError.ReadToEndAsync();
                if(input!=null)await process.StandardInput.WriteAsync(input.AsMemory(),timeout.Token);
                process.StandardInput.Close();
                await process.WaitForExitAsync(timeout.Token);
                await errors;
                if(process.ExitCode!=0)throw new IOException();
                return (await output).Trim();
            }finally{if(!process.HasExited)process.Kill(true);}
        }
        internal static async Task<string?> Account(){
            if(!File.Exists(Cli))return null;
            try{
                var login=await Gh(["api","user","--jq",".login"]);
                return Regex.IsMatch(login,@"\A[a-zA-Z0-9-]{1,39}\z")?login:null;
            }catch{return null;}
        }
        internal static Task<int> Send(Packet package)=>Post(package,Gh);
        internal static async Task<int> Post(Packet package,Func<string[],string?,Task<string>> transport){
            if(!package.Body.StartsWith(Marker,StringComparison.Ordinal)||!Regex.IsMatch(package.Title,@"\ALocalPilot diagnostics [a-f0-9]{10}\z"))
                throw new InvalidDataException();
            string url=await transport(["issue","create","--repo","github.com/"+Repo,"--title",package.Title,"--body-file","-"],package.Body);
            if(!url.StartsWith(Issues+"/",StringComparison.Ordinal)||!int.TryParse(url[(Issues.Length+1)..],out var id)||id<=0)
                throw new IOException();
            return id;
        }
        internal sealed record Ticket(int Id,string Login,string When,string Body){
            public override string ToString()=>$"#{Id}    {Login}    {When}";
        }
        internal static async Task<List<Ticket>> Inbox(){
            using var client=new HttpClient{Timeout=TimeSpan.FromSeconds(25),MaxResponseContentBufferSize=12*1024*1024};
            client.DefaultRequestHeaders.UserAgent.ParseAdd("LocalPilot/"+InstalledVersion.ToString(3));
            using var json=JsonDocument.Parse(await client.GetByteArrayAsync("https://api.github.com/repos/"+Repo+"/issues?state=all&per_page=100&sort=created&direction=desc"));
            var items=new List<Ticket>();
            foreach(var issue in json.RootElement.EnumerateArray()){
                if(issue.TryGetProperty("pull_request",out _)||issue.GetProperty("body").GetString() is not string body||
                    !body.StartsWith(Marker,StringComparison.Ordinal))continue;
                items.Add(new(issue.GetProperty("number").GetInt32(),issue.GetProperty("user").GetProperty("login").GetString()??"",
                    issue.GetProperty("created_at").GetDateTime().ToLocalTime().ToString("dd.MM.yyyy HH:mm"),body));
            }
            return items;
        }
    }
}
