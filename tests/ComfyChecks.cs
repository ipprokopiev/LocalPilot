using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json.Nodes;

static class ComfyChecks {
    [STAThread] static void Main(){
        ApplicationConfiguration.Initialize();Pilot.TestComfy();
    }
}
partial class Pilot {
    internal static void TestComfy(){
        root=Directory.CreateTempSubdirectory("LP-Comfy-test-").FullName;
        using var form=new Pilot();Exception? error=null;
        static void Check(bool success,string label){
            if(!success)throw new Exception(label);
            Console.WriteLine("PASS "+label);
        }
        form.Shown+=async(_,_)=>{
            try{
                await Task.Delay(2800);form.detect.Stop();form.resourceClock.Stop();
                form.ClearChat();form.save.Checked=true;
                form.SetAutonomy(Autonomy.Standard);
                using var free=new TcpListener(IPAddress.Loopback,0);
                free.Start();int port=((IPEndPoint)free.LocalEndpoint).Port;free.Stop();
                using var server=new HttpListener();
                server.Prefixes.Add($"http://127.0.0.1:{port}/");server.Start();
                using var fixture=new Bitmap(65,49);using var bytes=new MemoryStream();
                fixture.Save(bytes,System.Drawing.Imaging.ImageFormat.Png);
                JsonNode? graph=null;
                int calls=0,polls=0;string upload="",mode="",queue="";
                async Task Serve(){
                    while(server.IsListening){
                        var c=await server.GetContextAsync();
                        calls++;string result="{}";
                        var req=c.Request;string path=req.Url!.AbsolutePath;
                        using var reader=new StreamReader(req.InputStream,Encoding.Latin1);
                        string body=await reader.ReadToEndAsync();
                        switch(path){
                            case "/object_info/CheckpointLoaderSimple":
                                result="""{"CheckpointLoaderSimple":{"input":{"required":{"ckpt_name":[["local.safetensors"],{}]}}}}""";break;
                            case "/upload/image":
                                upload=System.Text.RegularExpressions.Regex.Match(body,@"LP-[a-f0-9]{32}\.png").Value;
                                result="{\"name\":\""+upload+"\",\"subfolder\":\"\",\"type\":\"input\"}";break;
                            case "/prompt":
                                graph=JsonNode.Parse(Encoding.UTF8.GetString(Encoding.Latin1.GetBytes(body)))!["prompt"];
                                polls=0;result="""{"prompt_id":"local-test"}""";break;
                            case "/history/local-test":
                                polls++;
                                if(mode=="wait"||polls==1)break;
                                result=mode=="error"?"""{"local-test":{"status":{"status_str":"error"}}}""":
                                    """{"local-test":{"outputs":{"7":{"images":[{"filename":"LocalPilot_00001_.png","subfolder":"","type":"output"}]}}}}""";
                                if(mode=="bad")result=result.Replace("LocalPilot_","LocalPilot/../");
                                break;
                            case "/queue":queue=body;break;
                            case "/view":result="";break;
                            default:c.Response.StatusCode=400;break;
                        }
                        c.Response.ContentType=result==""?"image/png":"application/json";
                        c.Response.Close(result==""?bytes.ToArray():Encoding.UTF8.GetBytes(result),false);
                    }
                }
                var serving=Serve();
                async Task Send(string q){form.input.Text=q;await form.Run();if(serving.IsFaulted)await serving;}
                await Send("/comfy test");
                Check(calls==0&&!form.comfy.Enabled,"disabled by default");
                var options=new ComfyOptions(true,port,"local.safetensors",512,768,20,45,"blur",42);
                form.SaveComfy(options);form.comfy=new();form.LoadComfy();
                Check(form.comfy==options,"persist settings");
                using(var dialogTimer=new System.Windows.Forms.Timer{Interval=200}){
                    int ticks=0;
                    bool connected=false;
                    dialogTimer.Tick+=(_,_)=>{
                        if(form.OwnedForms.OfType<Sheet>().FirstOrDefault(d=>d.Text=="ComfyUI") is not {} d)return;
                        if(++ticks==1)d.Controls.OfType<Button>().Single(b=>b.Text=="Провери връзката").PerformClick();
                        if(ticks>1&&d.Controls.OfType<Label>().Any(l=>l.Text.StartsWith("Свързан"))){
                            connected=true;
                            using var screen=new Bitmap(d.Width,d.Height);d.DrawToBitmap(screen,d.ClientRectangle);
                            screen.Save(Path.Combine(AppContext.BaseDirectory,"settings.png"),System.Drawing.Imaging.ImageFormat.Png);
                            d.Controls.OfType<Button>().Single(b=>b.Text=="Запази").PerformClick();
                        }else if(ticks>45)d.Close();
                    };
                    dialogTimer.Start();form.ShowComfy(form);dialogTimer.Stop();
                    Check(connected&&form.comfy==options,"settings dialog and connection");
                    calls=0;
                }
                if(!form.model.Items.Contains(AutoId))form.model.Items.Add(AutoId);
                form.model.SelectedItem=AutoId;
                form.SetAutonomy(Autonomy.Observe);await Send("/comfy test");
                Check(calls==0,"observation blocked");form.SetAutonomy(Autonomy.Standard);
                Check(form.UseComfy("нарисувай котка"),"natural generation");
                form.assignments[Job.Image]="SD • test";
                Check(!form.UseComfy("/image cat")&&form.UseComfy("/comfy cat"),"respect explicit SD role");
                form.assignments.Remove(Job.Image);
                await Send("/image Синьо небе");
                Check(graph?["2"]?["inputs"]?["text"]?.ToString()=="Синьо небе","UTF-8 prompt");
                Check(graph!["4"]!["class_type"]!.ToString()=="EmptyLatentImage"&&graph["5"]!["inputs"]!["seed"]!.GetValue<int>()==42&&graph["4"]!["inputs"]!["width"]!.GetValue<int>()==512,"generation graph");
                string path=form.history.Last().Document!;
                Check(WrittenFile(path)&&polls==2&&form.active==null,"poll and save PNG");
                form.DocumentAction("editDoc",form.docActions.Single().Key);
                Check(form.photo!=null&&form.input.Text=="/img2img ","edit from chat");
                Check(form.UseComfy("смени фона на снимката")&&!form.UseComfy("какво има на снимката?"),"edit versus vision");
                await Send("/img2img green background");
                Check(graph!["4"]!["class_type"]!.ToString()=="VAEEncode"&&graph["8"]!["inputs"]!["image"]!.ToString()==upload&&upload!=""&&graph["5"]!["inputs"]!["denoise"]!.GetValue<double>()==0.45,"upload and edit graph");
                Check(form.photo==null&&form.history.Last().Document!=path&&File.Exists(path),"separate output");
                int count=form.history.Count;
                form.AttachPicture(bytes.ToArray(),"test.png");
                foreach(var failure in new[]{"error","bad"}){
                    mode=failure;await Send("/img2img test");
                    Check(form.history.Count==count&&form.photo!=null&&form.active==null,"keep source on "+mode);
                }
                mode="wait";polls=0;var run=Send("/img2img test");
                for(int i=0;i<60&&polls==0;i++)await Task.Delay(50);
                form.active?.Cancel();await run;
                Check(queue.Contains("local-test")&&!queue.Contains("clear")&&form.history.Count==count,"cancel only own job");
                server.Stop();
                try{await serving;}catch(HttpListenerException){}catch(ObjectDisposedException){}
            }catch(Exception e){error=e;}finally{form.Close();}
        };
        Application.Run(form);if(error!=null)throw new Exception("ComfyUI tests",error);
    }
}
