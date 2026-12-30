using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
partial class Pilot{
    string[] ContinuationModels(string writer){
        if(!InAuto)return [writer];
        var reviewer=ReviewerFor(writer);
        return RegularModels.Where(p=>p.Fits(Job.Code)).OrderByDescending(p=>p.Id==writer)
            .ThenByDescending(p=>p.Id==reviewer).ThenByDescending(p=>p.Score(Job.Code)).ThenByDescending(p=>p.Weight)
            .DistinctBy(p=>string.IsNullOrEmpty(p.Digest)?p.Id:p.Digest)
            .Select(p=>p.Id).Prepend(writer).Distinct().ToArray();
    }
    static string Unfence(string s){
        var m=Regex.Match(s,@"(?m)^\s*`{3}(?:csharp|cs|c#)?[ \t]*\r?\n",RegexOptions.IgnoreCase);
        if(m.Success&&(m.Index==0||m.Value.Trim().Length>3))s=s[(m.Index+m.Length)..];
        int end=s.IndexOf("```",StringComparison.Ordinal);
        return end<0?s:s[..end];
    }
    static string Checkpoint(CodeGuard guard){
        var prefix=Unfence(guard.Partial[..guard.Cut]).TrimEnd();
        for(int i=0;i<100&&prefix.Length>0;i++){
            var root=ParseProgram(prefix);
            var error=root.GetDiagnostics().Where(d=>d.Severity==DiagnosticSeverity.Error&&
                !(d.Id=="CS1513"&&d.Location.SourceSpan.Start>=prefix.Length)).OrderBy(d=>d.Location.SourceSpan.Start).FirstOrDefault();
            if(error==null)return prefix+"\n";
            int pos=Math.Min(prefix.Length-1,error.Location.SourceSpan.Start);
            int before=prefix.LastIndexOf('\n',pos);
            if(before<0)return "";
            prefix=prefix[..before].TrimEnd();
        }
        return "";
    }
    static string JoinContinuation(string prefix,string answer){
        string tail=Unfence(answer).TrimEnd();
        if(string.IsNullOrWhiteSpace(tail))throw new InvalidDataException("Празно продължение.");
        if(prefix.Length==0)return tail;
        if(tail.StartsWith(prefix,StringComparison.Ordinal))return tail;
        var a=LinesOf(prefix.TrimEnd());var b=LinesOf(tail);
        for(int k=Math.Min(a.Length,b.Length);k>0;k--){
            if(!a.TakeLast(k).Any(s=>s.Any(char.IsLetterOrDigit)))continue;
            if(a.TakeLast(k).Select(s=>s.Trim()).SequenceEqual(b.Take(k).Select(s=>s.Trim()))){
                tail=string.Join("\n",b.Skip(k));break;
            }
        }
        if(string.IsNullOrWhiteSpace(tail)||Regex.IsMatch(tail,@"^\s*(using\s+(System|Microsoft)\b|namespace\s+)")&&prefix.Contains('{'))
            throw new InvalidDataException("Моделът не върна продължение на кода.");
        return prefix+tail;
    }
    static async Task<string> GenerateWithHandoff(string[] writers,List<object> messages,string task,string temp,
        CancellationToken ct,Action<string> tell,Action<string>? stream,WorkPlan? work){
        var progress=new FunctionProgress(work?.ProgressFile??Path.Combine(temp,"functions.json"));
        string prefix=work?.ResumePartial==true?progress.Load():"",reason="";
        if(prefix=="")progress.Reset();
        var original=messages;
        int interruptions=0;
        for(int i=0;i<writers.Length;i++){
            ct.ThrowIfCancellationRequested();
            string model=writers[i];
            if(i>0||prefix!=""){
                int row=prefix.Count(c=>c=='\n');
                var status=i>0?$"AUTO · {writers[i-1]} → {model} · продължавам след ред {row}":$"Възстановявам {model} след ред {row}";
                tell(status);work?.Handoff(model,prefix);
                File.AppendAllText(Path.Combine(temp,"changes.txt"),status+"\n");
                var context=prefix.Length<=15000?prefix:prefix[..2500]+"\n// earlier code omitted\n"+prefix[^12000..];
                messages=[new{role="system",content="Complete an unfinished .NET 10 "+((work?.Terminal??ConsoleGoal(task))?"console":"WinForms")+" Program.cs. Output ONLY the missing C# suffix starting on the NEXT line. The prefix is immutable. No markdown, no repeated declarations, no nested copies of loops. Finish all open scopes. Prefer concise implementation."},
                    new{role="user",content=task+"\nPrevious issue: "+reason+"\nExisting code through line "+row+":\n"+context}];
            }
            else messages=original;
            var guard=new CodeGuard();
            try{
                if(prefix.Length>0)guard.Feed(prefix);
                var answer=await Ask(model,messages,false,ct,part=>{guard.Feed(part);progress.Add(part);stream?.Invoke(part);},generatingCode:true);
                guard.Feed("\n");
                var joined=JoinContinuation(prefix,answer);
                var extra=ParseProgram(joined).GetDiagnostics().FirstOrDefault(d=>d.Id=="CS1022");
                if(extra!=null&&extra.Location.SourceSpan.Start>=prefix.Length
                    &&Regex.IsMatch(joined[extra.Location.SourceSpan.Start..],@"^[}\s]+$")){
                    var clean=joined[..extra.Location.SourceSpan.Start].TrimEnd();
                    if(!ParseProgram(clean).ContainsDiagnostics){
                        tell("Roslyn · премахнах излишните крайни скоби. Проверявам компилацията.");
                        joined=clean;
                    }
                }
                progress.Reset();
                return joined;
            }catch(Exception e)when(!ct.IsCancellationRequested&&interruptions<2&&
                e is HttpRequestException{StatusCode:null} or EndOfStreamException or System.Net.Http.HttpIOException or TaskCanceledException){
                prefix=progress.Prefix;
                reason="Interrupted connection. Resume after the last complete method.";
                tell("Прекъсната връзка · възстановявам генерирането от последната функция.");
                interruptions++;
                if(i+1==writers.Length)i--;
                await Task.Delay(TimeSpan.FromSeconds(2*interruptions),ct);
            }catch(InvalidDataException ex)when(guard.Cut>=0||i>0){
                Diagnostics.Loop(guard.Cut,i+1<writers.Length);
                reason=ex.Message;
                File.WriteAllText(Path.Combine(temp,$"Program.partial-{i+1}.txt"),guard.Partial);
                if(guard.Cut>=0){
                    if(reason.StartsWith("Излишни затварящи")){
                        var complete=Unfence(guard.Partial[..guard.Cut]).TrimEnd();
                        if(complete.StartsWith(prefix,StringComparison.Ordinal)&&complete.Length>prefix.Length&&
                            !ParseProgram(complete).ContainsDiagnostics){
                            tell("Roslyn · премахнах излишните крайни скоби. Проверявам компилацията.");
                            return complete;
                        }
                    }
                    string safe=Checkpoint(guard);
                    if(safe.Length>prefix.Length&&safe.StartsWith(prefix,StringComparison.Ordinal))prefix=safe;
                }
                progress.Reset();progress.Add(prefix);
                File.WriteAllText(Path.Combine(temp,"Program.prefix.txt"),prefix);
                tell(reason);
            }
        }
        throw new InvalidDataException(reason+" "+(writers.Length==1?"Нужен е режим AUTO с втори модел.":"Няма друг модел за продължаване.")+" Запазих кода в "+temp);
    }
}
