using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

partial class Pilot {
    static bool ButtonQuestion(string q)=>!q.StartsWith('/')&&
        Regex.IsMatch(q,@"(?i)\b(бутон(?:а|ът|и|ите)?|button)\b")&&
        Regex.IsMatch(q,@"(?i)^(?:а\s+|кажи ми\s+|обясни ми\s+)?(?:какво|как|за какво|каква|какви|обясни|what|how)\b|\bкакво (?:прави|става|ще стане)\b");
    static string ExplainButton(string folder,string question){
        const string unknown="Не мога да потвърдя действието от текущия код.";
        var path=Path.Combine(folder,"Program.cs");
        if(!PilotProject(folder)||new FileInfo(path).Length>1000000)return unknown+" Провери избрания проект и Program.cs.";
        var tree=CSharpSyntaxTree.ParseText(JoinModules(AppSources(folder).Select(File.ReadAllText)));
        if(tree.GetDiagnostics().Any(d=>d.Severity==DiagnosticSeverity.Error))return unknown+" Program.cs съдържа синтактични грешки.";
        var rootNode=tree.GetRoot();
        var assignments=rootNode.DescendantNodes().OfType<AssignmentExpressionSyntax>().ToArray();
        static string Id(ExpressionSyntax expr)=>expr.ToString().Replace("this.","");
        static string? NameOfCreation(SyntaxNode? node)=>node?.Parent switch{
            EqualsValueClauseSyntax {Parent:VariableDeclaratorSyntax variable}=>variable.Identifier.ValueText,
            AssignmentExpressionSyntax set=>Id(set.Left),_=>null};
        static string Norm(string text)=>Regex.Replace(text.ToLowerInvariant().Replace("&",""),@"[^\p{L}\p{N}+*/=−-]+"," ").Trim();
        var labels=new List<(string name,string label)>();
        foreach(var creation in rootNode.DescendantNodes().OfType<ObjectCreationExpressionSyntax>()){
            if(creation.Type.ToString().Split('.').Last()!="Button"||NameOfCreation(creation) is not string id)continue;
            var texts=assignments.Where(a=>Id(a.Left)==id+".Text"||a.Parent==creation.Initializer&&Id(a.Left)=="Text").ToArray();
            if(texts.Length==1&&texts[0].Right is LiteralExpressionSyntax literal&&literal.Token.Value is string text&&Norm(text)!="")
                labels.Add((id,text));
        }
        if(labels.Count==0)return unknown+" Не открих еднозначни надписи на бутоните.";
        string q=Norm(question);
        var tail=Regex.Match(q,@"(?:^| )(?:бутон(?:а|ът|и|ите)?|button)(?: |$)(.*)$").Groups[1].Value;
        var exact=labels.Where(x=>Norm(x.label)==tail).ToList();
        var matches=exact.Count>0?exact:labels.Where(x=>(" "+q+" ").Contains(" "+Norm(x.label)+" ")||
            tail!=""&&(" "+Norm(x.label)+" ").Contains(" "+tail+" ")).ToList();
        if(matches.Count!=1){
            var options=matches.Count==0?labels:matches;
            return (matches.Count==0?"Не открих такъв бутон в Program.cs.":"Има няколко съвпадения.")+" Кой бутон имаш предвид?\n"+string.Join("\n",options.Take(20).Select(x=>"• "+x.label));
        }
        var selected=matches[0];
        var handlers=assignments.Where(a=>Id(a.Left)==selected.name+".Click").ToArray();
        if(handlers.Length!=1||!handlers[0].IsKind(SyntaxKind.AddAssignmentExpression))return unknown+" Не открих единствен обработчик Click за „"+selected.label+"“.";
        var rhs=handlers[0].Right;
        SyntaxNode? body=rhs is AnonymousFunctionExpressionSyntax fn?fn.Body:null;
        if(body==null){
            var methods=rootNode.DescendantNodes().OfType<MethodDeclarationSyntax>().Where(m=>m.Identifier.ValueText==Id(rhs)).ToArray();
            if(methods.Length==1)body=(SyntaxNode?)methods[0].Body??methods[0].ExpressionBody?.Expression;
        }
        if(body==null)return unknown+" Провери "+selected.name+".Click.";
        var expr=body is BlockSyntax {Statements.Count:1} block&&block.Statements[0] is ExpressionStatementSyntax statement?statement.Expression:body as ExpressionSyntax;
        string? meaning=null;
        if(expr is AssignmentExpressionSyntax a1&&a1.IsKind(SyntaxKind.SimpleAssignmentExpression)&&a1.Left is MemberAccessExpressionSyntax member&&member.Name.Identifier.ValueText=="Text"&&a1.Right is LiteralExpressionSyntax value&&value.Token.Value is string str){
            var name=Id(member.Expression);
            bool input=rootNode.DescendantNodes().OfType<ObjectCreationExpressionSyntax>().Any(o=>NameOfCreation(o)==name&&o.Type.ToString().Split('.').Last()=="TextBox");
            string where=input?"текстовото поле":"свойството "+Id(member);
            meaning=str==""?"изчиства "+where:"задава стойност „"+str+"“ в "+where+", независимо от предишното съдържание";
        }else if(expr is InvocationExpressionSyntax call&&call.Expression is MemberAccessExpressionSyntax clear&&clear.Name.Identifier.ValueText=="Clear"&&call.ArgumentList.Arguments.Count==0){
            meaning="извиква Clear() върху "+Id(clear.Expression);
        }
        var evidence=meaning!=null?(SyntaxNode)expr!:body;
        var line=evidence.GetLocation().GetLineSpan().StartLinePosition.Line+1;
        var explanation=meaning==null?"За „"+selected.label+"“ намерих следния код при натискане.":"Бутонът „"+selected.label+"“ "+meaning+".";
        return explanation+"\n\nОбединен код · ред "+line+"\n\u0060\u0060\u0060csharp\n"+Clip(evidence.ToString(),1800)+(meaning!=null?";":"")+"\n\u0060\u0060\u0060";
    }
    void AnswerButton(string question){
        if(monitorPane.Visible)ToggleView(false);
        input.Clear();Say("ТИ",question);
        string answer;
        try{answer=ExplainButton(recentApp!,question);}
        catch(Exception e)when(e is IOException or UnauthorizedAccessException){answer="Не успях да проверя Program.cs. "+e.Message;}
        Say("LocalPilot",answer);history.Add(new("user",question));history.Add(new("assistant",answer));Persist();
    }
}
