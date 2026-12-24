using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using System.Text.RegularExpressions;

partial class Pilot {
    static bool AppFile(string path)=>path is "Program.cs" or "MyApp.csproj" ||
        Regex.IsMatch(path,@"\AModule\d{2}_[A-Za-z0-9_]{1,60}\.cs\z");
    static string[] AppSources(string path)=>Directory.GetFiles(path,"*.cs")
        .Where(f=>AppFile(Path.GetFileName(f))).OrderByDescending(f=>Path.GetFileName(f)=="Program.cs").ThenBy(f=>f,StringComparer.Ordinal).ToArray();

    // Keep a single logical source for line-based repairs, but compile and version the actual modules.
    static Dictionary<string,string> Modules(string code,bool complex){
        var single=new Dictionary<string,string>{{"Program.cs",code}};
        if(!complex && code.Length<5500 && code.Count(c=>c=='\n')<120)return single;
        var unit=SyntaxFactory.ParseCompilationUnit(code);
        if(unit.ContainsDiagnostics||unit.ContainsDirectives||unit.AttributeLists.Count>0||unit.Externs.Count>0)return single;
        var ns=unit.Members.Count==1 ? unit.Members[0] as BaseNamespaceDeclarationSyntax:null;
        var members=(ns?.Members??unit.Members).ToList();
        if(members.Any(m=>m is not (BaseTypeDeclarationSyntax or DelegateDeclarationSyntax or GlobalStatementSyntax)))return single;
        bool Entry(MemberDeclarationSyntax m)=>m is GlobalStatementSyntax || m.DescendantNodes().OfType<MethodDeclarationSyntax>().Any(x=>x.Identifier.ValueText=="Main");
        if(members.Count==1 && members[0] is ClassDeclarationSyntax c && c.ParameterList==null){
            var methods=c.Members.OfType<MethodDeclarationSyntax>().Where(x=>x.Identifier.ValueText!="Main").ToArray();
            if(c.Members.Count==1 && c.Members[0] is MethodDeclarationSyntax { Body:not null } main &&
                main.Identifier.ValueText=="Main" && main.ReturnType.ToString()=="void" && main.ParameterList.Parameters.Count==0 &&
                main.Modifiers.Any(SyntaxKind.StaticKeyword) && !main.Modifiers.Any(SyntaxKind.AsyncKeyword)){
                var body=main.WithAttributeLists(default).WithIdentifier(SyntaxFactory.Identifier("RunApplication"));
                var entry=main.WithBody(SyntaxFactory.Block(SyntaxFactory.ParseStatement("RunApplication();")));
                c=c.WithMembers(SyntaxFactory.List<MemberDeclarationSyntax>([entry,body]));
                methods=[body];
            }
            if(methods.Length>0 && methods.Length<c.Members.Count){
                if(!c.Modifiers.Any(SyntaxKind.PartialKeyword))c=c.AddModifiers(SyntaxFactory.Token(SyntaxKind.PartialKeyword).WithTrailingTrivia(SyntaxFactory.Space));
                members=[c.WithMembers(SyntaxFactory.List(c.Members.Where(x=>x is not MethodDeclarationSyntax m||m.Identifier.ValueText=="Main"))),
                    c.WithBaseList(null).WithAttributeLists(default).WithLeadingTrivia(default(SyntaxTriviaList)).WithMembers(SyntaxFactory.List<MemberDeclarationSyntax>(methods))];
            }
        }
        var rest=members.Where(m=>!Entry(m)).ToList();
        if(rest.Count is 0 or >99 || rest.Count==members.Count)return single;
        string Render(IEnumerable<MemberDeclarationSyntax> selected){
            var list=SyntaxFactory.List(selected);
            if(ns!=null)list=SyntaxFactory.SingletonList<MemberDeclarationSyntax>(ns.WithMembers(list));
            return unit.WithMembers(list).ToFullString().TrimEnd()+Environment.NewLine;
        }
        var files=new Dictionary<string,string>{{"Program.cs",Render(members.Where(Entry))}};
        int n=0;
        foreach(var m in rest){
            var name=m is BaseTypeDeclarationSyntax t?t.Identifier.ValueText:"Definitions";
            files[$"Module{++n:00}_{Regex.Replace(name,@"[^A-Za-z0-9_]","_")[..Math.Min(name.Length,60)]}.cs"]=Render([m]);
        }
        return files;
    }

    static string JoinModules(IEnumerable<string> sources){
        var list=sources.ToArray();
        if(list.Length==1)return list[0];
        var units=list.Select(x=>SyntaxFactory.ParseCompilationUnit(x)).ToArray();
        var namespaces=units.SelectMany(u=>u.Members).OfType<BaseNamespaceDeclarationSyntax>().ToArray();
        if(namespaces.Length==units.Length && units.All(u=>u.Members.Count==1) &&
            namespaces.All(ns=>ns.Name.ToString()==namespaces[0].Name.ToString()&&ns.Usings.ToString()==namespaces[0].Usings.ToString()) &&
            units.All(u=>u.Usings.ToString()==units[0].Usings.ToString())){
            var merged=namespaces[0].WithMembers(SyntaxFactory.List(namespaces.SelectMany(ns=>ns.Members)));
            return units[0].WithMembers(SyntaxFactory.SingletonList<MemberDeclarationSyntax>(merged)).ToFullString();
        }
        var imports=units.SelectMany(u=>u.Usings).DistinctBy(u=>u.ToString()).Select(u=>u.ToFullString().TrimEnd());
        string Body(MemberDeclarationSyntax m)=>m is FileScopedNamespaceDeclarationSyntax ns
            ? "namespace "+ns.Name+" {\n"+string.Join("\n",ns.Usings.Select(x=>x.ToFullString()))+"\n"+string.Join("\n",ns.Members.Select(x=>x.ToFullString()))+"\n}"
            : m.ToFullString();
        return string.Join("\n",imports)+"\n"+string.Join("\n",units.SelectMany(u=>u.Members).Select(Body));
    }

    static string AuditSummary(string exe){
        var folder=Path.GetDirectoryName(exe)!;
        var report=Path.Combine(folder,"requirements.txt");
        var files=AppSources(folder);
        string info=files.Length>1?"\nИзходен код · "+string.Join(", ",files.Select(Path.GetFileName)):"";
        info+=DeliverySummary(exe);
        if(!File.Exists(report))return info;
        var rows=File.ReadAllLines(report);
        return info+"\n"+rows.FirstOrDefault()+"\n"+string.Join("\n",rows.Skip(1).Where(x=>x.StartsWith("? ")))+"\nОтчет за изискванията • "+report;
    }
}
