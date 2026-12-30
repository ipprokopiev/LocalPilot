using Microsoft.CodeAnalysis.CSharp.Syntax;
using System.Text.Json;
partial class Pilot{
    // One frozen source snapshot: only edits in distinct, unrelated top-level declarations may merge.
    static async Task<Fix?> IndependentFixes(string code,Fault[] errors,string[] team,string goal,Action<string> tell,CancellationToken ct){
        if(team.Length<2||errors.Length<2||SyntaxErrors(code)!=0)return null;
        var unit=(CompilationUnitSyntax)ParseProgram(code);
        var types=unit.Members.OfType<TypeDeclarationSyntax>().ToArray();
        var jobs=new List<(TypeDeclarationSyntax type,Fault[] faults,int first,int last)>();
        bool Uses(TypeDeclarationSyntax a,TypeDeclarationSyntax b)=>a.DescendantTokens().Any(t=>t.ValueText==b.Identifier.ValueText);
        foreach(var type in types){
            if(jobs.Count>=Math.Min(3,team.Length))break;
            var span=type.GetLocation().GetLineSpan();
            int first=span.StartLinePosition.Line+1,last=span.EndLinePosition.Line+1;
            var local=errors.Where(f=>f.Line>first&&f.Line<last).ToArray();
            if(local.Length==0||jobs.Any(j=>Uses(j.type,type)||Uses(type,j.type)))continue;
            jobs.Add((type,local,first,last));
        }
        if(jobs.Count<2)return null;
        try{
            var results=await Task.WhenAll(jobs.Select(async (j,i)=>{
                var plan=new PatchPlan(code,j.faults);
                tell("Паралелна поправка · "+j.type.Identifier.ValueText+" · "+team[i]);
                string reply=await Ask(team[i],plan.Messages("Edit only inside "+j.type.Identifier.ValueText,goal),false,ct,null,plan.Schema(),true);
                plan.Apply(reply);
                var edits=JsonSerializer.Deserialize<PatchReply>(reply)!.edits;
                if(edits.Any(e=>e.line<=j.first||e.line>=j.last))throw new InvalidDataException();
                return edits;
            }));
            var all=results.SelectMany(x=>x).ToArray();
            var fix=new PatchPlan(code,errors).Apply(JsonSerializer.Serialize(new PatchReply(all)));
            return SyntaxErrors(fix.Code)==0?fix:null;
        }catch(Exception e)when(!ct.IsCancellationRequested&&e is InvalidDataException or HttpRequestException or JsonException or IOException or OperationCanceledException){
            tell("Няма съвместими поправки. Продължавам по един файл.");return null;
        }
    }
}
