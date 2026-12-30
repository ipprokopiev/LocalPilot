using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

partial class Pilot {
    string? recentApp;
    string originalGoal="";
    string ProjectPath=>recentApp??dir;
    static bool PilotProject(string path){
        try{
            if(!Path.IsPathFullyQualified(path)||path.StartsWith(@"\\")||!Directory.Exists(path)||Linked(path))return false;
            var src=Path.Combine(path,"Program.cs");var project=Path.Combine(path,"MyApp.csproj");
            if(!File.Exists(src)||!File.Exists(project)||Linked(src)||Linked(project)||new FileInfo(project).Length>4096)return false;
            if(Directory.GetFiles(path,"*.cs").Any(f=>!AppFile(Path.GetFileName(f))||Linked(f)||new FileInfo(f).Length>1000000)||Directory.GetFiles(path,"*.csproj").Length!=1)return false;
            var definition=File.ReadAllText(project).ReplaceLineEndings().Trim();
            return new[]{SingleProject,ConsoleProject,DbProject(SingleProject),DbProject(ConsoleProject)}.Any(x=>definition==x.ReplaceLineEndings().Trim())&&
                Directory.GetDirectories(path).All(d=>IgnoreFolders.Contains(Path.GetFileName(d))||Path.GetFileName(d).StartsWith('.'));
        }catch(Exception e)when(e is IOException or UnauthorizedAccessException or ArgumentException){return false;}
    }
    void BindApp(string path,string goal){
        recentApp=Path.GetFullPath(path);originalGoal=goal;
        folder.Text="Проект · MyApp";tips.SetToolTip(folder,recentApp+"\nИзбери друг проект");
        input.PlaceholderText="Опиши промяна в MyApp или задай въпрос…";
    }
    void ForgetBuild(){
        recentApp=null;originalGoal="";
        input.PlaceholderText="Попитай LocalPilot…";
        folder.Text=projectChosen?"Избран проект":"Избери проект";
        tips.SetToolTip(folder,projectChosen?dir:"Избери папка");
    }
    void RestoreBuild(){
        for(int i=history.Count-1;i>0;i--){
            var t=history[i];
            if(t.role!="assistant"||!t.content.StartsWith("**Компилирах MyApp.exe**\n",StringComparison.Ordinal))continue;
            var exe=t.content.Split('\n')[1].Trim();
            if(exe.EndsWith(@"\MyApp.exe",StringComparison.OrdinalIgnoreCase)&&Path.GetDirectoryName(exe) is string path&&PilotProject(path)){
                var goal=history.Take(i).LastOrDefault(x=>x.role=="user"&&WantsExe(x.content))?.content??history[i-1].content;
                BindApp(path,goal);
            }
            break;
        }
    }
    static bool FollowUp(string task){
        var s=task.Trim();
        if(s.Length==0||s.StartsWith('/')||IsWebRequest(s)||CartRequest(s))return false;
        bool M(string pattern)=>Regex.IsMatch(s,pattern,RegexOptions.IgnoreCase);
        if(M(@"^(защо|как(?:во|ва|ви)?|къде|обясни|дали|кажи|покажи|не променяй|не редактирай|why|how)\b|\b(само код|само обясни|без промени|нов[ао]? (?:програм|приложен|проект)|друг[ао] (?:програм|приложен))"))return false;
        if(WantsExe(s)&&!M(@"\b(програмата|приложението|същия|същото|отново|наново|в него|в нея|този|направи го|направи я|промени го|промени я)\b"))return false;
        return M(@"^(?:(?:можеш ли да|моля|искам да|искам|нека|сега|и|а|може ли да|я|го|ми)[,\s]+)*(?:поправи|оправи|добави|премахни|махни|промени|преработи|смени|сложи|направи|премести|увеличи|намали|подобри|редактирай|прекомпилирай|компилирай|върни|разшири|да има|да бъде|да може|fix|add|change|remove|rebuild|update)\w*\b")||
            M(@"\b(програмата|приложението|бутон|бутони|бутоните|бутонът|бутона|полето|прозорецът|прозореца|екрана|калкулаторът|броячът|интерфейса|кода|текста)\b.*\b(няма|не |липсва|забива|греш|се затваря|трябва|да (?:е|има|бъде|може)|е скрит)")||
            M(@"^(?:пак |все още )?(?:липсват?|няма|не виждам|не се вижда)\s+.*(?:бутон|поле|текст|дисплей|меню|прозор|резултат|нищо|икон)")||
            M(@"^(?:пак |все още )?(?:не работи|не тръгва|не се отваря|не стартира|забива|дава грешка|гърми|крашва)\b");
    }
    // A provable default-position collision: both controls are direct children
    // of the same form, with no layout, docking or explicit placement.
    static Change? SeparateControls(SourceFile f,string request,bool measured=false){
        if(!measured&&(!Regex.IsMatch(request,@"(?i)(няма|липсва|не виждам|не се вижда|скрит|закрива).*бутон|бутон\w*.*(липсва|не се вижда|скрит|закрит)")||
            Regex.IsMatch(request,@"(?i)добави|нов бутон|освен|също| и |,|;")))return null;
        var tree=CSharpSyntaxTree.ParseText(f.Text);var syntax=tree.GetRoot();
        var adds=syntax.DescendantNodes().OfType<InvocationExpressionSyntax>()
            .Where(i=>i.Expression.ToString() is "this.Controls.Add" or "Controls.Add"&&i.ArgumentList.Arguments.Count==1).ToArray();
        if(adds.Length!=2||adds[0].Parent?.Parent!=adds[1].Parent?.Parent)return null;
        var ids=adds.Select(x=>x.ArgumentList.Arguments[0].Expression as IdentifierNameSyntax).ToArray();
        if(ids.Any(x=>x==null))return null;
        var names=ids.Select(x=>x!.Identifier.Text).ToArray();
        var assignments=syntax.DescendantNodes().OfType<AssignmentExpressionSyntax>().ToArray();
        string? Find(string type)=>names.FirstOrDefault(n=>assignments.Any(a=>a.Left.ToString()==n&&a.Right is ObjectCreationExpressionSyntax o&&o.Type.ToString()==type&&o.Initializer==null));
        if(!names.Any(n=>assignments.Any(a=>a.Left.ToString()==n&&a.Right is ObjectCreationExpressionSyntax o&&o.Type.ToString()=="TextBox")))return null;
        var b=Find("Button");var t=Find("TextBox");
        if(b==null||t==null||b==t||Regex.IsMatch(f.Text,@"\.(Location|Left|Top|Bounds|Dock|SetBounds|Parent|Anchor|BringToFront)\b"))return null;
        int n=adds[0].GetLocation().GetLineSpan().StartLinePosition.Line+1;
        string line=f.Lines[n-1],indent=line[..(line.Length-line.TrimStart().Length)];
        if(!line.TrimStart().StartsWith(adds[0].Expression.ToString()))return null;
        var inserted=new List<string>{
            $"{t}.Left = 16; {t}.Top = 16;",
            $"{b}.Left = {t}.Left; {b}.Top = {t}.Bottom + 12;",
            $"{b}.Width = {t}.Width;",
            $"this.ClientSize = new System.Drawing.Size({t}.Right + 16, {b}.Bottom + 16);"};
        var binding=assignments.FirstOrDefault(a=>a.Left.ToString()==t+".Text"&&Regex.IsMatch(a.Right.ToString(),@"^\w+\.ToString\(\)$"));
        if(binding!=null&&syntax.DescendantNodes().OfType<FieldDeclarationSyntax>().Any(d=>d.Declaration.Type.ToString()=="int"&&d.Declaration.Variables.Any(v=>v.Identifier.Text==binding.Right.ToString().Split('.')[0])))
            inserted.Add($"{t}.Text = {binding.Right};");
        var replacement=string.Join("\n",inserted.Select(s=>indent+s))+"\n"+line;
        var fix=new PatchPlan(f.Text,f.Relative,[n]).Apply(System.Text.Json.JsonSerializer.Serialize(new PatchReply([new Edit(n,line,replacement)])));
        return new(f,fix);
    }
    async Task<string> Revision(SourceFile src,string code,string goal,string modelName,CancellationToken ct,bool runTests){
        CheckSource(src,src.Bytes(src.Text));
        string parent=Directory.GetParent(Path.GetDirectoryName(src.PathName)!)!.FullName;
        active?.CancelAfter(Timeout.InfiniteTimeSpan);
        var exe=await BuildProgram(goal,modelName,parent,ct,
            msg=>SetStage(msg,false),StreamPart,errors=>{if(!IsDisposed)Journal(errors);},DisplayPatch,
            _=>runTests,VisualSession(live?.Reviewer??modelName),code,live,ChooseRepair);
        live?.Finish("Готово");
        if(IsDisposed)return "";
        var next=Path.GetDirectoryName(exe)!;
        BindApp(next,originalGoal==""?goal:originalGoal);
        EndMonitor("Готово • нова версия");ToggleView(false);
        var report=Path.Combine(next,"tests.txt");
        return "**Компилирах MyApp.exe**\n"+exe+"\n\nПредишната версия е запазена.\n"+
            (File.Exists(report)?File.ReadLines(report).Last(l=>l.Contains("успешни проверки")||l.StartsWith("Без функционална проверка"))+"\nОтчет • "+report:"Без стартиране на програмата.")+VisualReport(exe)+AuditSummary(exe)+
            "\nМожеш да опишеш следващата промяна тук.";
    }
}
