static class ContextChecks{
    [STAThread] static void Main(string[] args){
        if(args is ["--document-read",var ext]){Pilot.CWorker(ext);return;}
        ApplicationConfiguration.Initialize();Pilot.TestContext();
    }
}
partial class Pilot{
    internal static void CWorker(string ext)=>DocumentWorker(ext);
    internal static void TestContext(){
        void Check(bool ok,string label){if(!ok)throw new Exception(label);Console.WriteLine("PASS "+label);}
        root=Directory.CreateTempSubdirectory("LP-Context-").FullName;
        var folderPath=Directory.CreateDirectory(Path.Combine(root,"docs")).FullName;
        var path=Path.Combine(folderPath,"conditions.txt");
        File.WriteAllText(path,"Доставката отнема три работни дни.");
        List<Turn> longChat=[new("user","Решихме да използваме цвят КОБАЛТ за проекта."),new("assistant","СЕКРЕТ",KnowledgeOnly:true)];
        for(int i=0;i<24;i++)longChat.Add(new(i%2==0?"user":"assistant","Разговор номер "+i));
        var compact=CompactHistory(longChat,"Кой цвят избрахме?",3000,true);
        Check(compact.Summary.Contains("КОБАЛТ")&&!compact.Summary.Contains("СЕКРЕТ")&&compact.Recent.Length==12,"summary, privacy, recent turns");
        Check(CompactHistory(longChat,"",2000,false).Summary=="","disable summaries");
        var scoped=new List<Turn>{new("assistant","Личен разговор",KnowledgeOnly:true,MemoryScope:"1/A")};
        Check(CompactHistory(scoped,"",3000,true,"1/A").Recent.Length==1&&CompactHistory(scoped,"",3000,true,"2/A").Recent.Length==0&&CompactHistory(scoped,"",3000,true,"1/B").Recent.Length==0,"memory continuity, revocation and scope");
        using var form=new Pilot();Exception? error=null;
        form.Shown+=async(_,_)=>{
            try{
                await Task.Delay(2500);form.indexTimer.Stop();form.detect.Stop();form.resourceClock.Stop();
                Check(!form.contextOptions.Automatic&&!form.contextOptions.Remember,"permissions off by default");
                form.input.Text="Запомни тест";await form.Run();Check(form.contextOptions.Facts.Count==0,"disabled memory");
                form.StoreOptions(new(){Remember=true,Folders=[folderPath]});
                form.input.Text="Запомни: Моята фирма се казва ЛАЗУР.";await form.Run();
                form.book=new ProjectLog{Id="A",Goal="Проект А"};
                form.input.Text="Запомни за проекта срок 42 дни";await form.Run();
                var saved=ReadOptions();
                Check(SelectFacts(saved,"A","").Count==2&&SelectFacts(saved,"B","").Single().Text.Contains("ЛАЗУР"),"durable private and shared facts");
                form.book=null;form.ClearChat();
                await form.UpdateWatched();
                Console.WriteLine(form.watchStatus);
                using(var db=new KnowledgeStore())Check(db.Search("три",default).Hits.Count==1,"watched file imported");
                var lexical=await form.Retrieve("Кога ще получа пратката?",false,default);
                Check(lexical.Hits.Count==0,"no lexical overlap");
                bool live=Environment.GetEnvironmentVariable("LP_TEST_MODEL") is string;
                if(live){
                    Check(form.VectorModel!=null,"real embedding model");
                    var semantic=await form.Retrieve("Кога ще получа пратката?",true,default);
                    Console.WriteLine(semantic.Method);
                    Check(semantic.Hits.Any(e=>e.Part.Text.Contains("три")),"semantic match");
                }
                form.contextOptions=saved with{Remember=false};
                var without=await form.RecallContext("доставка","unused","",default);
                Check(without.Hits.Count==0,"no automatic retrieval without consent");
                form.contextOptions=saved with{VectorModel="missing"};
                var fallback=await form.Retrieve("доставка",true,default);
                Check(fallback.Method=="по думи"&&fallback.Hits.Count==1,"missing vector model fallback");
                form.StoreOptions(saved with{Automatic=true});
                if(live){
                    string id=Environment.GetEnvironmentVariable("LP_TEST_MODEL")!;
                    form.model.SelectedItem=id;
                    form.input.Text="За колко дни ще получа пратката и как се казва моята фирма?";await form.Run();
                    var result=form.history.Last().content;
                    Console.WriteLine(result);
                    Check(result.Contains("ЛАЗУР",StringComparison.OrdinalIgnoreCase)&&(result.Contains("три")||result.Contains("3"))&&result.Contains("conditions.txt"),"automatic answer from memory and file");
                    Check(form.contextReport.Contains("ЛАЗУР")&&form.contextReport.Contains("conditions.txt")&&form.contextKey.Text.Contains("•"),"context indicator and trace");
                    var plan=await form.ComposeDocument(new(".docx","Направи кратка оферта със срок на доставка от условията и името на моята фирма.",false,null),id,default);
                    var output=System.Text.Json.JsonSerializer.Serialize(plan,new System.Text.Json.JsonSerializerOptions{Encoder=System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping});
                    Console.WriteLine(output);
                    Check(output.Contains("ЛАЗУР",StringComparison.OrdinalIgnoreCase),"document uses memory");
                    var docx=RenderDocument(".docx",new(null,plan));
                    var generated=Path.Combine(root,"Оферта.docx");File.WriteAllBytes(generated,docx);
                    var extracted=await ExtractDocument(generated,default);
                    Check(extracted.Parts.Any(p=>p.Text.Contains("ЛАЗУР",StringComparison.OrdinalIgnoreCase)),"real Word export and readback");
                }
                File.WriteAllText(path,"Доставката е вече седем работни дни.");
                await form.UpdateWatched();
                using(var db=new KnowledgeStore()){
                    Check(db.Search("седем",default).Hits.Count==1&&db.Search("три",default).Hits.Count==0,"changed file reindexed");
                    if(live)Check((await db.Nearest(form.VectorModel!,"Кога ще получа пратката?",default)).Single().Part.Text.Contains("седем"),"vector invalidation");
                }
                File.Delete(path);await form.UpdateWatched();
                using(var db=new KnowledgeStore())Check(db.Files().Count==0,"removed file purged");
                using var timer=new System.Windows.Forms.Timer{Interval=300};
                timer.Tick+=(_,_)=>{
                    if(form.OwnedForms.FirstOrDefault(x=>x.Text=="Памет и контекст") is not Form d)return;
                    timer.Stop();
                    try{
                        Button B(string title)=>d.Controls.OfType<Button>().Single(b=>b.Text==title);
                        void Snap(string name){using var bmp=new Bitmap(d.Width,d.Height);d.DrawToBitmap(bmp,d.ClientRectangle);bmp.Save(Path.Combine(AppContext.BaseDirectory,name+".png"));}
                        Snap("trace");B("База знания").PerformClick();Snap("sources");B("Спомени").PerformClick();Snap("facts");
                        var pane=d.Controls.OfType<Panel>().Single(x=>x.Visible);
                        var edit=pane.Controls.OfType<TextBox>().Single();
                        edit.Focus();edit.Text="Обновен факт";
                        pane.Controls.OfType<Button>().Single(b=>b.Text=="+ Добави").PerformClick();
                        edit.Text="Нов запис";
                        pane.Controls.OfType<Button>().Single(b=>b.Text=="Изтрий").PerformClick();
                        pane.Controls.OfType<CheckBox>().Single().Checked=false;B("Запази").PerformClick();
                    }catch(Exception e){error=e;d.Close();}
                };
                timer.Start();form.contextKey.PerformClick();if(error!=null)throw error;
                Check(ReadOptions().Facts.Count==2&&ReadOptions().Facts[0].Text=="Обновен факт"&&!ReadOptions().Remember,"UI edit, delete, disable");
            }catch(Exception ex){error=ex;}finally{form.Close();}
        };
        Application.Run(form);if(error!=null)throw error;
    }
}
