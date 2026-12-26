using System.Text.Json;
using System.Text.Json.Nodes;

static class IntakeChecks {
    [STAThread] static void Main(string[] args){
        if(args.Length==2){Pilot.IntakeWorker(args);return;}
        ApplicationConfiguration.Initialize();Pilot.TestIntake();
    }
}
partial class Pilot {
    internal static void IntakeWorker(string[] args)=>DocumentWorker(args[1],args[0]=="--document-write");
    sealed class ReviewerProbe:HttpMessageHandler{
        public List<string> Calls=[];
        public bool Stuck;
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage req,CancellationToken ct){
            var obj=JsonNode.Parse(await req.Content!.ReadAsStringAsync(ct))!;
            bool review=obj["format"]?["properties"]?["missing"]!=null;
            Calls.Add(obj["model"]!.ToString());
            string reply=review?Calls.Count==2||Stuck?"""{"missing":["Липсва Б"]}""":"""{"missing":[]}""":Calls.Count==1||Stuck?"А":"А и Б";
            return new(){Content=new StringContent(JsonSerializer.Serialize(new{message=new{content=reply},done=true})+"\n")};
        }
    }
    internal static void TestIntake(){
        root=Directory.CreateTempSubdirectory("LP-124-").FullName;
        static void Test(bool ok,string label){
            if(!ok)throw new Exception(label);
            Console.WriteLine("PASS "+label);
        }
        static void Reject(Action action,string label){
            try{action();}catch(InvalidDataException){Test(true,label);return;}
            throw new Exception(label);
        }
        using var form=new Pilot();Exception? error=null;
        form.Shown+=async(_,_)=>{
            try{
                await Task.Delay(3200);form.detect.Stop();form.resourceClock.Stop();form.ClearChat();form.save.Checked=false;
                Reject(()=>CheckEquations("10 × 5 + 30 × 4 = 180 €"),"bad equation");
                CheckEquations("10 × 5 + 30 × 4 = 170 €");
                Test(LocalMath("сметни 10×5 + 30*4")=="170","math");
                Test(LocalMath("колко са 20% от 170 евро?")=="34 евро","percent");
                Test(LocalMath("колко е 1/0")!.Contains("нула"),"zero");
                Test(LocalMath("колко е времето?")==null,"avoid ordinary questions");
                Test(RouteAction("отвори бележника").StartsWith("/pc "),"windows");
                Test(RouteAction("влез в example.org").StartsWith("/web "),"browser");
                Test(WantsExe(RouteAction("напраив ми калкулатор")),"coding");
                Test(RouteAction("затвори всички")=="затвори всички","no destructive routing");
                Test(form.DocumentIntent(form.NormalizeRequest("напраив ми exel таблица"))?.Ext==".xlsx","excel typo");
                Test(form.DocumentIntent(form.NormalizeRequest("искам оферта за 3 броя А по 1€"))?.Ext==".docx","word implicit");
                Test(form.NormalizeRequest("напиши код за офрета")=="напиши код за офрета","literal code");
                form.input.Text="направи оферта за 5 броя хартия";
                await form.Run();Test(form.input.Text.Contains("хартия")&&form.history.Count==0&&form.log.Text.Contains("единичната"),"clarify before write");
                Test(ClarifyOffer("оферта за 2 бр. чай по 3€ с ДДС").Contains("ставка"),"VAT clarification");
                Test(ClarifyOffer("оферта за 2 бр. чай по 3€ и 1 бр. А по 2 лв").Contains("валути"),"mixed currencies");
                form.StoreOptions(new(){Remember=true});
                form.input.Text="/корекция филамнет = филамент";await form.Run();
                form.contextOptions=ReadOptions();
                string q=form.NormalizeRequest("напраив ми ворд офрета за 10 броя филамнет по 5еур без ДДС и 30 броя черен PLA по 4€ и начисли ДДС 20% и валидност 7 дни");
                Test(q.Contains("филамент"),"saved correction");
                var offer=ItemizedWordOffer(q)!;
                Test(offer.changes.Any(c=>c.text=="Общо с ДДС: 204,00 €")&&offer.changes.Any(c=>c.text.Contains("34,00 €")),"VAT amount and total");
                var bytes=RenderDocument(".docx",new(null,offer,q));
                Test(bytes.Length>0,"verified Word");
                form.SetAutonomy(Autonomy.Copies);
                form.input.Text="напраив оферта за 10 броя филамнет по 5еур без ДДС и 30 броя черен PLA по 4€ и начисли ДДС 20% и валидност 7 дни";
                await form.Run();
                var path=form.history.LastOrDefault()?.Document;
                Test(path!=null&&File.Exists(path)&&path.StartsWith(root),"chat to isolated DOCX");
                var rendered=await ExtractDocument(path!,default);
                Test(rendered.Parts.Any(x=>x.Text.Contains("204,00 €"))&&rendered.Parts.Any(x=>x.Text.Contains("филамент",StringComparison.OrdinalIgnoreCase)),"saved terms and totals");
                form.ClearChat();
                var wrong=offer with{changes=offer.changes.Select(c=>c with{text=c.text.Replace("204,00","200,00")}).ToList()};
                Reject(()=>RenderDocument(".docx",new(null,wrong,q)),"reject incorrect gross");
                Reject(()=>CheckRequirements(".pptx","създай 5 слайда",new("А",[new("slide","","текст")])),"slide count");
                Reject(()=>CheckRequirements(".docx","включи точно „кафе“",new("А",[new("paragraph","","чай")])),"exact clause");
                var widths=WordWidths([["Наименование на продукта","Бр."],["Кафе","1"]]);
                Test(widths.Sum()==9200&&widths[0]>widths[1],"table fit");
                Reject(()=>FitSlide(string.Join("\n",Enumerable.Repeat("x",50)),21,false,5000000,2000000),"overflow");
                Test(ComplexRequest("Сравни А и Б, обясни разликите и препоръчай избор"),"complex routing");
                var probe=new ReviewerProbe();
                using var fake=new HttpClient(probe){BaseAddress=new Uri("http://127.0.0.1:11434/")};
                routineApi.Value=fake;
                form.profiles=new[]{"Writer","Quality"}.Select(id=>new Profile(id,id,"2B",["completion"],Bytes:GiB)).ToList();
                form.capacity=new Capacity(new LoadInfo(15,32*GiB,24*GiB,[]),[]);
                form.agentSettings=new(new(){[AgentRole.Quality]="Quality"});
                form.model.Items.Clear();form.model.Items.Add(AutoId);form.model.SelectedItem=AutoId;
                var request=new ConversationRequest("Изведи А и Б",null,null,null,false,[]);
                var result=await form.ReviewedAnswer(request,"Writer",default);
                Test(result.Answer=="А и Б"&&probe.Calls.SequenceEqual(["Writer","Quality","Writer","Quality"]),"review repair and recheck");
                probe.Calls.Clear();
                form.assignments[Job.Chat]="Writer";form.assignments[Job.Reason]="Writer";
                Test(SelectFacts(form.contextOptions,"","А и Б").Count==0,"dictionary stays local");
                form.input.Text="Изведи буквите А и Б и провери отговора";
                await form.Run();
                Console.WriteLine(string.Join(",",probe.Calls)+" "+form.log.Text);
                Test(form.history.LastOrDefault()?.content=="А и Б"&&form.history.Count==2,"only verified reply in chat");
                probe.Calls.Clear();probe.Stuck=true;
                result=await form.ReviewedAnswer(request,"Writer",default);
                Test(result.Answer!.StartsWith("Непотвърдена")&&probe.Calls.Last()=="Quality"&&probe.Calls.Count==4,"stalled draft change and stop");
                routineApi.Value=null;
                if(Environment.GetEnvironmentVariable("LP_TEST_MODEL") is string id){
                    form.model.Items.Add(id);form.model.SelectedItem=id;
                    using var limit=new CancellationTokenSource(TimeSpan.FromMinutes(3));
                    var live=await form.ReviewedAnswer(request with{Question="Изведи само числото 42 без думи."},id,limit.Token);
                    Console.WriteLine("Live "+live.Answer);
                    Test(live.Answer!.Trim()=="42","live model and review");
                }
            }catch(Exception e){Console.WriteLine(e);error=e;}finally{routineApi.Value=null;form.Close();}
        };
        Application.Run(form);if(error!=null)throw error;
    }
}
