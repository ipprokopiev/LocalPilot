using System.IO.Compression;
using System.Text.Json.Nodes;

static class SkillChecks{
    [STAThread] static void Main(){
        ApplicationConfiguration.Initialize();
        Pilot.TestSkills();
    }
}
partial class Pilot{
    static void SkillCheck(bool ok,string label){
        if(!ok)throw new Exception(label);
        Console.WriteLine("PASS "+label);
    }
    sealed class SkillProbe:HttpMessageHandler{
        public JsonObject? Last;
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage req,CancellationToken ct){
            Last=JsonNode.Parse(await req.Content!.ReadAsStringAsync(ct))!.AsObject();
            return new(){Content=new StringContent("""{"message":{"content":"OK"},"done":true}""")};
        }
    }
    internal static void TestSkills(){
        root=Directory.CreateTempSubdirectory("LP-skills-").FullName;
        var md=Path.Combine(root,"SKILL.md");
        File.WriteAllText(md,"---\nname: brief\ndescription: >\n  Кратък отговор\nkeywords: кратко, две думи\n---\nКопирай точно следващия текст като целия си отговор без допълнения.\nМОРЕ");
        var file=Path.Combine(root,"skill.zip");
        using(var z=ZipFile.Open(file,ZipArchiveMode.Create)){
            z.CreateEntryFromFile(md,"brief/SKILL.md");
            z.CreateEntry("../never.cmd");
        }
        var skill=ImportSkill(file);
        SkillCheck(skill==ImportSkill(md)&&skill.Description=="Кратък отговор"&&!File.Exists(Path.Combine(root,"never.cmd")),"import text and ZIP without extraction");
        StoreSkills([skill,new("short","", "думи","Кратко.")]);
        var read=ReadSkills();
        SkillCheck(ResolveSkill(read,"$brief Проба").Task=="Проба"&&ResolveSkill(read,"/skill brief hello").Skill==skill,"persisted and explicit selection");
        SkillCheck(ResolveSkill(read,"ДВЕ ДУМИ!").Skill==skill&&ResolveSkill([skill with{Enabled=false}],"кратко").Skill==null,"longest keyword and disabled");
        try{StoreSkills([skill,skill]);throw new Exception("duplicate accepted");}catch(InvalidDataException){}
        var small=OfferProfile(offers.Single(x=>x.Id=="llama3.2:1b"));
        var code=OfferProfile(offers.Single(x=>x.Id=="qwen2.5-coder:7b"));
        var limited=new Capacity(new(50,16*GiB,5*GiB,[new("i","shared",128*MiB,0,6*GiB)]),[]);
        SkillCheck(BestFit([small,code],Job.Code,limited,12)==small&&BestFit([small],Job.Vision,limited,8)==null,"no shared memory double counting or unsupported vision");
        var gpu=limited with{Load=limited.Load with{Devices=[new("g","GPU",12*GiB,1*GiB)]}};
        SkillCheck(BestFit([small,code],Job.Code,gpu,12)==code&&FitNote(code,gpu).Contains("VRAM"),"GPU and code recommendation");
        SkillCheck(BestFit([small],Job.Chat,Capacity.Empty,4)==null&&offers.All(x=>OfferProfile(x).Bytes>0),"unknown measurements and sizes");
        using var form=new Pilot();
        Exception? error=null;
        form.Shown+=async(_,_)=>{
            try{
                await Task.Delay(3800);
                form.detect.Stop();form.resourceClock.Stop();form.save.Checked=false;
                // Use known profiles and a fixed memory budget for the recommendation check.
                var installedProfiles=form.profiles;
                var measured=form.capacity;
                form.profiles=[small,code];form.capacity=gpu;
                if(!form.model.Items.Contains(AutoId))form.model.Items.Add(AutoId);
                form.model.SelectedItem=AutoId;
                foreach(var role in jobs)Console.WriteLine(role+" "+BestFit(form.profiles,role,form.capacity,Environment.ProcessorCount)?.Id);
                void Inspect(string title,Action show,string name){
                    using var timer=new System.Windows.Forms.Timer{Interval=300};
                    timer.Tick+=(_,_)=>{
                        var d=form.OwnedForms.FirstOrDefault(x=>x.Text==title);
                        if(d==null)return;
                        timer.Stop();
                        using var bitmap=new Bitmap(d.Width,d.Height);
                        d.DrawToBitmap(bitmap,d.ClientRectangle);bitmap.Save(Path.Combine(AppContext.BaseDirectory,name+".png"));
                        d.Close();
                    };
                    timer.Start();show();SkillCheck(!timer.Enabled,title);
                }
                Inspect("Умения",()=>form.ShowSkills(form),"skills");
                Inspect("За моя компютър",()=>form.ShowAdvice(form,[],()=>{}),"advice");
                var draft=new Dictionary<Job,string>();bool changed=false;
                using(var timer=new System.Windows.Forms.Timer{Interval=230}){
                    timer.Tick+=(_,_)=>{
                        if(form.OwnedForms.FirstOrDefault(x=>x.Text=="За моя компютър") is not Form d)return;
                        timer.Stop();var use=d.Controls.OfType<Button>().Single(b=>b.Text=="Предложи за AUTO");
                        if(use.Enabled)use.PerformClick();else d.Close();
                    };
                    timer.Start();form.ShowAdvice(form,draft,()=>changed=true);
                    SkillCheck(changed&&draft.Count>0&&form.assignments.Count==0&&draft.Values.All(id=>form.profiles.Any(p=>p.Id==id)),"draft contains only installed models and does not change settings");
                    SkillCheck(!draft.ContainsKey(Job.Reviewer)||draft[Job.Reviewer]!=draft[Job.Code],"distinct reviewer");
                    foreach(var (job,modelId) in draft)Console.WriteLine("Draft "+job+" "+modelId);
                }
                form.profiles=installedProfiles;form.capacity=measured;
                var original=api;
                var mock=new SkillProbe();
                api=new HttpClient(mock){BaseAddress=original.BaseAddress};
                form.input.Text="$brief Здравей";await form.Run();
                SkillCheck(mock.Last?["messages"]?.AsArray().Any(n=>n?["content"]?.ToString().Contains("МОРЕ")==true)==true,"real chat path injects instructions");
                form.input.Text="Здравей";await form.Run();
                SkillCheck(mock.Last?["messages"]?.AsArray().Any(n=>n?["content"]?.ToString().Contains("МОРЕ")==true)==false,"no skill leak to next task");
                form.input.Text="Отговори кратко";await form.Run();
                SkillCheck(mock.Last?["messages"]?.AsArray().Any(n=>n?["content"]?.ToString().Contains("МОРЕ")==true)==true,"automatic trigger");
                api=original;
                if(Environment.GetEnvironmentVariable("LP_TEST_MODEL") is string id){
                    form.ClearChat();form.model.SelectedItem=id;SkillCheck(form.model.SelectedItem as string==id,"real model selected");
                    form.input.Text="$brief Следвай предпочитанието за отговор.";await form.Run();
                    Console.WriteLine("Ollama "+form.history.Last().content);
                    SkillCheck(form.history.Last().content.Trim()=="МОРЕ","live skill response");
                }
            }catch(Exception e){error=e;}finally{form.Close();}
        };
        Application.Run(form);if(error!=null)throw new Exception("Skills",error);
    }
}
