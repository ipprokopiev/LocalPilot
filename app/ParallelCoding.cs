using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using System.Text.Json.Nodes;

partial class Pilot {
    static string[] InterfaceMethods(string raw){
        var items=JsonNode.Parse(raw)?["methods"]?.AsArray();
        if(items==null||items.Count is <1 or >12)throw BadChange("Липсват сигнатури за разделяне на работата.");
        var methods=new List<string>();
        foreach(var item in items){
            string signature=item?.GetValue<string>().Trim().TrimEnd(';')??"";
            signature=System.Text.RegularExpressions.Regex.Replace(signature,@"^(?:public\s+|static\s+)+","").Trim();
            if(signature.Length is <4 or >300||signature.Contains('\n')||signature.Contains('/'))throw BadChange("Невалидна сигнатура.");
            var unit=SyntaxFactory.ParseCompilationUnit("interface I { "+signature+"; }");
            if(unit.ContainsDiagnostics||unit.ContainsDirectives||unit.Members is not [InterfaceDeclarationSyntax {Members:[MethodDeclarationSyntax m]}]||
                m.Body!=null||m.ExpressionBody!=null||m.AttributeLists.Count!=0||m.Modifiers.Any()||m.Identifier.ValueText=="Main"||
                m.ParameterList.Parameters.Any(p=>p.Default!=null||p.AttributeLists.Count!=0||p.Modifiers.Any())||
                m.TypeParameterList!=null||!methods.All(x=>x!=signature))
                throw BadChange("Невалиден договор между модулите.");
            methods.Add(signature);
        }
        return methods.ToArray();
    }
    static string PairCode(string front,string logic,string[] methods){
        var entry=SyntaxFactory.ParseCompilationUnit(front);
        var library=SyntaxFactory.ParseCompilationUnit(logic);
        if(new[]{entry,library}.Any(u=>u.ContainsDiagnostics||u.ContainsDirectives||u.Externs.Count!=0||
            u.AttributeLists.Count!=0||u.Members.Any(m=>m is not ClassDeclarationSyntax))||
            library.Members.Count==0||library.Members.OfType<ClassDeclarationSyntax>().Any(t=>t.Identifier.ValueText!="AppLogic"||
                !t.Modifiers.Any(SyntaxKind.StaticKeyword)||library.Members.Count>1&&!t.Modifiers.Any(SyntaxKind.PartialKeyword))||
            library.DescendantNodes().OfType<MethodDeclarationSyntax>().Any(m=>m.Identifier.ValueText=="Main")||
            entry.DescendantNodes().OfType<ClassDeclarationSyntax>().Any(t=>t.Identifier.ValueText=="AppLogic")||
            entry.DescendantNodes().OfType<MethodDeclarationSyntax>().Count(m=>m.Identifier.ValueText=="Main")!=1)
            throw BadChange("Модулите не са отделени правилно.");
        foreach(string signature in methods){
            var method=(MethodDeclarationSyntax)SyntaxFactory.ParseMemberDeclaration("public static "+signature+" {}")!;
            if(!library.Members.OfType<ClassDeclarationSyntax>().SelectMany(t=>t.Members).OfType<MethodDeclarationSyntax>().Any(m=>m.Identifier.ValueText==method.Identifier.ValueText&&
                m.Modifiers.Any(SyntaxKind.PublicKeyword)&&m.Modifiers.Any(SyntaxKind.StaticKeyword)&&
                m.ReturnType.IsEquivalentTo(method.ReturnType)&&m.ParameterList.Parameters.Select(p=>p.Type?.ToString())
                .SequenceEqual(method.ParameterList.Parameters.Select(p=>p.Type?.ToString())))||
               !entry.DescendantNodes().OfType<InvocationExpressionSyntax>().Any(i=>i.Expression is MemberAccessExpressionSyntax a&&
                a.Expression.ToString()=="AppLogic"&&a.Name.Identifier.ValueText==method.Identifier.ValueText))
                throw BadChange("Липсва реализация или извикване на "+method.Identifier.ValueText+".");
        }
        var joined=JoinModules([front,logic]);
        if(Modules(joined,true).Count<2)throw BadChange("Не успях да отделя файловете.");
        return joined;
    }

    static string ValidatePiece(string src,string[]? required,bool split){
        var unit=SyntaxFactory.ParseCompilationUnit(src);
        if(unit.ContainsDiagnostics||unit.ContainsDirectives||unit.Members.Count==0||unit.Members.Any(t=>t is not ClassDeclarationSyntax))
            throw BadChange("Невалиден C# модул.");
        if(required==null){
            if(!unit.DescendantNodes().OfType<MethodDeclarationSyntax>().Any(m=>m.Identifier.ValueText=="Main"))
                throw BadChange("Липсва Main.");
            return src;
        }
        if(unit.Members is not [ClassDeclarationSyntax logic]||logic.Identifier.ValueText!="AppLogic"||
            !logic.Modifiers.Any(SyntaxKind.StaticKeyword))throw BadChange("Липсва статичният клас AppLogic.");
        var actual=logic.Members.OfType<MethodDeclarationSyntax>().Where(m=>m.Modifiers.Any(SyntaxKind.PublicKeyword)).ToArray();
        if(actual.Length!=required.Length||required.Any(s=>{
            var signature=SyntaxFactory.ParseMemberDeclaration("public static "+s+" {}") as MethodDeclarationSyntax;
            return !actual.Any(m=>m.Identifier.ValueText==signature?.Identifier.ValueText&&m.Modifiers.Any(SyntaxKind.StaticKeyword)&&
                m.ReturnType.IsEquivalentTo(signature.ReturnType)&&m.ParameterList.Parameters.Select(p=>p.Type?.ToString())
                .SequenceEqual(signature.ParameterList.Parameters.Select(p=>p.Type?.ToString())));
        }))throw BadChange("Методите не съвпадат със заданието.");
        if(!split||logic.Modifiers.Any(SyntaxKind.PartialKeyword))return src;
        return unit.ReplaceNode(logic,logic.AddModifiers(SyntaxFactory.Token(SyntaxKind.PartialKeyword).WithTrailingTrivia(SyntaxFactory.Space))).ToFullString();
    }

    sealed partial class WorkPlan {
        public bool PairedCode{get;private set;}
        public async Task<string?> WritePair(string task,Action<string> tell,Action<string>? stream,CancellationToken ct){
            if(StudioGoal(task)&&!ui.Observing)return await Studio(task,tell,stream,ct);
            if(currentSkill.Value!=null||task.Length>10000||!ui.InAuto||ui.Observing)return null;
            var pool=ui.AutoPool();
            var main=pool.FirstOrDefault(n=>OllamaAddress(n.Address)==api.BaseAddress);
            var partner=pool.FirstOrDefault(n=>n!=main);
            if(main==null||partner==null)return null;
            string display=Terminal?"Конзола":"Интерфейс";
            if(!ui.AskUser(Notice.Access,pool.Length==2?"Да пишат ли двата модела?":"Да разпределя ли програмирането?",display+" · "+main.Label()+"\nМодули и резервни модели · "+string.Join(", ",pool.Where(n=>n!=main).Select(n=>n.Label()))+
                "\nИзпращам показаното задание и общите сигнатури. HTTP е некриптиран. При отказ продължава само основният модел.","Разпредели","Ново C# приложение",task))return null;
            const string spec="Return only complete C# .NET 10 source, no markdown. No namespaces, directives, external packages, top-level statements, tools, shell commands, placeholders or tests. Use ordinary usings first. ";
            try{
                Mark("pair","active","Проверявам моделите · "+main.Label()+" и "+partner.Label());
                var online=await ui.ReadyPool(pool,ct);
                if(online.Length<2)throw BadChange("Недостатъчно налични модели.");
                if(!online.Contains(main))main=online[0];
                Mark("pair","active","Съгласувам методите на AppLogic");
                var schema=JsonNode.Parse("""{"type":"object","properties":{"methods":{"type":"array","minItems":1,"maxItems":12,"items":{"type":"string"}}},"required":["methods"]}""");
                Task<string> Design(TeamNode planner)=>TeamRequest(planner,
                    "Design a minimal C# API separating domain logic from input and display. Return methods as plain signatures such as int Add(int a, int b). No modifiers, bodies, attributes, generics, comments or semicolons. Use built-in C# types only. Include only operations required by the task, no UI or entry point.",WriterInput(task),ct,schema);
                var design=Design(main);
                string[] methods;
                try{
                    await Task.WhenAll(design,ui.WarmOthers(online,main,ct));
                    methods=InterfaceMethods(await design);
                }catch(Exception e)when(!ct.IsCancellationRequested&&online.Length>2){
                    Diagnostics.Error("team.design",e);
                    online=online.Where(n=>n!=main).ToArray();
                    main=online[0];
                    Mark("pair","active","Прехвърлям планирането · "+main.Label());
                    methods=InterfaceMethods(await Design(main));
                }
                var apiText=string.Join("\n",methods.Select(m=>"public static "+m+";"));
                var data=WriterInput(task)+"\n\nRequired AppLogic methods:\n"+apiText;
                Mark("pair","ok","Общи методи · "+methods.Length);
                int groups=Math.Min(methods.Length,online.Length-1);
                var slices=Enumerable.Range(0,groups).Select(i=>methods.Where((_,j)=>j%groups==i).ToArray()).ToArray();
                var names=new[]{display}.Concat(slices.Select((_,i)=>"Логика "+(i+1))).ToArray();
                int start=-1;
                void View(string label){
                    ui.versions.Add(new());
                    ui.attempts.Items.Add(label);
                    ui.attempts.SelectedIndex=ui.versions.Count-1;
                }
                if(ui.building&&!ui.IsDisposed&&ui.versions.Count>0){
                    start=ui.versions.Count-1;
                    ui.attempts.Items[start]=names[1];
                    for(int i=2;i<=groups;i++)View(names[i]);
                    View("Program.cs");
                }
                async Task<string> Part(int i,TeamNode worker,bool retry){
                    string label=names[i]+" · "+worker.Label();
                    int slot=start+(i==0?groups:i-1);
                    if(start>=0&&!ui.IsDisposed){
                        ui.attempts.Items[slot]=label;
                        if(retry){ui.versions[slot].Clear();if(ui.attempts.SelectedIndex==slot)ui.ShowAttempt();}
                    }
                    Mark("parallel"+i,"active",(retry?"Прехвърлям · ":"")+label);
                    string job=i==0?(Terminal?"Write Program with static Main and console input/output. ":"Write Program with [STAThread] static Main, ApplicationConfiguration.Initialize(), Application.Run(new MainForm()) and MainForm : Form, wired events, Bulgarian UI and responsive WinForms layout. "+(DefaultAppearance(task)?DesignBrief:""))+
                        "Call every listed method as AppLogic.Method. Do not define AppLogic. Do not duplicate its logic.":
                        "Write only one public static class AppLogic. No Main, UI or console I/O. Other methods are provided separately. Implement ONLY these signatures with exact types and order: "+string.Join("; ",slices[i-1]);
                    int chars=0;long next=0;
                    try{
                        var src=await TeamRequest(worker,spec+job,data,ct,codeStream:s=>{
                            chars+=s.Length;
                            if(i==0)stream?.Invoke(s);
                            else if(start>=0&&!ui.IsDisposed&&s.Length>0){
                                ui.versions[slot].Append(s);
                                ui.received+=s.Length;ui.lastChunk=ui.buildClock.Elapsed;
                                if(ui.monitorPane.Visible&&ui.attempts.SelectedIndex==slot&&ui.followCode.Checked)ui.codeFrame.Start();
                            }
                            if(Environment.TickCount64>=next){
                                next=Environment.TickCount64+800;
                                Mark("parallel"+i,"active",label+" · "+chars+" знака");
                            }
                        });
                        src=ValidatePiece(src,i==0?null:slices[i-1],groups>1);
                        Mark("parallel"+i,"ok",label+" · "+chars+" знака");
                        return src;
                    }catch{Mark("parallel"+i,"fail",label);throw;}
                }
                tell("Програмиране · "+names.Length+" части");
                if(ui.building)ui.receiving=true;
                var writers=online.OrderByDescending(n=>n==main).ToArray();
                var parts=await ui.PoolJobs(writers,new[]{100}.Concat(slices.Select(x=>x.Length)).ToArray(),Part,ct,false);
                var source=PairCode(parts[0],JoinModules(parts.Skip(1)),methods);
                if(start>=0&&!ui.IsDisposed)View("Обединен код");
                PairedCode=true;
                Mark("pair","ok","Roslyn · свързах модулите");
                return source;
            }catch(Exception e)when(!ct.IsCancellationRequested){
                Diagnostics.Error("team.code",e);
                Mark("pair","fail","Неуспешно разделяне · продължавам с основния модел");
                tell("Пиша с един модел · "+TeamFailure(e));
                return null;
            }
        }
    }
}
