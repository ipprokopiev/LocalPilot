using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using System.Text.RegularExpressions;

partial class Pilot {
    sealed record LinkIndex(string File,string[] Types,string[] Methods,string[] Uses);
    static LinkIndex[] InspectSources(IEnumerable<(string file,string source)> files,CancellationToken ct){
        var list=new List<LinkIndex>();
        foreach(var (file,source) in files){
            ct.ThrowIfCancellationRequested();
            if(!file.EndsWith(".cs",StringComparison.OrdinalIgnoreCase))continue;
            var tree=CSharpSyntaxTree.ParseText(source,cancellationToken:ct).GetRoot(ct);
            var types=tree.DescendantNodes().OfType<BaseTypeDeclarationSyntax>().Select(x=>x.Identifier.ValueText).Distinct().ToArray();
            var methods=tree.DescendantNodes().OfType<MethodDeclarationSyntax>().Select(x=>x.Identifier.ValueText).Distinct().ToArray();
            var refs=tree.DescendantNodes().OfType<SimpleNameSyntax>().Select(x=>x.Identifier.ValueText).Distinct().ToArray();
            list.Add(new(file,types,methods,refs));
        }
        var defined=list.SelectMany(x=>x.Types).ToHashSet();
        return list.Select(x=>x with{Uses=x.Uses.Where(defined.Contains).Except(x.Types).ToArray()}).ToArray();
    }
    static string RelatedFiles(LinkIndex[] index,string input){
        var words=Regex.Matches(input,@"[\p{L}\d_]+").Select(x=>x.Value).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var hits=index.Where(x=>x.Types.Concat(x.Methods).Any(words.Contains)||input.Contains(x.File,StringComparison.OrdinalIgnoreCase)).ToArray();
        var owners=hits.SelectMany(x=>x.Types).ToHashSet();
        var uses=hits.SelectMany(x=>x.Uses).ToHashSet();
        return string.Join("\n",hits.Concat(index.Where(x=>x.Types.Any(uses.Contains)||x.Uses.Any(owners.Contains))).Distinct().Take(8).Select(x=>x.File));
    }
    static string RootContext(string src,Fault[] faults){
        if(faults.Length==0)return "";
        var tree=SyntaxFactory.ParseCompilationUnit(src);
        var classes=tree.DescendantNodes().OfType<TypeDeclarationSyntax>().ToArray();
        var rootCause=classes.Where(c=>c.GetLocation().GetLineSpan().StartLinePosition.Line<faults[0].Line&&
            c.GetLocation().GetLineSpan().EndLinePosition.Line>=faults[0].Line-1).LastOrDefault();
        if(rootCause==null)return "";
        var linked=rootCause.DescendantNodes().OfType<SimpleNameSyntax>().Select(x=>x.Identifier.ValueText).ToHashSet();
        var related=classes.Where(c=>c!=rootCause&&(linked.Contains(c.Identifier.ValueText)||
            c.DescendantNodes().OfType<SimpleNameSyntax>().Any(n=>n.Identifier.ValueText==rootCause.Identifier.ValueText)));
        return "First failure in "+rootCause.Identifier.ValueText+". Check the failing member against these dependencies and callers before patching:\n"+
            Clip(string.Join("\n",related.Select(t=>StudioApi(t.ToString()))),1800)+"\n";
    }
}
