using System.Text.Json;
using System.Text.Json.Nodes;

static class LoopChecks {
    [STAThread] static void Main()=>Pilot.CheckLoops();
}
partial class Pilot {
    const string BrokenField="static int value = Missing;";
    sealed class ScriptedFix:HttpMessageHandler {
        public int Proposals;
        public bool History;
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage req,CancellationToken ct){
            var body=JsonNode.Parse(await req.Content!.ReadAsStringAsync(ct))!;
            string answer="inspect the field";
            if(body["format"]!=null){
                History|=body.ToString().Contains("Prior failed approaches");
                var replacement=++Proposals switch{
                    1=>"static int value=Missing; // same",
                    2=>"static int value = Wrong + Absent;",
                    3=>"static int value = Missing; // original",
                    4=>"static int value = 42;",
                    _=>throw new Exception("extra model request "+body)
                };
                answer=JsonSerializer.Serialize(new PatchReply([new Edit(3,BrokenField,replacement)]));
            }
            return new(){Content=new StringContent(JsonSerializer.Serialize(new{message=new{content=answer},done=true})+"\n")};
        }
    }
    sealed class Offline:HttpMessageHandler {
        public int Calls;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken ct){
            Calls++;
            if(request.RequestUri!.Query.Contains("PRIVATE"))throw new Exception("private data");
            throw new HttpRequestException("offline");
        }
    }
    static void CheckLoop(bool ok,string detail){
        if(!ok)throw new Exception(detail);
        Console.WriteLine("PASS "+detail);
    }
    static async Task LoopSuite(){
        var memory=new RepairBook();
        string Code(string expression)=>"class A { void F(){ int x=0; "+expression+"; } }";
        CheckLoop(memory.Add(Code("x++"))&&!memory.Add(Code("x += 1"))&&!memory.Add(Code("x = x + 1"))&&!memory.Add(Code("++x")),"equivalent increments");
        CheckLoop(memory.Add(Code("x+=2"))&&!memory.Add(Code("x+=0x2"))&&memory.Add(Code("x--")),"numeric and distinct changes");
        CheckLoop(memory.Add(Code("var z = ++x"))&&memory.Add(Code("var z = x++")),"different side effects kept");
        var old=new TestResult(false,"","OK   A → 1\nFAIL B\nFAIL C","B",2);
        CheckLoop(RepairBook.Lost(old,new(false,"","OK   B → 2\nFAIL A","A",1))&&!RepairBook.Lost(old,new(true,"","OK   A → 1\nOK   B → 2","",0)),"protect passing cases");
        CheckLoop(RepairBook.Progress(3,3,8,2).Contains("75%")&&!RepairBook.Progress(3,0,8,2).Contains('%'),"comparable progress");
        CheckLoop(RepairBook.Delta(new(){{"A","int a=1;"},{"B","int b=1;"}},new(){{"A","int a=2;"},{"B","int b=1;"}}) is (1,1,_),"file and line delta");
        for(int i=1;i<=50;i++){
            if(memory.Verify(false,true,"")||memory.Verify(true,false,"error NETSDK1004")||
                !memory.Verify(true,i%2==0,"error CS0103")||memory.Checked!=i)throw new Exception("batch "+i);
        }
        CheckLoop(memory.Limit==50&&!memory.Verify(true,true,""),"pause at 50 verified outcomes");
        memory.Continue();
        CheckLoop(memory.Limit==100&&memory.Verify(true,true,"")&&memory.Checked==51,"continue with another 50");
        var offline=new Offline();
        using var client=new HttpClient(offline);
        var docs=new RepairDocs();
        for(int i=0;i<2;i++)CheckLoop(await docs.Find("CS0103: PRIVATE",null,_=>{},default,client)=="","offline fallback");
        CheckLoop(offline.Calls==1,"cache unavailable reference");
        if(Environment.GetEnvironmentVariable("LP_TEST_LEARN")=="1"){
            string hint=await new RepairDocs().Find("CS0103: PRIVATE",null,Console.WriteLine,default);
            CheckLoop(hint.Contains("CS0103")&&!hint.Contains("PRIVATE"),"Microsoft Learn online");
        }
        var handler=new ScriptedFix();
        var original=api;
        using var scripted=new HttpClient(handler){BaseAddress=original.BaseAddress};
        api=scripted;
        try{
            var logs=new List<string>();
            var source="class Demo\n{\n"+BrokenField+"\n[System.STAThread] static void Main() { }\n}";
            var path=await BuildProgram("test","mock",root,default,logs.Add,diagnostic:logs.Add,existingCode:source);
            CheckLoop(File.Exists(path)&&File.ReadAllText(Path.Combine(Path.GetDirectoryName(path)!,"Program.cs")).Contains("value = 42"),"compiled repaired EXE");
            CheckLoop(handler.Proposals==4&&handler.History&&logs.Any(x=>x.Contains("Връщам предишната версия")),"regression rolled back with history");
            CheckLoop(logs.Any(x=>x.Contains("2/50 · отхвърлени предложения • 2")),"two checked and two uncounted");
        }finally{api=original;}
    }
    internal static void CheckLoops(){
        ApplicationConfiguration.Initialize();
        root=Directory.CreateTempSubdirectory("LocalPilot-test-").FullName;
        try{Task.Run(LoopSuite).GetAwaiter().GetResult();}
        finally{Directory.Delete(root,true);}
    }
}
