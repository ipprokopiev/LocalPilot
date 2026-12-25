using Microsoft.Data.Sqlite;
using System.Text.RegularExpressions;
using System.Net.Http.Json;
using System.Text.Json.Nodes;

partial class Pilot {
    record KFile(long Id,string Path,long Bytes,long Modified,long Count,string Note){
        public bool Current(){
            try{
                var f=new FileInfo(Path);
                return ValidSource(f)&&Bytes==f.Length&&Modified==f.LastWriteTimeUtc.Ticks;
            }catch{return false;}
        }
    }
    static bool ValidSource(FileInfo f)=>!f.FullName.StartsWith(@"\\")&&f.Exists&&
        (f.Attributes&(FileAttributes.ReparsePoint|FileAttributes.Offline))==0&&
        (IsDocument(f.Name)||ScanImage(f.Name))&&f.Length is >0 and <=FileLimit;
    sealed partial class KnowledgeStore:IDisposable {
        readonly SqliteConnection db;
        public KnowledgeStore(){
            Directory.CreateDirectory(root);
            db=new SqliteConnection(new SqliteConnectionStringBuilder{DataSource=Path.Combine(root,"knowledge.db"),Pooling=false}.ToString());
            try{
                db.Open();
                using var init=Command("""
                    PRAGMA secure_delete=ON;
                    CREATE TABLE IF NOT EXISTS embeddings(model TEXT,source INTEGER,part INTEGER,vector BLOB,PRIMARY KEY(model,source,part));
                    CREATE TABLE IF NOT EXISTS files(id INTEGER PRIMARY KEY AUTOINCREMENT,path TEXT UNIQUE,bytes INTEGER,modified INTEGER,parts INTEGER,note TEXT);
                    CREATE VIRTUAL TABLE IF NOT EXISTS snippets USING fts5(body,title,location UNINDEXED,file_id UNINDEXED);
                    INSERT INTO snippets(snippets,rank) VALUES('secure-delete',1);
                    """);
                init.ExecuteNonQuery();
            }catch{db.Dispose();throw;}
        }
        public void Dispose()=>db.Dispose();
        SqliteCommand Command(string sql,SqliteTransaction? tx=null){
            var cmd=db.CreateCommand();cmd.CommandText=sql;cmd.Transaction=tx;return cmd;
        }
        public List<KFile> Files(){
            using var cmd=Command("SELECT id,path,bytes,modified,parts,note FROM files ORDER BY path");
            using var rows=cmd.ExecuteReader();
            List<KFile> result=[];
            while(rows.Read())result.Add(new(rows.GetInt64(0),rows.GetString(1),rows.GetInt64(2),rows.GetInt64(3),rows.GetInt64(4),rows.GetString(5)));
            return result;
        }
        void Drop(long id,SqliteTransaction tx){
            using var del=Command("DELETE FROM embeddings WHERE source=$id; DELETE FROM snippets WHERE file_id=$id; DELETE FROM files WHERE id=$id",tx);
            del.Parameters.AddWithValue("$id",id);del.ExecuteNonQuery();
        }
        public void Remove(IEnumerable<long> ids){
            using var tx=db.BeginTransaction();
            foreach(var id in ids)Drop(id,tx);
            tx.Commit();
        }
        public async Task<bool> Index(string path,CancellationToken ct,bool force=false){
            var f=new FileInfo(path);
            if(!ValidSource(f))throw new IOException("Избери наличен локален документ или скан до 25 MB.");
            var stamp=new KFile(0,f.FullName,f.Length,f.LastWriteTimeUtc.Ticks,0,"");
            var prior=Files().FirstOrDefault(x=>x.Path.Equals(f.FullName,StringComparison.OrdinalIgnoreCase));
            if(!force&&prior!=null&&prior.Current())return false;
            var data=await ExtractDocument(f.FullName,ct);
            if(data.Parts.Count==0)throw new IOException("Не открих текст.");
            if(!stamp.Current())throw new IOException("Файлът се промени по време на четене.");
            using var tx=db.BeginTransaction();
            if(prior!=null)Drop(prior.Id,tx);
            using var add=Command("INSERT INTO files(path,bytes,modified,parts,note) VALUES($path,$bytes,$modified,$parts,$note) RETURNING id",tx);
            add.Parameters.AddWithValue("$path",stamp.Path);
            add.Parameters.AddWithValue("$bytes",stamp.Bytes);
            add.Parameters.AddWithValue("$modified",stamp.Modified);
            add.Parameters.AddWithValue("$parts",data.Parts.Count);
            add.Parameters.AddWithValue("$note",Clip(string.Join(" · ",data.Notes),500));
            long id=(long)add.ExecuteScalar()!;
            using var put=Command("INSERT INTO snippets(body,title,location,file_id) VALUES($body,$title,$location,$id)",tx);
            put.Parameters.AddWithValue("$title",Path.GetFileNameWithoutExtension(path));
            put.Parameters.AddWithValue("$id",id);
            var body=put.Parameters.Add("$body",SqliteType.Text);
            var location=put.Parameters.Add("$location",SqliteType.Text);
            foreach(var part in data.Parts){
                ct.ThrowIfCancellationRequested();
                body.Value=part.Text;location.Value=part.Location;put.ExecuteNonQuery();
            }
            ct.ThrowIfCancellationRequested();tx.Commit();return true;
        }
        static readonly HashSet<string> skip=new("как какъв каква какво какви кога къде има няма ли е са за от във при на по до да ми ти за и или със към колко може според кой коя кои което дали между какъвто кажи намери покажи обясни документа документите файловете the is what how where which are in a of for and to".Split(' '));
        static string SearchPattern(string query){
            var terms=Regex.Matches(query.ToLowerInvariant(),@"[\p{L}\d]+").Select(m=>m.Value).Where(t=>t.Length<=80).Take(40).ToList();
            if(terms.Count==0)return "";
            if(query.Trim().StartsWith('"')&&query.Trim().EndsWith('"'))return "\""+string.Join(" ",terms)+"\"";
            return string.Join(" OR ",terms.Where(t=>!skip.Contains(t)).Distinct().Take(18).Select(t=>{
                var stem=t.Length>=6?Regex.Replace(t,@"(?<=[а-я]{4})(ите|ата|ята|ът|ят|та|то|те|ия|и|а)$",""):t;
                return "\""+stem+"\""+(stem.Length>=4&&!stem.Any(char.IsDigit)?"*":"");
            }));
        }
        public (List<Evidence> Hits,int Stale) Search(string query,CancellationToken ct){
            var files=Files();var current=files.Where(f=>f.Current()).ToDictionary(f=>f.Id);
            var duplicate=files.GroupBy(x=>Path.GetFileName(x.Path),StringComparer.OrdinalIgnoreCase).Where(g=>g.Count()>1).Select(g=>g.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var pattern=SearchPattern(query);
            List<Evidence> hits=[];
            int stale=files.Count-current.Count;
            if(pattern.Length==0||current.Count==0)return (hits,stale);
            using var cmd=Command("SELECT file_id,location,body FROM snippets WHERE snippets MATCH $q AND rank MATCH 'bm25(1.0,0.3)' ORDER BY rank");
            cmd.Parameters.AddWithValue("$q",pattern);
            using var rows=cmd.ExecuteReader();
            int budget=10000;
            var numbers=new Dictionary<long,int>();
            while(hits.Count<18&&budget>=37&&rows.Read()){
                ct.ThrowIfCancellationRequested();
                long key=rows.GetInt64(0);
                if(!current.TryGetValue(key,out var f))continue;
                string name=Path.GetFileName(f.Path);
                if(duplicate.Contains(name))name+=" · №"+f.Id;
                var part=new Passage(rows.GetString(1),rows.GetString(2));
                int cost=name.Length+part.Text.Length+part.Location.Length+36;
                if(cost>budget)continue;
                numbers.TryAdd(key,numbers.Count+1);
                hits.Add(new(numbers[key],name,part));budget-=cost;
            }
            return (hits,stale);
        }
    }
    async Task AnswerKnowledge(string query,bool direct,string name,CancellationToken ct){
        status.Text="Търся в базата знания…";
        var (hits,stale,method)=await Retrieve(query,!direct,ct);
        ShowSources([],hits,"",method);
        string info="База знания · "+method+" · "+hits.Count+(hits.Count==1?" откъс":" откъса");
        if(stale!=0)info+="\nПропуснати променени или недостъпни файлове · "+stale+". Обнови базата знания.";
        string request=(direct?"/kbfind ":"/kb ")+query;
        if(hits.Count==0||direct){
            var result=info+"\n\n"+(hits.Count==0?"Няма съвпадения. Провери източниците или опитай с други думи.":KnowledgeText(hits));
            Say("LocalPilot",result);
            history.Add(new("user",request,KnowledgeOnly:true));
            history.Add(new("assistant",result,KnowledgeOnly:true));Persist();
            return;
        }
        using var check=await api.PostAsJsonAsync("api/show",new{model=name},ct);
        check.EnsureSuccessStatusCode();
        var profile=await check.Content.ReadFromJsonAsync<JsonObject>(ct);
        if(profile==null||profile["remote_host"]!=null||profile["remote_model"]!=null||name.EndsWith(":cloud",StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("За базата знания избери локален модел.");
        Say("LocalPilot",info);
        await ReplyWithEvidence(query,name,ct,hits,info,request,true);
    }
    static string KnowledgeText(List<Evidence> hits)=>string.Join("\n\n",hits.Select((e,i)=>$"[{i+1}] {e.FileName} · {e.Part.Location}\n{e.Part.Text}"));
}
