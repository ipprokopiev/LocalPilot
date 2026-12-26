using System.Text.Json;

static class ShelfChecks {
    [STAThread] static void Main(){
        ApplicationConfiguration.Initialize();Pilot.TestShelf();
    }
}
partial class Pilot {
    internal static void TestShelf(){
        root=Directory.CreateTempSubdirectory("LP-shelf-").FullName;
        using var form=new Pilot();Exception? error=null;
        static void Check(bool success,string label){
            if(!success)throw new Exception(label);
            Console.WriteLine("PASS "+label);
        }
        form.Shown+=async(_,_)=>{
            try{
                await Task.Delay(2800);form.detect.Stop();form.resourceClock.Stop();
                form.ClearChat();form.save.Checked=true;
                var skill=new LocalSkill("резюме","Кратко описание","сбит преглед","Отговори в три точки.");
                StoreSkills([skill]);
                LocalStore.Write(McpPath,new[]{new McpHost("example",false,"https://example.org/mcp",[],false)});
                SaveDemos([new("Проба",Environment.ProcessPath!,[new(PcOp.Press,"Бутон","Count","")])]);
                var ext=new ShelfExtension("Преглед","1.2","Изводи от текста","Word","Обобщи {{текст}} за {{аудитория}}. Подходящо за {{аудитория}}.",true);
                var state=ChangeExtension(ReadShelf(),null,ext);
                state=state with{Favorites=[ExtensionId(ext.Name)]};StoreShelf(state);
                var all=ShelfItems(ReadShelf(),msg=>throw new Exception(msg));
                Check(all.Select(x=>x.Id).Distinct().Count()==all.Count,"unique identifiers");
                Check(all.Select(x=>x.Group).Distinct().Count()==5,"five types in library");
                Check(ShelfFind(all,state,"Умения","ПРЕГЛЕД резюме").Single().Title=="резюме","search keywords");
                Check(ShelfFind(all,state,"Любими","").Single().Extension==ext,"favorites");
                Check(ShelfFind(all,state,"Инструменти","Excel графика").Any(),"tool filter");
                Check(!form.ShelfUse(form,all.Single(x=>x.Group=="MCP"),state),"disabled MCP cannot be used");
                var json=Path.Combine(root,"test.json");
                File.WriteAllText(json,JsonSerializer.Serialize(ext,ShelfJson));
                Check(ReadExtension(json)==(ext with{Enabled=false}),"disabled import");
                foreach(var invalid in new[]{JsonSerializer.Serialize(ext with{Target="exe"}),JsonSerializer.Serialize(ext with{Instructions="{{bad"}),JsonSerializer.Serialize(ext)[..^1]+",\"script\":\"never\"}",JsonSerializer.Serialize(ext)[..^1]+",\"Enabled\":true}"}){
                    File.WriteAllText(json,invalid);bool blocked=false;
                    try{ReadExtension(json);}catch(Exception e)when(e is InvalidDataException or JsonException){blocked=true;}
                    Check(blocked,"reject invalid import");
                }
                try{ChangeExtension(state,null,ext with{Name="Преглед".ToUpperInvariant()});throw new Exception("duplicate");}
                catch(InvalidDataException){Check(ReadShelf().Extensions.Single()==ext,"duplicate keeps original");}
                var renamed=ChangeExtension(state,ext,ext with{Name="Ново"});
                Check(renamed.Favorites.Single()==ExtensionId("Ново"),"favorite follows rename");
                Check(ChangeExtension(renamed,renamed.Extensions.Single(),null).Favorites.Count==0,"remove favorite on delete");
                Check(ComposeExtension(ext,new(StringComparer.OrdinalIgnoreCase){{"текст","$1"},{"аудитория","Деца"}},"$1")=="/word Обобщи $1 за Деца. Подходящо за Деца.","literal substitution");
                Check(RequestRouter.Decide("/библиотека тест",false,false)==new RequestRoute(EntryPoint.Shelf,"тест"),"Bulgarian command");
                Check(RequestRouter.Decide("/library",true,false).Target==EntryPoint.Stop,"stop precedence");
                static void Snap(Form d,string name){
                    using var bmp=new Bitmap(d.Width,d.Height);d.DrawToBitmap(bmp,d.ClientRectangle);
                    bmp.Save(Path.Combine(AppContext.BaseDirectory,name+".png"),System.Drawing.Imaging.ImageFormat.Png);
                }
                static Button BtnIn(Form d,string text)=>d.Controls.OfType<Button>().Single(b=>b.Text==text);
                using var driver=new System.Windows.Forms.Timer{Interval=230};
                int step=0;
                driver.Tick+=(_,_)=>{
                    if(form.OwnedForms.OfType<Sheet>().FirstOrDefault() is not {} d)return;
                    try{
                        var nested=d.OwnedForms.OfType<Sheet>().FirstOrDefault();
                        var card=d.Controls.OfType<Surface>().Single();
                        var list=d.Controls.OfType<ListBox>().Single();
                        if(step==0){
                            Snap(d,"shelf");step=1;BtnIn(d,"＋ Разширение").PerformClick();
                        }else if(step==1&&nested!=null){
                            step=2;
                            foreach(var b in nested.Controls.OfType<TextBox>()){
                                if(b.AccessibleName=="Име")b.Text="Писмо";
                                if(b.AccessibleName=="Инструкции")b.Text="Напиши писмо до {{име}} за {{текст}}";
                            }
                            Snap(nested,"extension");BtnIn(nested,"Запази").PerformClick();
                        }else if(step==2&&nested==null){
                            Check(((ShelfEntry)list.SelectedItem!).Title=="Писмо","create in UI");
                            card.Controls.OfType<Button>().Single(b=>b.AccessibleName=="Любимо").PerformClick();
                            Check(ReadShelf().Favorites.Count==2,"pin from UI");
                            step=3;card.Controls.OfType<Button>().Single(b=>b.Text=="Попълни полетата").PerformClick();
                        }else if(step==3&&nested!=null){
                            step=4;
                            var fields=nested.Controls.OfType<Panel>().Single().Controls.OfType<TextBox>();
                            Check(fields.Single(b=>b.AccessibleName=="текст").Text=="проекта","prefill draft");
                            fields.Single(b=>b.AccessibleName=="име").Text="Мария";
                            BtnIn(nested,"Към чата").PerformClick();
                        }else if(step==4&&nested==null){
                            Check(list.Items.Count==1&&((ShelfEntry)list.SelectedItem!).Title=="Писмо","command with filter");
                            step=5;d.Close();
                        }
                    }catch(Exception e){error=e;d.OwnedForms.FirstOrDefault()?.Close();d.Close();}
                };
                driver.Start();
                form.input.Text="проекта";form.WorkspaceKey(Keys.Control|Keys.Shift|Keys.L);
                if(error!=null)throw error;
                Check(form.input.Text=="Напиши писмо до Мария за проекта"&&form.active==null&&form.history.Count==0,"compose without sending");
                Check(ReadShelf().Recent.Single()==ExtensionId("Писмо"),"recent persisted");
                form.input.Text="/library Писмо";await form.Run();if(error!=null)throw error;
                Check(step==5,"open via slash command");
                driver.Stop();
            }catch(Exception e){Console.WriteLine(e);error=e;}finally{form.Close();}
        };
        Application.Run(form);if(error!=null)throw error;
    }
}
