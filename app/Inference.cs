using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;

partial class Pilot{
    // Try one local boolean simplification at a time, retaining it only if
    // the same UI suite improves without losing a previously passing check.
    static IEnumerable<Fix> ConditionCandidates(string code,TestResult result){
        if(!System.Text.RegularExpressions.Regex.IsMatch(result.Log,@"FAIL\s+\S*\d\d|FAIL\s+\S*\d[.,]\d")||!result.Log.Contains("FAIL")||!result.Log.Contains("OK   ")||result.Failure.StartsWith("Layout:"))yield break;
        var root=ParseProgram(code);
        foreach(var branch in root.DescendantNodes().OfType<IfStatementSyntax>()){
            if(branch.Else==null||branch.Condition is not BinaryExpressionSyntax condition||
               !condition.IsKind(SyntaxKind.LogicalOrExpression)&&!condition.IsKind(SyntaxKind.LogicalAndExpression))continue;
            if(condition.DescendantNodes().Any(n=>n is InvocationExpressionSyntax or AssignmentExpressionSyntax))continue;
            var writes=branch.DescendantNodes().OfType<AssignmentExpressionSyntax>()
                .Where(a=>a.Left is MemberAccessExpressionSyntax x&&x.Name.Identifier.Text=="Text").ToArray();
            if(writes.Length!=2||writes[0].Left.ToString()!=writes[1].Left.ToString()||
                !writes.Any(w=>w.IsKind(SyntaxKind.AddAssignmentExpression)))continue;
            foreach(var operand in new[]{condition.Left,condition.Right}){
                if(!operand.ToString().Contains(writes[0].Left.ToString(),StringComparison.Ordinal))continue;
                var fix=AssembleFix(root,[new TextChange(condition.Span,operand.ToString())],code);
                if(fix!=null)yield return fix;
            }
        }
    }
    static bool PreservedChecks(TestResult old,TestResult next){
        static IEnumerable<string> Keys(TestResult r)=>r.Log.Split('\n').Where(x=>x.StartsWith("OK   ")).Select(x=>x.Split('→')[0].Trim());
        return next.FailCount<old.FailCount&&!Keys(old).Except(Keys(next)).Any();
    }
    static Fix? UiEvidenceFix(string code,TestResult result){
        var root=ParseProgram(code);
        var changes=new List<TextChange>();
        // Floating-point division can yield nonfinite values without throwing.
        // Reuse the program's existing error path, only for a simple numeric local
        // inside a try that has an explicit divide-by-zero handler.
        if(System.Text.RegularExpressions.Regex.IsMatch(result.Failure,@"(?i)Infinity|NaN|∞")){
            foreach(var attempt in root.DescendantNodes().OfType<TryStatementSyntax>()){
                var handler=attempt.Catches.FirstOrDefault(x=>x.Declaration?.Type.ToString() is "DivideByZeroException" or "System.DivideByZeroException");
                if(handler==null||attempt.Parent is not BlockSyntax block||attempt.FirstAncestorOrSelf<MethodDeclarationSyntax>() is not {} method||
                    method.ReturnType.ToString()!="void")continue;
                var outputs=handler.Block.DescendantNodes().OfType<AssignmentExpressionSyntax>()
                    .Where(x=>x.Left.ToString().EndsWith(".Text")&&x.Right.IsKind(SyntaxKind.StringLiteralExpression)).Select(x=>x.Left.ToString()).ToArray();
                var next=block.Statements.SkipWhile(s=>s!=attempt).Skip(1).FirstOrDefault();
                if(next is not ExpressionStatementSyntax {Expression:AssignmentExpressionSyntax write}||!outputs.Contains(write.Left.ToString())
                    ||write.Right is not InvocationExpressionSyntax {Expression:MemberAccessExpressionSyntax render}
                    ||render.Name.Identifier.Text!="ToString"||render.Expression is not IdentifierNameSyntax number)continue;
                if(!block.Statements.OfType<LocalDeclarationStatementSyntax>().Any(s=>s.Declaration.Type.ToString() is "double" or "float"
                    &&s.Declaration.Variables.Any(v=>v.Identifier.Text==number.Identifier.Text)))continue;
                var expr=write.Right.ToString();
                var label=handler.Block.DescendantNodes().OfType<AssignmentExpressionSyntax>().First(x=>x.Left.ToString()==write.Left.ToString()&&x.Right.IsKind(SyntaxKind.StringLiteralExpression)).Right;
                changes.Add(new(write.Right.Span,"double.IsFinite("+number+") ? "+expr+" : "+label));
            }
        }
        const string missing="Липсващи или дублирани бутони: ";
        if(result.Failure.StartsWith(missing)){
            var arrays=root.DescendantNodes().OfType<InitializerExpressionSyntax>()
                .Where(a=>a.Expressions.Count>=5&&a.Expressions.All(e=>e.IsKind(SyntaxKind.StringLiteralExpression))&&
                     a.Parent is EqualsValueClauseSyntax or ArrayCreationExpressionSyntax or ImplicitArrayCreationExpressionSyntax)
                .Where(a=>a.Expressions.Count(e=>e.GetFirstToken().ValueText.All(char.IsDigit))>=5).ToArray();
            if(arrays.Length==1){
                var array=arrays[0];
                var keys=array.Expressions.Select(e=>e.GetFirstToken().ValueText).ToHashSet();
                var extra=result.Failure[missing.Length..].Where(k=>!keys.Contains(k.ToString())&&
                    root.DescendantNodes().OfType<LiteralExpressionSyntax>().Any(n=>n.Token.ValueText==k.ToString()&&
                    n.Ancestors().Any(a=>a is BinaryExpressionSyntax or CaseSwitchLabelSyntax or SwitchExpressionArmSyntax)))
                    .Distinct().Select(k=>SymbolDisplay.FormatLiteral(k.ToString(),true)).ToArray();
                if(extra.Length>0)changes.Add(new(new TextSpan(array.Expressions[^1].Span.End,0),", "+string.Join(", ",extra)));
            }
        }
        if(result.Log.Contains("FAIL")&&!result.Failure.StartsWith("Layout:")){
            foreach(var call in root.DescendantNodes().OfType<InvocationExpressionSyntax>()){
                if(call.Expression.ToString() is not ("decimal.Parse" or "double.Parse" or "float.Parse")||call.ArgumentList.Arguments.Count!=1)continue;
                if(call.ArgumentList.Arguments[0].Expression is not InvocationExpressionSyntax norm||
                    norm.Expression is not MemberAccessExpressionSyntax method||method.Name.Identifier.Text!="Replace")continue;
                var args=norm.ArgumentList.Arguments;
                if(args.Count!=2||args[0].Expression.GetFirstToken().ValueText!=","||args[1].Expression.GetFirstToken().ValueText!=".")continue;
                changes.Add(new(new TextSpan(norm.Span.End,0),", System.Globalization.CultureInfo.InvariantCulture"));
            }
        }
        return AssembleFix(root,changes,code);
    }
    // Only attach a local panel whose only uses are adding children in the same form method.
    static Fix? UnattachedPanels(string source){
        var syntax=ParseProgram(source);
        var changes=new List<TextChange>();
        foreach(var local in syntax.DescendantNodes().OfType<LocalDeclarationStatementSyntax>()){
            if(local.Declaration.Variables.Count!=1 || local.Parent is not BlockSyntax block ||
               block.Parent is not (MethodDeclarationSyntax or ConstructorDeclarationSyntax) ||
               block.Parent.Parent is not ClassDeclarationSyntax owner ||
               owner.BaseList?.Types.Any(t=>t.Type.ToString() is "Form" or "System.Windows.Forms.Form")!=true ||
               !block.Statements.Any(s=>s.ToString().StartsWith("this.Controls.Add(")||s.ToString().StartsWith("Controls.Add(")))continue;
            var variable=local.Declaration.Variables[0];
            if(variable.Initializer?.Value is not ObjectCreationExpressionSyntax panel ||
               panel.Type.ToString() is not ("TableLayoutPanel" or "FlowLayoutPanel" or "Panel"))continue;
            string name=variable.Identifier.Text;
            var uses=block.DescendantNodes().OfType<IdentifierNameSyntax>().Where(x=>x.Identifier.Text==name).ToList();
            if(uses.Count==0||uses.Any(x=>x.Parent?.Parent?.Parent is not InvocationExpressionSyntax call ||
                call.Expression.ToString()!=name+".Controls.Add"||call.Parent?.Parent!=block))continue;
            var last=uses.Last().Ancestors().OfType<ExpressionStatementSyntax>().First();
            changes.Add(new(new TextSpan(last.Span.End,0),"\n"+name+".AutoSize = true; "+name+".Dock = DockStyle.Top; this.Controls.Add("+name+");"));
        }
        return AssembleFix(syntax,changes,source);
    }
    // A cached field initialized before the user selects an item can point at the wrong row.
    static Fix? StaleSelection(string source){
        var syntax=ParseProgram(source);
        foreach(var branch in syntax.DescendantNodes().OfType<IfStatementSyntax>()){
            if(branch.Parent is not BlockSyntax block||block.Parent is not MethodDeclarationSyntax method||
                method.Parent is not ClassDeclarationSyntax type||branch!=block.Statements.First())continue;
            foreach(var call in branch.Statement.DescendantNodesAndSelf().OfType<InvocationExpressionSyntax>()){
                if(call.Expression is not MemberAccessExpressionSyntax {Name.Identifier.ValueText:"RemoveAt",Expression:MemberAccessExpressionSyntax {Name.Identifier.ValueText:"Items"} items} ||
                   call.ArgumentList.Arguments.Count!=1 || call.ArgumentList.Arguments[0].Expression is not IdentifierNameSyntax index)continue;
                string list=items.Expression.ToString(),id=index.Identifier.Text;
                if(items.Expression is not (IdentifierNameSyntax or MemberAccessExpressionSyntax {Expression:ThisExpressionSyntax}) ||
                   !branch.Condition.ToString().Contains(list+".SelectedItem != null")||
                   !branch.Condition.ToString().Contains(id+" >= 0")||method.ToString().Contains(list+".SelectedIndex")||
                   type.ToString().Contains("SelectedIndexChanged"))continue;
                var fields=type.Members.OfType<FieldDeclarationSyntax>().Select(f=>f.Declaration);
                if(!fields.Any(f=>f.Type.ToString()=="int"&&f.Variables.Any(v=>v.Identifier.Text==id&&v.Initializer?.Value.ToString()=="-1")) ||
                   !fields.Any(f=>f.Type.ToString() is "ListBox" or "ComboBox" && f.Variables.Any(v=>v.Identifier.Text==list.Split('.').Last())))continue;
                // Snapshot once. Notifications after the first removal may recompute a field before the second.
                var reads=branch.DescendantNodes().OfType<IdentifierNameSyntax>().Where(x=>x.Identifier.Text==id).ToArray();
                if(reads.Any(x=>x.Parent is MemberAccessExpressionSyntax or AssignmentExpressionSyntax or PrefixUnaryExpressionSyntax or PostfixUnaryExpressionSyntax))continue;
                string snapshot="selectedRow";
                while(method.ToString().Contains(snapshot))snapshot+="_";
                var edits=reads.Select(x=>new TextChange(x.Span,snapshot)).ToList();
                edits.Add(new(new TextSpan(branch.SpanStart,0),"var "+snapshot+" = "+list+".SelectedIndex; "));
                return AssembleFix(syntax,edits,source);
            }
        }
        return null;
    }
    static Fix? InferredFix(string source,string log){
        var root=ParseProgram(source);
        var faults=ReadFaults(log);
        if(faults.Any(f=>f.Detail.StartsWith("LP311:")))return UnattachedPanels(source);
        if(faults.Any(f=>f.Detail.StartsWith("LP312:")))return StaleSelection(source);
        if(log.Contains("error CS5001:")&&!root.DescendantNodes().OfType<MethodDeclarationSyntax>().Any(m=>m.Identifier.ValueText=="Main")){
            var forms=root.DescendantNodes().OfType<ClassDeclarationSyntax>().Where(c=>
                c.BaseList?.Types.Any(t=>t.Type.ToString() is "Form" or "System.Windows.Forms.Form")==true).ToArray();
            if(forms.Length==1&&forms[0] is {} form&&form.TypeParameterList==null&&
                form.Parent is CompilationUnitSyntax or BaseNamespaceDeclarationSyntax&&
                !form.Modifiers.Any(SyntaxKind.AbstractKeyword)&&!form.OpenBraceToken.IsMissing&&
                (!form.Members.OfType<ConstructorDeclarationSyntax>().Any()||
                 form.Members.OfType<ConstructorDeclarationSyntax>().Any(c=>!c.Modifiers.Any(SyntaxKind.StaticKeyword)&&c.ParameterList.Parameters.Count==0))){
                string main=$"\n    [System.STAThread]\n    private static void Main()\n    {{\n        System.Windows.Forms.Application.EnableVisualStyles();\n        System.Windows.Forms.Application.Run(new {form.Identifier.Text}());\n    }}\n";
                return AssembleFix(root,[new TextChange(new TextSpan(form.OpenBraceToken.Span.End,0),main)],source);
            }
        }
        if(MissingFields.Find(source,faults)?.InferControls(source) is {} controls)return controls;
        bool At(SyntaxNode n,string number){
            var s=n.GetLocation().GetLineSpan();
            return faults.Any(f=>f.Line>s.StartLinePosition.Line&&f.Line<=s.EndLinePosition.Line+1&&f.Detail.StartsWith(number+":"));
        }
        var changes=new List<TextChange>();
        foreach(var access in root.DescendantNodes().OfType<MemberAccessExpressionSyntax>()){
            if(access.Expression is not IdentifierNameSyntax id||!At(id,"CS0103"))continue;
            var name=id.Identifier.ValueText;
            if(!faults.Any(f=>f.Detail.StartsWith("CS0103:")&&f.Detail.Contains("'"+name+"'")))continue;
            var matches=typeof(object).Assembly.GetExportedTypes().Where(t=>t.Name==name&&!t.IsNested&&t.Namespace?.StartsWith("System.")==true&&
                t.GetMember(access.Name.Identifier.ValueText,System.Reflection.BindingFlags.Public|System.Reflection.BindingFlags.Static).Length>0).Take(2).ToArray();
            if(matches.Length==1)changes.Add(new(id.Span,"global::"+matches[0].FullName));
        }
        foreach(var type in root.DescendantNodes().OfType<ClassDeclarationSyntax>()){
            var pair=type.Members.OfType<ConstructorDeclarationSyntax>()
                .Where(c=>!c.Modifiers.Any(SyntaxKind.StaticKeyword)&&c.ParameterList.Parameters.Count==0).ToArray();
            if(pair.Length==2&&pair.Any(c=>At(c,"CS0111"))&&pair.Any(c=>c.Body?.Statements.Count>0)){
                var empty=pair.FirstOrDefault(c=>c.Body?.Statements.Count==0&&c.Initializer==null&&c.AttributeLists.Count==0&&!c.ContainsDirectives);
                if(empty!=null && pair[0].Modifiers.ToString()==pair[1].Modifiers.ToString()){
                    int line=empty.GetLocation().GetLineSpan().StartLinePosition.Line+1;
                    return new(source.Remove(empty.SpanStart,empty.Span.Length),"@@ Дублиран празен конструктор · ред "+line+"\n- "+empty+"\n",line.ToString());
                }
            }
        }
        foreach(var attr in root.DescendantNodes().OfType<AttributeListSyntax>()){
            if(attr.Parent is FieldDeclarationSyntax && attr.Attributes.Count==1 && At(attr,"CS0592") &&
               attr.Attributes[0].Name.ToString() is "Designer" or "DesignerAttribute" or "System.ComponentModel.Designer")
                changes.Add(new(attr.Span,""));
        }
        foreach(var call in root.DescendantNodes().OfType<InvocationExpressionSyntax>()){
            if(At(call,"CS0103") && call.Expression.ToString()=="InitializeComponent" && call.ArgumentList.Arguments.Count==0 &&
                call.Parent is ExpressionStatementSyntax statement && statement.Parent is BlockSyntax &&
                call.Ancestors().OfType<ClassDeclarationSyntax>().FirstOrDefault() is {} owner){
                if(owner.DescendantNodes().OfType<InvocationExpressionSyntax>().Any(n=>n.Expression.ToString().Contains("Controls.Add")))
                    changes.Add(new(statement.Span,""));
                else if(statement.Parent.Parent is ConstructorDeclarationSyntax&&MissingFields.RestoreParent(owner) is {} attach)
                    changes.Add(new(statement.Span,attach));
            }
            var args=call.ArgumentList.Arguments;
            if(At(call,"CS1503") && call.Expression.ToString()=="Array.IndexOf" && args.Count==2 &&
                args[0].Expression is MemberAccessExpressionSyntax collection && collection.Name.Identifier.ValueText=="Items" &&
                args[1].Expression is not InvocationExpressionSyntax)
                changes.Add(new(call.Span,collection+".IndexOf("+args[1]+")"));
        }
        foreach(var creation in root.DescendantNodes().OfType<ObjectCreationExpressionSyntax>()){
            if(!At(creation,"CS1503")||creation.Type.ToString() is not ("Font" or "System.Drawing.Font"))continue;
            if(creation.ArgumentList?.Arguments is {Count:3} a && a[0].ToString() is "this.Font" or "Font" &&
                a[1].Expression.IsKind(SyntaxKind.NumericLiteralExpression)&&a[2].ToString().Contains("FontStyle."))
                changes.Add(new(a[0].Span,a[0]+".FontFamily"));
        }
        if(changes.Count!=0)return AssembleFix(root,changes,source);
        foreach(var import in root.DescendantNodes().OfType<UsingDirectiveSyntax>()){
            if(import.Alias==null&&At(import,"CS0246"))changes.Add(new(import.Span,""));
        }
        foreach(var declaration in root.DescendantNodes().OfType<VariableDeclarationSyntax>()){
            if(declaration.Type is not ArrayTypeSyntax array||declaration.Variables.Count!=1||
                declaration.Variables[0].Initializer?.Value is not InitializerExpressionSyntax elements||
                elements.Expressions.Count==0||!At(elements,"CS0029"))continue;
            var kinds=elements.Expressions.Select(e=>e.Kind()).Distinct().ToList();
            if(kinds.Count!=1)continue;
            string type=kinds[0] switch{SyntaxKind.StringLiteralExpression=>"string",SyntaxKind.CharacterLiteralExpression=>"char",_=>""};
            if(type!=""&&type!=array.ElementType.ToString())changes.Add(new(array.ElementType.Span,type));
        }
        foreach(var create in root.DescendantNodes().OfType<ObjectCreationExpressionSyntax>()){
            if(!At(create,"CS1503")||create.Type.ToString() is not ("Font" or "System.Drawing.Font"))continue;
            var args=create.ArgumentList?.Arguments;
            if(args?.Count is 1 or 2&&args.Value[0].Expression.IsKind(SyntaxKind.NumericLiteralExpression)&&
                (args.Value.Count==1||args.Value[1].Expression.ToString().Contains("FontStyle.")))
                changes.Add(new(new TextSpan(args.Value[0].SpanStart,0),"System.Drawing.SystemFonts.DefaultFont.FontFamily, "));
        }
        foreach(var invocation in root.DescendantNodes().OfType<InvocationExpressionSyntax>()){
            if(invocation.Expression is not MemberAccessExpressionSyntax access||access.Name.Identifier.ValueText!="TryParse"||
                !At(invocation,"CS1620")&&!At(invocation,"CS1501"))continue;
            var a=invocation.ArgumentList.Arguments;
            if(a.Count is not (1 or 3)||a.Any(x=>x.RefKindKeyword.Kind()!=SyntaxKind.None))continue;
            if(access.Expression.ToString() is not ("int" or "decimal" or "float" or "double" or "long" or "short" or "DateTime" or "bool" or "Guid"))continue;
            changes.Add(new(new TextSpan(a[^1].Span.End,0),", out _"));
        }
        return AssembleFix(root,changes,source);
    }
    static Fix? AssembleFix(SyntaxNode root,List<TextChange> changes,string source){
        if(changes.Count==0)return null;
        var original=root.SyntaxTree.GetText();
        var next=original.WithChanges(changes.OrderBy(t=>t.Span.Start));
        var lines=changes.Select(c=>original.Lines.GetLineFromPosition(c.Span.Start).LineNumber).Distinct().Order().ToArray();
        if(SyntaxErrors(next.ToString())>SyntaxErrors(source))return null;
        var diff=string.Concat(changes.OrderBy(t=>t.Span.Start).Select(t=>
            $"@@ ред {original.Lines.GetLineFromPosition(t.Span.Start).LineNumber+1}\n- {original.ToString(t.Span)}\n+ {t.NewText}\n"));
        return new(next.ToString(),diff,string.Join(", ",lines.Select(i=>i+1)));
    }
}
