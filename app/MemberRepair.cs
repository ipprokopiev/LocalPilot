using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;
using System.Text.Json.Nodes;

partial class Pilot {
    sealed record MissingFields(SyntaxNode Root,ClassDeclarationSyntax Owner,string[] Names,string Context){
        public static MissingFields? Find(string code,Fault[] faults){
            if(!faults.Any(f=>f.Detail.StartsWith("CS0103:")))return null;
            var root=ParseProgram(code);
            foreach(var owner in root.DescendantNodes().OfType<ClassDeclarationSyntax>()){
                if(owner.OpenBraceToken.IsMissing||owner.CloseBraceToken.IsMissing||owner.Modifiers.Any(SyntaxKind.StaticKeyword))continue;
                var methods=owner.Members.OfType<BaseMethodDeclarationSyntax>().Where(m=>!m.Modifiers.Any(SyntaxKind.StaticKeyword)).ToArray();
                var uses=methods.SelectMany(m=>m.DescendantNodes().OfType<IdentifierNameSyntax>())
                    .Where(id=>id.Parent is MemberAccessExpressionSyntax access&&access.Expression==id||
                        id.Parent is ForEachStatementSyntax loop&&loop.Expression==id||
                        id.Parent is AssignmentExpressionSyntax a&&a.Right==id).ToArray();
                var names=uses.Where(id=>faults.Any(f=>f.Line==id.GetLocation().GetLineSpan().StartLinePosition.Line+1&&
                    f.Detail.StartsWith("CS0103:")&&f.Detail.Contains("'"+id.Identifier.ValueText+"'")))
                    .Select(id=>id.Identifier.ValueText).Distinct().Where(name=>char.IsLower(name[0])&&
                        !owner.DescendantTokens().Any(t=>t.ValueText==name&&t.Parent is VariableDeclaratorSyntax or ParameterSyntax or PropertyDeclarationSyntax))
                    .Take(6).ToArray();
                if(names.Length==0)continue;
                var lines=LinesOf(code);
                var context=string.Join("\n",uses.Where(id=>names.Contains(id.Identifier.ValueText))
                    .Select(id=>lines[id.GetLocation().GetLineSpan().StartLinePosition.Line].Trim()).Distinct().Take(32));
                return new(root,owner,names,Clip(context,2500));
            }
            return null;
        }
        static readonly string[] Controls=["Button","Label","TextBox","RichTextBox","Panel","ListView","ListBox","ComboBox","CheckBox","RadioButton","DataGridView","FlowLayoutPanel","TableLayoutPanel","NumericUpDown","DateTimePicker","PictureBox","TreeView","ProgressBar","TrackBar","TabControl","MaskedTextBox"];
        public bool IsForm=>Owner.BaseList?.Types.Any(t=>t.Type.ToString() is "Form" or "System.Windows.Forms.Form")==true;
        public static string? RestoreParent(ClassDeclarationSyntax owner){
            if(owner.BaseList?.Types.Any(t=>t.Type.ToString() is "Form" or "System.Windows.Forms.Form")!=true||
                owner.DescendantNodes().OfType<IdentifierNameSyntax>().Any(id=>id.Identifier.ValueText is "Controls" or "Parent" or "Dock" or "Location" or "Anchor"))return null;
            var fields=owner.Members.OfType<FieldDeclarationSyntax>()
                .Where(f=>!f.Modifiers.Any(SyntaxKind.StaticKeyword)&&Controls.Contains(f.Declaration.Type.ToString().Split('.').Last()))
                .SelectMany(f=>f.Declaration.Variables).Where(v=>v.Initializer?.Value is BaseObjectCreationExpressionSyntax)
                .Select(v=>"this."+v.Identifier.Text).ToArray();
            if(fields.Length==0)return null;
            return "this.AutoScroll = true;\nthis.Controls.Add(new System.Windows.Forms.FlowLayoutPanel { Dock = System.Windows.Forms.DockStyle.Fill, AutoScroll = true, Controls = { "+string.Join(", ",fields)+" } });";
        }
        public Fix? InferControls(string code){
            if(!IsForm)return null;
            var fields=new JsonObject();
            foreach(var name in Names){
                var type=Controls.OrderByDescending(c=>c.Length).FirstOrDefault(c=>name.Equals(c,StringComparison.OrdinalIgnoreCase)||name.EndsWith(c,StringComparison.Ordinal));
                if(type==null)continue;
                var uses=Owner.DescendantNodes().OfType<IdentifierNameSyntax>().Where(x=>x.Identifier.ValueText==name).ToArray();
                var properties=uses.Select(x=>x.Parent).OfType<MemberAccessExpressionSyntax>().Where(x=>x.Expression.ToString()==name)
                    .Select(x=>x.Name.Identifier.ValueText).Distinct().ToArray();
                if(properties.Length==0||uses.Any(x=>x.Parent is ForEachStatementSyntax or ElementAccessExpressionSyntax))continue;
                var control=typeof(Control).Assembly.GetType("System.Windows.Forms."+type);
                if(control==null||properties.Any(p=>control.GetMember(p).Length==0))continue;
                fields[name]=type;
            }
            return fields.Count>0?Apply(code,fields.ToJsonString()):null;
        }
        public JsonObject Schema(){
            var properties=new JsonObject();var required=new JsonArray();
            foreach(var name in Names){
                var schema=new JsonObject{["type"]="string",["maxLength"]=350};
                if(IsForm)schema["enum"]=new JsonArray(Controls.Append("").Select(t=>(JsonNode?)JsonValue.Create(t)).ToArray());
                properties[name]=schema;
                required.Add(name);
            }
            return new(){["type"]="object",["properties"]=properties,["required"]=required,["additionalProperties"]=false};
        }
        public Fix Apply(string source,string raw){
            var obj=JsonNode.Parse(raw) as JsonObject;
            var entries=new List<string>();
            foreach(var name in Names){
                if(obj?[name] is not JsonValue v||!v.TryGetValue<string>(out var text)||string.IsNullOrWhiteSpace(text))continue;
                text=text.Trim();
                if(IsForm){
                    var type=text.Replace("System.Windows.Forms.","");
                    if(!Controls.Contains(type))continue;
                    text=$"private System.Windows.Forms.{type} {name} = new();";
                }
                if(text.Length>350||text.Contains('\n')||text.Contains('\r')||text.Contains('#')||
                    SyntaxFactory.ParseMemberDeclaration(text) is not FieldDeclarationSyntax field||field.ContainsDiagnostics||
                    field.Declaration.Variables.Count!=1||field.Declaration.Variables[0].Identifier.ValueText!=name||
                    field.Declaration.Variables[0].Initializer?.Value is not (BaseObjectCreationExpressionSyntax or ArrayCreationExpressionSyntax or ImplicitArrayCreationExpressionSyntax or LiteralExpressionSyntax or CollectionExpressionSyntax)||
                    field.Declaration.Variables[0].Initializer!.Value.IsKind(SyntaxKind.NullLiteralExpression)||
                    field.AttributeLists.Count!=0||field.Modifiers.Any(m=>!m.IsKind(SyntaxKind.PrivateKeyword)&&!m.IsKind(SyntaxKind.ReadOnlyKeyword))||
                    field.DescendantNodes().Any(n=>n is InvocationExpressionSyntax or AnonymousFunctionExpressionSyntax)||
                    field.DescendantTrivia().Any(t=>!t.IsKind(SyntaxKind.WhitespaceTrivia)))continue;
                entries.Add(text);
            }
            if(entries.Count==0)throw new InvalidDataException("Няма валидни декларации за липсващите полета.");
            var eol=source.Contains("\r\n")?"\r\n":"\n";
            var indent=new string(' ',Owner.GetLocation().GetLineSpan().StartLinePosition.Character+4);
            var position=Owner.OpenBraceToken.Span.End;
            return AssembleFix(Root,[new TextChange(new TextSpan(position,0),eol+indent+string.Join(eol+indent,entries)+eol)],source)
                ??throw new InvalidDataException("Декларациите водят до синтактична грешка.");
        }
    }
}
