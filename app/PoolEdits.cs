partial class Pilot {
    static string FileSlice(List<VisibleLine> lines)=>"FILE "+lines[0].File.Relative+"\n"+
        string.Join("\n",lines.Select((line,i)=>(i+1)+" |"+line.File.Lines[line.Number-1]));

    async Task<List<Change>?> DistributedEdit(string task,List<VisibleLine> rows,CancellationToken ct){
        if(currentSkill.Value!=null||task.Length>8000)return null;
        var pool=AutoPool();
        if(pool.Length<2)return null;
        var groups=rows.GroupBy(x=>x.File).Select(g=>g.ToList()).ToArray();
        if(groups.Length is <2 or >16)return null;
        var excerpts=groups.Select(FileSlice).ToArray();
        var preview=task+"\n\n"+string.Join("\n\n",excerpts);
        if(!AskUser(Notice.Access,"Да разпределя ли редакцията?","Всеки модел може да получи заданието и откъси от показаните файлове. Прегледай ги за поверителни данни. HTTP е некриптиран. При отказ остава основният модел.","Разпредели",string.Join("\n",pool.Select(n=>n.Label())),preview))return null;
        try{
            var workers=await ReadyPool(pool,ct);
            if(workers.Length<2)return null;
            async Task<List<Change>> EditFile(int i,TeamNode node,bool retry){
                var lines=groups[i];
                string file=lines[0].File.Relative;
                var selection=new ProjectSelection(lines);
                string id="fileEdit"+i;
                live?.Mark(id,"active",(retry?"Прехвърлям · ":"")+node.Label()+" · "+file);
                try{
                    string raw=await TeamRequest(node,ProjectSelection.Prompt+" Edit only the supplied file. Other files are handled separately.",
                        task+"\n"+excerpts[i],ct,selection.Schema());
                    var changes=selection.Apply(raw);
                    live?.Mark(id,"ok",file+" · "+node.Model+(changes.Count==0?" · без промяна":" · предложение"));
                    return changes;
                }catch{live?.Mark(id,"fail",file+" · невалидно предложение");throw;}
            }
            var batches=await PoolJobs(workers,excerpts.Select(x=>x.Length).ToArray(),EditFile,ct);
            var proposed=batches.SelectMany(x=>x).ToList();
            return proposed.Count==0?null:proposed;
        }catch(Exception e)when(!ct.IsCancellationRequested){
            Journal("Разпределената редакция не завърши. Проверявам отново с основния модел.");
            Diagnostics.Error("team.edit",e);return null;
        }
    }
}
