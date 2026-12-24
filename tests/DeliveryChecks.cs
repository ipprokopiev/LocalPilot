using System.Text.Json;
using System.Reflection;
static class DeliveryChecks {
    static async Task Main(){
        await Pilot.DeliveryTest();
    }
}
partial class Pilot {
    sealed class ExampleHandler:HttpMessageHandler {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage req,CancellationToken ct){
            var response="""{"cases":[{"input":"6","match":"number","expected":"12"},{"input":"-2","match":"number","expected":"-4"}]}""";
            return Task.FromResult(new HttpResponseMessage{Content=new StringContent(JsonSerializer.Serialize(new{message=new{content=response},done=true})+"\n")});
        }
    }
    static void CheckDelivery(bool ok,string text){
        if(!ok)throw new Exception(text);
        Console.WriteLine("PASS "+text);
    }
    internal static async Task DeliveryTest(){
        root=Directory.CreateTempSubdirectory("LP-delivery-").FullName;
        const string goal="/exe Направи конзолна програма, която чете едно цяло число и извежда само удвоената стойност.";
        CheckDelivery(ConsoleGoal(goal)&&!ConsoleGoal("Направи прозорец с бутон")&&!ConsoleGoal("без конзолна програма"),"technology");
        using var limit=new CancellationTokenSource(TimeSpan.FromMinutes(3));
        if(Environment.GetEnvironmentVariable("LP_TEST_MODEL") is string model){
            string built=await BuildProgram(goal,model,root,limit.Token,Console.WriteLine);
            Console.WriteLine(built);
            Console.WriteLine(File.ReadAllText(Path.Combine(Path.GetDirectoryName(built)!,"Program.cs")));
            return;
        }
        api=new HttpClient(new ExampleHandler()){BaseAddress=api.BaseAddress};
        var exe=await BuildProgram(goal,"test",root,limit.Token,Console.WriteLine,diagnostic:Console.WriteLine,allowTest:_=>true,
            session:new TestSession("test",(_,_)=>true),existingCode:"Console.WriteLine(int.Parse(Console.ReadLine()!) * 2);");
        var folder=Path.GetDirectoryName(exe)!;
        CheckDelivery(ConsoleFolder(folder),"reopen console project");
        var doc=File.ReadAllText(Path.Combine(folder,"README.md"));
        CheckDelivery(doc.Contains("2/2")&&doc.Contains("удвоената"),"console input/output, documentation");
        var setup=Assembly.Load(File.ReadAllBytes(Path.Combine(folder,"MyAppSetup.exe"))).GetType("Installer")!;
        var install=setup.GetMethod("Install",BindingFlags.Static|BindingFlags.NonPublic)!;
        var target=(string)install.Invoke(null,[Path.Combine(root,"apps")])!;
        CheckDelivery(File.ReadAllBytes(exe).SequenceEqual(File.ReadAllBytes(Path.Combine(target,"MyApp.exe")))&&File.ReadAllText(Path.Combine(target,"README.md"))==doc,"installer payload");
        File.WriteAllText(Path.Combine(folder,"private.txt"),"not for upload");
        var calls=new List<string>();
        Task<string> Transport(string[] args,string? input){
            calls.Add(string.Join(" ",args));
            if(calls.Count==1)CheckDelivery(JsonDocument.Parse(input!).RootElement.GetProperty("private").GetBoolean(),"private repo");
            return Task.FromResult("""{"private":true,"full_name":"user/Demo"}""");
        }
        await PublishSnapshot(folder,"user","Demo",(_,_)=>false,Transport);
        CheckDelivery(calls.Count==0,"decline sends nothing");
        string result=await PublishSnapshot(folder,"user","Demo",(repo,preview)=>repo=="user/Demo"&&preview.Contains("Program.cs"),Transport);
        CheckDelivery(calls.Count==5&&calls.Last().StartsWith("release create")&&!calls.Any(x=>x.Contains("private.txt"))&&result.Contains("github.com/user/Demo"),"approved file list and release via simulated GitHub");
        File.AppendAllText(Path.Combine(folder,"Program.cs"),"// changed");
        try{await PublishSnapshot(folder,"user","Demo",(_,_)=>true,Transport);throw new Exception("stale upload");}
        catch(InvalidDataException){CheckDelivery(calls.Count==5,"stale package blocked");}
    }
}
