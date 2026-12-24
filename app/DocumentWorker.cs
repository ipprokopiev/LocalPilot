using System.Diagnostics;
using System.Text;
using System.Text.Json;

partial class Pilot {
    sealed record ReadResult(DocData? Data,string? Error,byte[]? Output=null);
    sealed record WriteJob(byte[]? Source,DocPlan Plan);
    static void DocumentWorker(string ext,bool write=false){
        ReadResult result;
        try{
            if(!IsDocument("a"+ext))throw new InvalidDataException("Неподдържан формат.");
            using var input=Console.OpenStandardInput();
            using var data=new MemoryStream();
            var buffer=new byte[65536];int read;
            while((read=input.Read(buffer))>0){
                if(data.Length+read>(write?FileLimit*2:FileLimit))throw new InvalidDataException("Файлът е над 25 MB.");
                data.Write(buffer,0,read);
            }
            data.Position=0;
            if(write){
                var job=JsonSerializer.Deserialize<WriteJob>(data)??throw BadChange("Липсва задача.");
                result=new(null,null,RenderDocument(ext,job));
            }else result=new(new DocumentReader().Read(data,ext),null);
        }catch(Exception e){
            var error=e.GetType().Name.Contains("Password")||e.GetType().Name.Contains("Encrypted")?"Файлът е защитен. Избери копие без парола.":
                e is InvalidDataException && e.Message.Any(c=>c>='А'&&c<='я')?e.Message:
                "Не успях да прочета документа. Провери формата, целостта и защитата с парола.";
            result=new(null,error);
        }
        using var output=Console.OpenStandardOutput();
        JsonSerializer.Serialize(output,result);
    }
    static async Task<DocData> ExtractDocument(string file,CancellationToken ct){
        using var source=new FileStream(file,FileMode.Open,FileAccess.Read,FileShare.ReadWrite,65536,true);
        if(source.Length>FileLimit)throw new InvalidDataException("Файлът е над 25 MB.");
        return (await RunDocumentWorker(source,Path.GetExtension(file).ToLowerInvariant(),false,ct)).Data!;
    }
    static async Task<ReadResult> RunDocumentWorker(Stream source,string ext,bool write,CancellationToken ct){
        var start=new ProcessStartInfo(Environment.ProcessPath!){UseShellExecute=false,CreateNoWindow=true,RedirectStandardInput=true,
            RedirectStandardOutput=true,StandardOutputEncoding=Encoding.UTF8,WorkingDirectory=AppContext.BaseDirectory};
        if(Path.GetFileNameWithoutExtension(start.FileName).Equals("dotnet",StringComparison.OrdinalIgnoreCase))
            start.ArgumentList.Add(typeof(Pilot).Assembly.Location);
        start.ArgumentList.Add(write?"--document-write":"--document-read");
        start.ArgumentList.Add(ext);
        using var worker=Process.Start(start)??throw new IOException("Не успях да стартирам четеца.");
        using var limit=CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(TimeSpan.FromSeconds(60));
        try{
            var output=worker.StandardOutput.ReadToEndAsync(limit.Token);
            await source.CopyToAsync(worker.StandardInput.BaseStream,limit.Token);
            worker.StandardInput.Close();
            var exit=worker.WaitForExitAsync(limit.Token);
            while(!exit.IsCompleted){
                await Task.WhenAny(exit,Task.Delay(200,limit.Token));
                if(!exit.IsCompleted){
                    limit.Token.ThrowIfCancellationRequested();
                    try{
                        worker.Refresh();
                        if(worker.WorkingSet64>640L*1024*1024)throw new InvalidDataException("Недостатъчна памет за документа. Раздели го на части.");
                    }catch(InvalidOperationException)when(worker.HasExited){break;}
                    catch(System.ComponentModel.Win32Exception)when(worker.HasExited){break;}
                }
            }
            await exit;
            var raw=await output;
            if(worker.ExitCode!=0||raw=="")throw new InvalidDataException("Четецът прекъсна. Провери файла или го раздели.");
            var result=JsonSerializer.Deserialize<ReadResult>(raw);
            if(result==null||(write?result.Output==null:result.Data==null))throw new InvalidDataException(result?.Error??"Няма резултат.");
            return result;
        }catch(OperationCanceledException)when(!ct.IsCancellationRequested){throw new InvalidDataException("Четенето отне над 60 секунди. Раздели файла.");}
        finally{if(!worker.HasExited)worker.Kill(true);}
    }
}
