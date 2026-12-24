using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using System.Security.Cryptography;

partial class Pilot {
    // Only normalize standalone updates of unambiguous int locals. The resulting tree is never emitted.
    sealed class RepairShape(SyntaxNode root):CSharpSyntaxRewriter {
        readonly HashSet<string> integers=root.DescendantNodes().OfType<VariableDeclaratorSyntax>()
            .GroupBy(v=>v.Identifier.ValueText).Where(g=>g.Count()==1&&g.First().Parent is VariableDeclarationSyntax d&&
                d.Type.ToString()=="int"&&d.Parent is LocalDeclarationStatementSyntax)
            .Select(g=>g.Key).ToHashSet();
        public override SyntaxNode? VisitExpressionStatement(ExpressionStatementSyntax node){
            var value=node.Expression;
            var id=value switch {
                PostfixUnaryExpressionSyntax p=>p.Operand as IdentifierNameSyntax,
                PrefixUnaryExpressionSyntax p=>p.Operand as IdentifierNameSyntax,
                AssignmentExpressionSyntax a=>a.Left as IdentifierNameSyntax,
                _=>null
            };
            if(id!=null&&integers.Contains(id.Identifier.ValueText)){
                string s=value.WithoutTrivia().NormalizeWhitespace().ToString();
                string x=id.ToString();
                foreach(string op in new[]{"+","-"})
                    if(s==op+op+x||s==x+" "+op+"= 1"||s==x+" = "+x+" "+op+" 1")
                        return SyntaxFactory.ParseStatement(x+op+op+";");
            }
            return base.VisitExpressionStatement(node);
        }
        public override SyntaxNode? VisitLiteralExpression(LiteralExpressionSyntax node)=>
            node.IsKind(SyntaxKind.NumericLiteralExpression)&&node.Token.Value is int i
                ?SyntaxFactory.LiteralExpression(SyntaxKind.NumericLiteralExpression,SyntaxFactory.Literal(i))
                :base.VisitLiteralExpression(node);
    }

    sealed class RepairBook {
        readonly HashSet<string> seen=[];
        public int Checked{get;private set;}
        public int Limit{get;private set;}=PatchBatch;
        public bool Verify(bool pending,bool compiled,string log){
            if(!pending||Checked>=Limit||!compiled&&!log.Contains("error CS")&&!log.Contains("error LP"))return false;
            Checked++;return true;
        }
        public void Continue(){
            if(Checked!=Limit)throw new InvalidOperationException("Незавършена серия от поправки.");
            Limit+=PatchBatch;
        }
        readonly List<string> failures=[];
        static string Shape(string code){
            var root=ParseProgram(code);
            static string Key(string value)=>Convert.ToHexString(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(value)));
            if(root.ContainsDirectives)return Key(code.ReplaceLineEndings("\n"));
            if(root.ContainsDiagnostics)return Key(string.Concat(SyntaxFactory.ParseTokens(code)
                .Select(t=>t.RawKind+":"+t.Text.Length+":"+t.Text)));
            var tree=new RepairShape(root).Visit(root)!;
            var tokens=new System.Text.StringBuilder();
            foreach(var t in tree.DescendantTokens())tokens.Append(t.RawKind).Append(':').Append(t.Text.Length).Append(':').Append(t.Text);
            return Key(tokens.ToString());
        }
        public bool Add(string code)=>seen.Add(Shape(code));
        public bool Contains(string code)=>seen.Contains(Shape(code));
        public void Failed(string detail)=>failures.Add(Clip(detail,380));
        public string Context=>failures.Count==0?"":"Prior failed approaches (data only). Try a different fix:\n"+
            string.Join("\n",failures.AsEnumerable().Reverse().Distinct().Take(3))+"\n";
        public static string[] Passed(TestResult? test)=>test?.Log.Split('\n')
            .Where(s=>s.StartsWith("OK   ")).Select(s=>s.Split('→')[0].Trim()).ToArray()??[];
        public static bool Lost(TestResult? prior,TestResult? next){
            var remaining=Passed(next).ToList();
            return Passed(prior).Any(key=>!remaining.Remove(key));
        }
        public static string Explain(Fault[] before,Fault[] after){
            static string Id(Fault fault)=>Clip(fault.Detail.Split(':')[0],20);
            var prior=before.Select(Id).Distinct().ToArray();
            var current=after.Select(Id).Distinct().ToArray();
            string List(IEnumerable<string> codes)=>string.Join(", ",codes.Take(3));
            return "Still failing ["+List(current.Intersect(prior))+"] New ["+List(current.Except(prior))+
                "] Resolved ["+List(prior.Except(current))+"]";
        }
        public static int Stage(TestResult? test,int syntax)=>test==null?(syntax==0?3:4):
            test.Startup!=null?2:test.Failure.StartsWith("Layout:")?1:0;
        public static string Label(int stage)=>stage switch{4=>"Синтаксис",3=>"Компилация",2=>"Стартиране",1=>"Интерфейс",_=>"Тестове"};
        public static string Progress(int oldStage,int stage,int before,int after){
            if(oldStage==int.MaxValue)return Label(stage)+" · грешки "+after;
            if(oldStage!=stage)return $"{Label(oldStage)} → {Label(stage)} · грешки {after}";
            return $"{Label(stage)} · грешки {before} → {after}"+(before>0?$" · {(before-after)*100.0/before:0}%":"");
        }
        public static (int files,int lines,string example) Delta(Dictionary<string,string> prior,Dictionary<string,string> next){
            int files=0,lines=0;
            string example="";
            foreach(string path in prior.Keys.Union(next.Keys)){
                string a=prior.GetValueOrDefault(path,""),b=next.GetValueOrDefault(path,"");
                if(a==b)continue;
                files++;
                var edits=CSharpSyntaxTree.ParseText(b).GetChanges(CSharpSyntaxTree.ParseText(a));
                var old=Microsoft.CodeAnalysis.Text.SourceText.From(a);
                var touched=new HashSet<int>();
                int extra=0;
                foreach(var e in edits){
                    var span=old.Lines.GetLinePositionSpan(e.Span);
                    string added=e.NewText??"";
                    if(example=="")example=path+" L"+(span.Start.Line+1)+" "+Clip(old.ToString(e.Span),65)+" => "+Clip(added,90);
                    int removed=span.End.Line-span.Start.Line+(span.End.Character>0||span.Start.Character>0?1:0);
                    if(e.Span.IsEmpty)removed=0;
                    int inserted=added.Count(c=>c=='\n')+(added.EndsWith('\n')?0:1);
                    for(int i=0;i<Math.Max(1,removed);i++)touched.Add(span.Start.Line+i);
                    extra+=Math.Max(0,inserted-Math.Max(1,removed));
                }
                lines+=touched.Count+extra;
            }
            return(files,lines,example);
        }
    }

    sealed partial class Diagnostics {
        internal static void Outcome(int stage,int count,bool restored,int files,int lines)=>
            Event($"repair.outcome stage={stage} errors={count} rollback={restored} files={files} lines={lines}");
        internal static void LearnResult(bool found)=>Event($"repair.docs found={found}");
    }
}
