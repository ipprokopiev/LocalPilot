static class ModuleChecks {
    [STAThread] static void Main()=>Pilot.CheckModules();
}

partial class Pilot {
    internal static void CheckModules(){
        root=Directory.CreateTempSubdirectory("LocalPilot-tests-").FullName;
        try{
            void Require(bool ok,string what){
                if(!ok)throw new Exception(what);
                Console.WriteLine("PASS "+what);
            }
            var duplicate="class A { public A(){ System.Console.WriteLine(1); }\n public A(){} }";
            var fixedSource=InferredFix(duplicate,"Program.cs(2,9): error CS0111: duplicate");
            Require(fixedSource!=null&&fixedSource.Code.Contains("WriteLine")&&!fixedSource.Code.Contains("A(){}"),"remove empty duplicate constructor");
            Require(InferredFix(duplicate.Replace("A(){}","A(){ System.Console.WriteLine(2); }"),"Program.cs(2,9): error CS0111: duplicate")==null,"preserve conflicting nonempty constructors");
            var panel="class Screen : Form { void Setup(){ this.Controls.Add(new Label()); var p=new Panel(); p.Controls.Add(new Button()); } }";
            var attached=UnattachedPanels(panel);
            Require(attached!=null&&attached.Code.Contains("this.Controls.Add(p)")&&UnattachedPanels(attached.Code)==null,"attach detached container once");
            var stale="class Screen : Form { int row=-1; ListBox data; void Run(){ if(data.SelectedItem != null && row >= 0){data.Items.RemoveAt(row);} } }";
            var selected=StaleSelection(stale);
            Require(selected!=null&&selected.Code.Contains("data.SelectedIndex")&&selected.Code.Contains("RemoveAt(selectedRow)")&&StaleSelection(selected.Code)==null,"retain selected index during removal");
            Require(StaleSelection(stale.Replace("row=-1","row=1"))==null,"skip unrelated index");
            var cases=new[]{
                "class Start { static void Main(){ System.Console.WriteLine(1); } }",
                "using System;\nnamespace Example;\nclass App { static void Main(){ Run(); } static void Run(){ Console.WriteLine(2); } }",
                "namespace Example { class Start { static void Main(){ var item = new Item(); } } class Item { } record Row(string Name); }"
            };
            foreach(string code in cases){
                var files=Modules(code,true);
                Require(files.Count>=2&&files.Values.All(s=>SyntaxErrors(s)==0),"split "+files.Count);
                string source=JoinModules(files.Values);
                Require(SyntaxErrors(source)==0&&Modules(source,true).Count==files.Count,"round trip");
                var folder=Directory.CreateDirectory(Path.Combine(root,Guid.NewGuid().ToString("N"))).FullName;
                File.WriteAllText(Path.Combine(folder,"MyApp.csproj"),SingleProject);
                foreach(var file in files)File.WriteAllText(Path.Combine(folder,file.Key),file.Value);
                var build=Dot(folder,default,"build","MyApp.csproj","--nologo").GetAwaiter().GetResult();
                Require(build.code==0,"build modules "+(build.code==0?"":build.log));
                var project=new ProjectLog{Generated=true,Folder=folder};
                Require(PilotProject(folder)&&Sources(project).Count==files.Count+1,"read all sources");
                SnapshotCode(project,"before");
                var fingerprint=Fingerprint(folder);
                var original=Versions(project).Single();
                File.AppendAllText(AppSources(folder).Last(),"\n// changed");
                Require(fingerprint!=Fingerprint(folder),"module modification detected");
                SnapshotCode(project,"after");
                RestoreFiles(project,original,Sources(project),Extract(project,original));
                Require(fingerprint==Fingerprint(project.Folder),"Git restore all modules");
            }
            var old=new WorkPlan.Review(["a","b",""],[1,2,3],true);
            Require(!new WorkPlan.Review(["a","","c"],[1,2,3],true).BetterThan(old),"reject lost behavior");
            Require(new WorkPlan.Review(["a","b","c"],[1,2,3],true).BetterThan(old),"accept additional evidence");
        }finally{
            foreach(var file in Directory.EnumerateFiles(root,"*",SearchOption.AllDirectories))
                File.SetAttributes(file,FileAttributes.Normal);
            Directory.Delete(root,true);
        }
    }
}
