using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

static class McpChecks {
    public static string Reply(string line){
        var m=JsonNode.Parse(line)!;
        if(m["id"]==null)return "";
        if(m["method"]?.ToString() is not ("initialize" or "tools/list" or "tools/call"))
            return JsonSerializer.Serialize(new{jsonrpc="2.0",id=m["id"],error=new{code=-32601,message="Method not found"}});
        object data=m["method"]!.ToString() switch{
            "initialize"=>new{protocolVersion="2025-11-25",capabilities=new{tools=new{}},serverInfo=new{name="local-test",version="1.0"}},
            "tools/list"=>new{tools=new[]{"multiply","sum"}.Select(op=>new{name=op,description=op=="sum"?"Събира две цели числа.":"Умножава две цели числа.",inputSchema=new{type="object",properties=new{a=new{type="integer"},b=new{type="integer"}},required=new[]{"a","b"},additionalProperties=false}}).ToArray()},
            "tools/call" when m["params"]!["name"]!.ToString()=="multiply"=>new{content=new[]{new{type="text",text="Произведение "+(m["params"]!["arguments"]!["a"]!.GetValue<int>()*m["params"]!["arguments"]!["b"]!.GetValue<int>())}}},
            "tools/call"=>new{content=new[]{new{type="text",text="Сума "+(m["params"]!["arguments"]!["a"]!.GetValue<int>()+m["params"]!["arguments"]!["b"]!.GetValue<int>())}}},
            _=>new{}
        };
        return JsonSerializer.Serialize(new{jsonrpc="2.0",id=m["id"],result=data});
    }
    [STAThread] static void Main(string[] args){
        if(args is ["--mcp-test"]){
            while(Console.ReadLine() is {} line){var result=Reply(line);if(result!="")Console.WriteLine(result);}
            return;
        }
        ApplicationConfiguration.Initialize();Pilot.TestMcp();
    }
}
partial class Pilot {
    internal static void TestMcp(){
        root=Directory.CreateTempSubdirectory("LP-MCP-").FullName;
        using var form=new Pilot();Exception? error=null;
        static void Check(bool success,string label){
            if(!success)throw new Exception(label);
            Console.WriteLine("PASS "+label);
        }
        form.Shown+=async(_,_)=>{
            try{
                await Task.Delay(3000);form.detect.Stop();form.resourceClock.Stop();
                form.ClearChat();form.save.Checked=true;form.SetAutonomy(Autonomy.Standard);
                using var free=new TcpListener(IPAddress.Loopback,0);
                free.Start();int port=((IPEndPoint)free.LocalEndpoint).Port;free.Stop();
                using var http=new HttpListener();
                var url=$"http://127.0.0.1:{port}/mcp/";
                http.Prefixes.Add(url);http.Start();
                int calls=0,connections=0;
                async Task Serve(){
                    while(http.IsListening){
                        var c=await http.GetContextAsync();
                        var resp=c.Response;
                        if(c.Request.HttpMethod!="POST"){resp.StatusCode=405;resp.Close();continue;}
                        using var reader=new StreamReader(c.Request.InputStream);
                        string body=await reader.ReadToEndAsync();
                        var method=JsonNode.Parse(body)!["method"]!.ToString();
                        if(method=="tools/call")calls++;
                        if(method=="initialize")connections++;
                        var reply=McpChecks.Reply(body);
                        resp.ContentType="application/json";
                        if(reply=="")resp.StatusCode=202;
                        resp.Close(Encoding.UTF8.GetBytes(reply),false);
                    }
                }
                var serving=Serve();
                var local=new McpHost("calc",false,url,[],true);
                var stdio=new McpHost("stdio",true,Path.Combine(AppContext.BaseDirectory,"LocalPilot.exe"),["--mcp-test"],true);
                LocalStore.Write(McpPath,new[]{local,stdio,local with{Name="off",Enabled=false}});
                Check(ReadMcp().Count==3,"saved servers");
                foreach(var invalid in new[]{local with{Address="http://example.org/mcp"},local with{Address="https://example.org/?secret=1"},stdio with{Address="relative.exe"}}){
                    try{CheckMcpHost(invalid);throw new Exception("accepted invalid server");}catch(InvalidDataException){Check(true,"invalid configuration blocked");}
                }
                bool connect=true,invoke=true;int approvals=0;
                using var timer=new System.Windows.Forms.Timer{Interval=120};
                timer.Tick+=(_,_)=>{
                    foreach(var dialog in form.OwnedForms.OfType<Sheet>()){
                        if(dialog.Text.StartsWith("MCP ·")){
                            using var screen=new Bitmap(dialog.Width,dialog.Height);dialog.DrawToBitmap(screen,dialog.ClientRectangle);
                            screen.Save(Path.Combine(AppContext.BaseDirectory,"mcp.png"),System.Drawing.Imaging.ImageFormat.Png);
                            dialog.DialogResult=DialogResult.Cancel;continue;
                        }
                        bool execution=dialog.Text=="Да изпълня ли инструмента?";
                        if(execution)approvals++;
                        dialog.DialogResult=(execution?invoke:connect)?DialogResult.OK:DialogResult.Cancel;
                    }
                };
                timer.Start();
                async Task Send(string q){
                    form.input.Text=q;await form.Run();
                    if(serving.IsFaulted)await serving;
                    Console.WriteLine(form.log.Text[^Math.Min(form.log.TextLength,180)..]);
                }
                await Send("/mcp");Check(File.Exists(Path.Combine(AppContext.BaseDirectory,"mcp.png")),"open settings");
                await Send("/mcp off");Check(connections==0,"disabled server");
                form.SetAutonomy(Autonomy.Observe);await Send("/mcp calc");Check(connections==0,"observe");
                form.SetAutonomy(Autonomy.Standard);connect=false;await Send("/mcp calc");Check(connections==0,"decline connection");
                connect=true;await Send("/mcp calc");
                Check(connections==1&&calls==0&&form.history.Last().content.Contains("sum"),"HTTP tools/list");
                await Send("/mcp calc sum {\"a\":2}");
                await Send("/mcp calc sum {\"a\":true,\"b\":3}");
                await Send("/mcp calc unknown {}");
                Check(calls==0&&approvals==0,"reject missing, wrong type and unknown tool");
                invoke=false;await Send("/mcp calc sum {\"a\":2,\"b\":3}");
                Check(calls==0&&approvals==1,"decline tools/call");
                invoke=true;await Send("/mcp calc sum {\"a\":2,\"b\":3}");
                Check(calls==1&&form.history.Last().content.Contains("Сума 5")&&form.history.Last().KnowledgeOnly,"HTTP tools/call, isolated history");
                await Send("/mcp stdio sum {\"a\":20,\"b\":22}");
                Check(form.history.Last().content.Contains("Сума 42"),"stdio tools/call");
                if(Environment.GetEnvironmentVariable("LP_TEST_MODEL") is {} modelId){
                    form.model.SelectedItem=modelId;
                    await Send("/mcp calc ? Събери числата 17 и 25.");
                    Check(calls==2&&form.history.Last().content.Contains("Сума 42"),"real Ollama selects and invokes after confirmation");
                }
                http.Stop();
                try{await serving;}catch(HttpListenerException){}catch(ObjectDisposedException){}
            }catch(Exception e){error=e;}finally{form.Close();}
        };
        Application.Run(form);if(error!=null)throw new Exception("MCP tests",error);
    }
}
