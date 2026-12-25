static class KnowledgeChecks{
    [STAThread] static void Main(string[] args){
        if(args is ["--document-read",var ext]){Pilot.KWorker(ext);return;}
        ApplicationConfiguration.Initialize();Pilot.CheckKnowledge();
    }
}
partial class Pilot {
    internal static void KWorker(string ext)=>DocumentWorker(ext);
    internal static void CheckKnowledge(){
        root=Directory.CreateTempSubdirectory("LP-Knowledge-").FullName;
        var folderPath=Directory.CreateDirectory(Path.Combine(root,"docs")).FullName;
        var sub=Directory.CreateDirectory(Path.Combine(folderPath,"sub")).FullName;
        var first=Path.Combine(folderPath,"оферта.txt");
        var second=Path.Combine(sub,"оферта.txt");
        File.WriteAllText(first,"Гаранционният срок на уреда БОРИЛ е 37 месеца.");
        File.WriteAllText(second,"Наличност на кабели 810 броя.");
        File.WriteAllText(Path.Combine(sub,"skip.exe"),"discard");
        var png=Path.Combine(sub,"scan.png");
        using var bitmap=new Bitmap(1500,800);
        using(var g=Graphics.FromImage(bitmap)){
            g.Clear(Color.White);
            using var font=new Font("Arial",54,GraphicsUnit.Pixel);
            g.DrawString("Фактура за доставка\nКоличество 125 броя\nОбща сума 1500 евро\nInvoice number 75243",font,Brushes.Black,110,115);
        }
        bitmap.Save(png,System.Drawing.Imaging.ImageFormat.Png);
        void Check(bool ok,string msg){if(!ok)throw new Exception(msg);Console.WriteLine("PASS "+msg);}
        var paths=KnowledgeFolder(folderPath,default);
        Check(paths.Length==3,"subfolders and unsupported files");
        using(var db=new KnowledgeStore()){
            foreach(string path in paths)Check(Task.Run(()=>db.Index(path,default)).Result,"index "+Path.GetFileName(path));
            Check(!db.Index(first,default).Result,"skip unchanged");
        }
        using(var db=new KnowledgeStore()){
            Check(db.Files().Count==3,"reload from disk");
            var phrase=db.Search("\"Гаранционният срок\"",default);
            Check(phrase.Hits.Single().FileName.Contains("№"),"phrase and same name");
            Check(db.Search("колко са кабелите?",default).Hits.Single().Part.Text.Contains("810"),"Bulgarian forms");
            Check(db.Search("75243",default).Hits.Single().FileName=="scan.png","OCR");
            Check(db.Search("() $$ *",default).Hits.Count==0,"punctuation");
            File.WriteAllText(second,"Наличност на лампи 902 бройки.");
            var old=db.Search("кабели",default);
            Check(old.Hits.Count==0&&old.Stale==1,"stale excluded");
            Check(Task.Run(()=>db.Index(second,default)).Result&&db.Search("902",default).Hits.Count==1&&db.Search("810",default).Hits.Count==0,"reindex");
            db.Remove([db.Files().Single(f=>f.Path==second).Id]);
            Check(db.Search("902",default).Hits.Count==0&&File.Exists(second),"remove without deleting original");
            File.Delete(png);
            Check(db.Search("75243",default).Hits.Count==0,"missing source");
        }
        using var form=new Pilot();Exception? error=null;
        form.Shown+=async(_,_)=>{
            try{
                await Task.Delay(2300);
                form.input.Text="/kbfind БОРИЛ";await form.Run();
                Check(form.history.TakeLast(2).All(t=>t.KnowledgeOnly)&&form.history.Last().content.Contains("37 месеца"),"direct chat retrieval");
                form.input.Text="/kbfind липсващазаявка";await form.Run();
                Check(form.history.Last().content.Contains("Няма съвпадения"),"no invented result");
                using var timer=new System.Windows.Forms.Timer{Interval=300};
                int phase=0;bool found=false;
                timer.Tick+=(_,_)=>{
                    if(form.OwnedForms.FirstOrDefault(x=>x.Text=="База знания") is not Form d)return;
                    if(phase++==0){
                        d.Controls.OfType<TextBox>().Single().Text="БОРИЛ";
                        d.Controls.OfType<Button>().Single(b=>b.Text=="Търси").PerformClick();
                    }else if(d.Controls.OfType<RichTextBox>().Single().Visible||phase>20){
                        timer.Stop();found=d.Controls.OfType<RichTextBox>().Single().Text.Contains("37 месеца");
                        using var bitmap=new Bitmap(d.Width,d.Height);d.DrawToBitmap(bitmap,d.ClientRectangle);
                        bitmap.Save(Path.Combine(AppContext.BaseDirectory,"kb.png"));d.Close();
                    }
                };
                timer.Start();form.ShowKnowledge();Check(found,"UI search");
                if(Environment.GetEnvironmentVariable("LP_TEST_MODEL") is string id){
                    form.model.SelectedItem=id;
                    form.input.Text="/kb Колко месеца е гаранционният срок на БОРИЛ?";await form.Run();
                    var result=form.history.Last().content;Console.WriteLine(result);
                    Check(result.Contains("37")&&result.Contains("оферта.txt")&&result.Contains("[1]"),"real local model and source");
                }
            }catch(Exception e){error=e;}finally{form.Close();}
        };
        Application.Run(form);if(error!=null)throw error;
    }
}
