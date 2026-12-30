using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using System.Text;
using System.Text.Json;
partial class Pilot {
    sealed class FunctionProgress(string file){
        readonly StringBuilder source=new();
        public string Prefix {get;private set;}="";
        public string Tail=>source.ToString(Math.Max(0,source.Length-1700),Math.Min(source.Length,1700));
        public void Add(string chunk){
            source.Append(chunk);
            if(chunk.IndexOfAny(['}',';'])<0)return;
            var text=source.ToString().TrimStart();
            if(text.StartsWith("```")&&text.IndexOf('\n') is int n&&n>=0)text=text[(n+1)..];
            var tree=SyntaxFactory.ParseCompilationUnit(text);
            var method=tree.DescendantNodes().OfType<BaseMethodDeclarationSyntax>()
                .LastOrDefault(m=>!m.ContainsDiagnostics&&(m.Body!=null||m.ExpressionBody!=null));
            if(method==null||method.Span.End<=Prefix.Length||tree.GetDiagnostics().Any(d=>d.Location.SourceSpan.Start<method.Span.End))return;
            Prefix=text[..method.Span.End];
            LocalStore.Write(file,Prefix);
        }
        public string Load(){
            if(!File.Exists(file))return "";
            var saved=JsonSerializer.Deserialize<string>(File.ReadAllText(file));
            if(saved is not {Length:>0 and <=120000})return "";
            Add(saved);return Prefix;
        }
        public void Reset(){source.Clear();Prefix="";if(File.Exists(file))File.Delete(file);}
    }
    sealed partial class WorkPlan{
        readonly Dictionary<string,string> feeds=new();
        public string[] FeedNames()=>feeds.Keys.ToArray();
        public string Feed(string key)=>feeds.GetValueOrDefault(key,"");
        public bool AutoMode=>ui.InAuto;
        public string ProgressFile=>StudioPath(ui.book?.Id??ui.ChatKey,request)+".source";
        public bool ResumePartial=>ui.resuming;
        TeamNode? auditor;
        public TeamNode? Auditor=>auditor;
        void ChooseAudit(TeamNode[] online,Milestone board){
            var authors=board.Files.Values.Select(p=>p.Author).ToHashSet();
            if(ui.InAuto){
                var candidates=ui.profiles.Where(p=>p.Fits(Job.Reviewer)).Select(p=>new TeamNode(api.BaseAddress!.AbsoluteUri,p.Id));
                online=online.Concat(candidates).DistinctBy(HostKey).ToArray();
            }
            auditor=Specialists(online,"Проверка").OrderBy(n=>authors.Contains(HostKey(n)))
                .ThenBy(n=>HostKey(n)==board.Files["Program"].Author).ThenBy(n=>n.Model!=Reviewer).First();
        }
    }
}
