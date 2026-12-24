using System.Text;
using System.Text.Json;
static class SelectionChecks {
    static async Task Main()=>await Pilot.TestSelection();
}
partial class Pilot {
    internal static async Task TestSelection(){
        root=Directory.CreateTempSubdirectory("LP-selection-").FullName;
        const string line="    public const string Title = \"Before\";";
        string text="class Demo {\r\n"+string.Concat(Enumerable.Repeat("    // sample\r\n",43))+line+"\r\n}";
        var file=new SourceFile(Path.Combine(root,"Program.cs"),"Program.cs",text,new UTF8Encoding(false),LinesOf(text));
        File.WriteAllText(file.PathName,text);
        var other=file with{Relative="Other.cs"};
        var pick=new ProjectSelection([new(other,45),new(file,45),new(file,46)]);
        string edit=JsonSerializer.Serialize(new{edits=new[]{new{source="2 |"+line,replacement=line.Trim().Replace("Before","After")}}});
        var result=pick.Apply(edit).Single();
        if(result.File!=file||result.Fix.Code!=text.Replace("Before","After"))throw new Exception("wrong edit");
        Console.WriteLine("PASS identical text in two files, id 2 -> line 45, quotes, CRLF and indentation");
        foreach(var bad in new[]{edit.Replace("Before","BAD"),edit.Replace("2 |","45 |"),edit.Replace("2 |","3 |"),edit.Replace("2 |","1|")}){
            try{pick.Apply(bad);throw new Exception("bad selection");}catch(InvalidDataException){}
        }
        Console.WriteLine("PASS reject mismatched text and IDs");
        File.AppendAllText(file.PathName,"// changed");
        try{CheckSource(file,file.Bytes(text));throw new Exception("stale file");}catch(IOException){}
        Console.WriteLine("PASS reject concurrent disk edit");
        if(Environment.GetEnvironmentVariable("LP_TEST_MODEL") is not string modelName)return;
        var (context,rows)=Excerpts([file],"Title","",default);
        var real=new ProjectSelection(rows);
        using var limit=new CancellationTokenSource(TimeSpan.FromMinutes(3));
        var json=await Ask(modelName,[new{role="system",content=ProjectSelection.Prompt},new{role="user",content="В Program.cs смени стойността на Title от Before на After. Промени само този ред.\n"+context}],false,limit.Token,_=>{},real.Schema(),true);
        Console.WriteLine(json);
        if(real.Apply(json).Single().Fix.Code!=text.Replace("Before","After"))throw new Exception("model result");
        Console.WriteLine("PASS real Ollama edit at line 45");
    }
}
