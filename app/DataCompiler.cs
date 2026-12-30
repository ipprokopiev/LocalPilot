using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis.CSharp;

partial class Pilot {
    // Constrained tool calls for small models. Only validated identifiers and escaped
    // display literals go into emitted C#. No model-provided SQL, paths or executable text.
    sealed record Operation(string Caption,string Op);
    sealed record DataSpec(string File,string Title,string[] Fields,Operation[] Actions);
    static string Literal(string value)=>SymbolDisplay.FormatLiteral(value,true);
    static readonly string[] Algebra=["add","subtract","read","set","multiply","divide","min","max","clear"];
    static string CompileActions(DataSpec spec){
        if(!Regex.IsMatch(spec.File,@"\A[a-zA-Z0-9_-]{1,48}\.db\z")||!ValidTestFile(Path.GetFileNameWithoutExtension(spec.File)+".txt")||
           spec.Fields.Length is <2 or >6||spec.Actions.Length is <1 or >10||
           spec.Actions.Any(a=>!Algebra.Contains(a.Op))||spec.Actions.Select(a=>a.Caption).Distinct().Count()!=spec.Actions.Length)
            throw BadChange("Провери полетата, файла и действията.");
        var main=new StringBuilder("using Microsoft.Data.Sqlite;\nusing System.Windows.Forms;\nstatic class Program {\n [STAThread] static void Main(){\n ApplicationConfiguration.Initialize();\n");
        main.AppendLine($" using var db=new Values({Literal(spec.File)});");
        main.AppendLine($" using var window=new Form{{Text={Literal(spec.Title)},ClientSize=new System.Drawing.Size(440,{104+spec.Fields.Length*63+48*((spec.Actions.Length+2)/3)}),StartPosition=FormStartPosition.CenterScreen}};");
        int y=16;
        for(int i=0;i<spec.Fields.Length;i++,y+=63){
            main.AppendLine($" window.Controls.Add(new Label{{Text={Literal(spec.Fields[i])},Left=18,Top={y},Width=400,Height=22}});");
            main.AppendLine($" var input{i}=new TextBox{{Left=18,Top={y+23},Width=400}}; window.Controls.Add(input{i});");
        }
        main.AppendLine($" var output=new Label{{Text=\"-\",Left=18,Top={y+48*((spec.Actions.Length+2)/3)+10},Width=400,Height=40}}; window.Controls.Add(output);");
        string key="System.Text.Json.JsonSerializer.Serialize(new[]{"+string.Join(",",Enumerable.Range(0,spec.Fields.Length-1).Select(i=>$"input{i}.Text.Trim()"))+"})";
        for(int i=0;i<spec.Actions.Length;i++){
            var a=spec.Actions[i];
            string expression=a.Op switch{
                "add"=>"old + value","subtract"=>"old - value","multiply"=>"old * value","divide"=>"old / value",
                "set"=>"value","min"=>"Math.Min(old,value)","max"=>"Math.Max(old,value)","clear"=>"0","read"=>"old",_=>throw BadChange("Неизвестна операция.")};
            main.AppendLine($" var b{i}=new Button{{Text={Literal(a.Caption)},Left={18+i%3*135},Top={y+i/3*48},Width=130,Height=40}};");
            main.AppendLine($" window.Controls.Add(b{i}); b{i}.Click+=(_,_)=>{{try{{");
            foreach(int k in Enumerable.Range(0,spec.Fields.Length-1))
                main.AppendLine($" if(string.IsNullOrWhiteSpace(input{k}.Text))throw new FormatException();");
            if(a.Op is not ("read" or "clear"))main.AppendLine($" if(!int.TryParse(input{spec.Fields.Length-1}.Text,out int value)||value<=0)throw new FormatException();");
            main.AppendLine($" output.Text=db.Apply({key},old=>checked({expression}),{(a.Op=="read"?"false":"true")}).ToString();");
            main.AppendLine(" }catch(Exception e)when(e is FormatException or ArithmeticException or SqliteException){output.Text=\"ERROR\";} };");
        }
        main.AppendLine(" Application.Run(window);\n }\n}");
        return main+ "\n"+ValueStore;
    }
    const string ValueStore="""
    sealed class Values:IDisposable {
        readonly SqliteConnection connection;
        public Values(string file){
            connection=new SqliteConnection(new SqliteConnectionStringBuilder{DataSource=file,Pooling=false}.ToString());
            connection.Open();
            using var cmd=connection.CreateCommand();
            cmd.CommandText="CREATE TABLE IF NOT EXISTS entries(k TEXT PRIMARY KEY, v INTEGER NOT NULL CHECK(v>=0))";
            cmd.ExecuteNonQuery();
        }
        public int Apply(string key,Func<int,int> calculate,bool write){
            using var tx=connection.BeginTransaction();
            using var cmd=connection.CreateCommand();
            cmd.Transaction=tx;
            cmd.Parameters.AddWithValue("$k",key);
            cmd.CommandText="SELECT v FROM entries WHERE k=$k";
            int next=calculate(Convert.ToInt32(cmd.ExecuteScalar()??0));
            if(next<0)throw new ArithmeticException();
            if(write){
                cmd.CommandText="INSERT INTO entries(k,v) VALUES($k,$v) ON CONFLICT(k) DO UPDATE SET v=excluded.v";
                cmd.Parameters.AddWithValue("$v",next);
                cmd.ExecuteNonQuery();
            }
            tx.Commit();
            return next;
        }
        public void Dispose()=>connection.Dispose();
    }
    """;
    sealed partial class WorkPlan{
        DataSpec? dataSpec;
        public DataSpec? Data=>dataSpec;
        async Task<string> DataActions(string task,TeamNode worker,Action<string> tell,Action<string>? stream,CancellationToken ct){
            var rows=task.ReplaceLineEndings("\n").Split('\n',StringSplitOptions.TrimEntries|StringSplitOptions.RemoveEmptyEntries).Where(r=>!r.StartsWith("@test ")).ToArray();
            var file=Regex.Match(rows[0],@"\b[\w-]+\.db\b").Value;
            var fields=Regex.Match(rows[0],@"(?i)(?:полета|fields)\s*=\s*([^;]+)").Groups[1].Value.Split(',',StringSplitOptions.TrimEntries|StringSplitOptions.RemoveEmptyEntries);
            var title=Regex.Match(rows[0],@"[„""](.+?)[“""]").Groups[1].Value;
            if(rows.Length is <2 or >11||fields.Length is <2 or >6||file==""||title=="")throw BadChange("Посочи заглавие в кавички, име.db, полета=ключ,число и отделен ред за всеки бутон.");
            var actions=new List<Operation>();
            foreach(var row in rows.Skip(1)){
                var tokens=row.Split(':',2,StringSplitOptions.TrimEntries);
                if(tokens.Length!=2||tokens[0].Length is 0 or >22)throw BadChange("Очаквам име на бутон и описание, разделени с двоеточие.");
                string label=tokens[0]+" · "+worker.Label();
                tell("Планирам действие · "+label);
                var schema=JsonNode.Parse("""{"type":"object","properties":{"op":{"type":"string"}},"required":["op"],"additionalProperties":false}""")!;
                schema["properties"]!["op"]!["enum"]=JsonSerializer.SerializeToNode(Algebra);
                var raw=await TeamRequest(worker,"Choose the single operation requested on a stored integer. read shows the current value without modifying it. clear sets zero. set replaces it. Use add for increases and subtract for decreases. Return JSON.",tokens[1],ct,schema,kind:"Действие");
                var op=JsonNode.Parse(raw)!["op"]!.ToString();
                if(!Algebra.Contains(op))throw BadChange("Невалидно действие.");
                actions.Add(new(tokens[0],op));feeds[tokens[0]]=label+"\r\n"+op;
                Mark("action"+actions.Count,"ok",tokens[0]+" → "+op+" · "+worker.Model);
            }
            dataSpec=new(file,title,fields,actions.ToArray());
            var code=CompileActions(dataSpec);
            goals=[file,..fields,..actions.Select(a=>a.Caption)];criteria=rows;
            if(ui.InAuto)auditor=new TeamNode(worker.Address,Reviewer);
            stream?.Invoke(code);PairedCode=true;
            Examiner=worker;
            Mark("modules","ok","Компилирам действията и SQLite хранилището");
            return code;
        }
    }
}
