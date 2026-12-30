using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using System.Text.Json;
using System.Text.Json.Nodes;

partial class Pilot{
    sealed record ExamAnswer(string formula,string repair,string owner,string client,int boundary,int expected);
    static readonly Lazy<MetadataReference> CoreRef=new(()=>MetadataReference.CreateFromFile(typeof(object).Assembly.Location));
    // Compile expressions as constants only. Never load or execute the model's assembly.
    static bool FormulaOk(string expression,Func<int,int,int> reference){
        if(string.IsNullOrEmpty(expression)||expression.Length>160)return false;
        var parsed=SyntaxFactory.ParseExpression(expression);
        if(parsed.ContainsDiagnostics||parsed.ContainsDirectives||parsed.DescendantNodesAndSelf().Any(x=>x is not
            (IdentifierNameSyntax or BinaryExpressionSyntax or LiteralExpressionSyntax or ConditionalExpressionSyntax or ParenthesizedExpressionSyntax or PrefixUnaryExpressionSyntax)))return false;
        (int a,int b)[] pairs=[(0,0),(0,5),(12,5),(3,7),(8,8),(29,21)];
        var trees=pairs.Select((p,i)=>CSharpSyntaxTree.ParseText("class C"+i+"{const int a="+p.a+",b="+p.b+",v="+expression+";}")).ToArray();
        var c=CSharpCompilation.Create("Check",trees,[CoreRef.Value],new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        if(c.GetDiagnostics().Any(x=>x.Severity==DiagnosticSeverity.Error))return false;
        return trees.Select((t,i)=>c.GetSemanticModel(t).GetConstantValue(t.GetRoot().DescendantNodes().OfType<VariableDeclaratorSyntax>().Last().Initializer!.Value).Value is int v&&v==reference(pairs[i].a,pairs[i].b)).All(x=>x);
    }
    static Dictionary<string,bool> ExamScores(ExamAnswer a)=>new(){
        ["Логика"]=FormulaOk(a.formula,(x,y)=>Math.Max(0,x-y)),
        ["Поправки"]=FormulaOk(a.repair,(x,y)=>x*y),
        ["Архитект"]=a.owner=="Rate.cs",
        ["Интерфейс"]=a.client!=null&&SyntaxFactory.AreEquivalent(SyntaxFactory.ParseExpression(a.client.Trim().TrimEnd(';')),SyntaxFactory.ParseExpression("Rate.Cost(3,5)")),
        ["Тестер"]=a.boundary==10&&a.expected==1
    };
    async Task<string> RunExam(TeamNode node,CancellationToken ct){
        const string schema="""
        {"type":"object","properties":{"formula":{"type":"string"},"repair":{"type":"string"},"owner":{"type":"string"},"client":{"type":"string"},"boundary":{"type":"integer"},"expected":{"type":"integer"}},"required":["formula","repair","owner","client","boundary","expected"]}
        """;
        await ValidateWorker(node,ct);
        var before=PoolLoad(node);
        var start=Environment.TickCount64;
        var response=await TeamRequest(node,"C# practical exam. JSON only. No markdown. Expressions only without semicolons.",
            "formula: for nonnegative ints a,b compute a minus b floored at zero using ?: only, no calls. repair: replace a+b with correct expression for quantity a times price b. Rate.cs defines class Rate with static method Total, Screen.cs displays Rate.Total(3, 5). Rename Total to Cost. owner: filename defining the method. client: updated invocation in Screen.cs. For function x>=10 ? 1 : 0 give boundary: smallest passing integer, expected: return value at that input.",ct,JsonNode.Parse(schema),kind:"Практически изпит");
        long ms=Environment.TickCount64-start;
        var data=JsonNode.Parse(response)!.AsObject();
        int Integer(string field)=>int.TryParse(data[field]?.ToString(),out var value)?value:int.MinValue;
        var results=ExamScores(new ExamAnswer(data["formula"]?.ToString()??"",data["repair"]?.ToString()??"",
            data["owner"]?.ToString()??"",data["client"]?.ToString()??"",Integer("boundary"),Integer("expected")));
        foreach(var r in results)GradeNode(node,r.Key,r.Value,ms);
        await RefreshPool([node],ct);
        var after=PoolLoad(node);
        string info=node.Label()+" · "+string.Join("  ",results.Select(r=>r.Key+(r.Value?" ✓":" ×")))+
            $" · {ms/1000d:0.0} сек. · CPU {Percent(before?.Cpu)} → {Percent(after?.Cpu)} · RAM своб. {MemoryText(before?.Total>0?before.Free:null)} → {MemoryText(after?.Total>0?after.Free:null)} · GPU {Percent(after?.Primary?.Busy)} · VRAM своб. {MemoryText(after?.Primary is {Total:>0,Used:not null} gpu?gpu.Free:null)}";
        PushStat(Path.Combine(root,"exam-results.json"),info);
        return info;
    }
}
