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
            library.Members is not [ClassDeclarationSyntax type]||type.Identifier.ValueText!="AppLogic"||
            !type.Modifiers.Any(SyntaxKind.StaticKeyword)||type.DescendantNodes().OfType<MethodDeclarationSyntax>().Any(m=>m.Identifier.ValueText=="Main")||
            entry.DescendantNodes().OfType<ClassDeclarationSyntax>().Any(t=>t.Identifier.ValueText=="AppLogic")||
            entry.DescendantNodes().OfType<MethodDeclarationSyntax>().Count(m=>m.Identifier.ValueText=="Main")!=1)
            throw BadChange("Модулите не са отделени правилно.");
        foreach(string signature in methods){
            var method=(MethodDeclarationSyntax)SyntaxFactory.ParseMemberDeclaration("public static "+signature+" {}")!;
            if(!type.Members.OfType<MethodDeclarationSyntax>().Any(m=>m.Identifier.ValueText==method.Identifier.ValueText&&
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

    sealed partial class WorkPlan {
        public bool PairedCode{get;private set;}
        public async Task<string?> WritePair(string task,Action<string> tell,Action<string>? stream,CancellationToken ct){
            if(currentSkill.Value!=null||task.Length>10000||!ui.InAuto||ui.Observing)return null;
            var pool=ui.AutoPool();
            var main=pool.FirstOrDefault(n=>OllamaAddress(n.Address)==api.BaseAddress);
            var partner=pool.FirstOrDefault(n=>n!=main);
            if(main==null||partner==null)return null;
            string display=Terminal?"Конзола":"Интерфейс";
            if(!ui.AskUser(Notice.Access,"Да пишат ли двата модела?",display+" · "+main.Label()+"\nЛогика · "+partner.Label()+
                "\nИзпращам показаното задание и общите сигнатури. HTTP е некриптиран. При отказ продължава само основният модел.","Разпредели","Ново C# приложение",task))return null;
            const string spec="Return only complete C# .NET 10 source, no markdown. No namespaces, directives, external packages, top-level statements, tools, shell commands, placeholders or tests. Use ordinary usings first. ";
            try{
                Mark("pair","active","Проверявам моделите · "+main.Label()+" и "+partner.Label());
                await Task.WhenAll(ValidateWorker(main,ct),ValidateWorker(partner,ct));
                Mark("pair","active","Съгласувам методите на AppLogic");
                var schema=JsonNode.Parse("""{"type":"object","properties":{"methods":{"type":"array","minItems":1,"maxItems":12,"items":{"type":"string"}}},"required":["methods"]}""");
                var methods=InterfaceMethods(await TeamRequest(main,
                    "Design a minimal C# API separating domain logic from input and display. Return methods as plain signatures such as int Add(int a, int b). No modifiers, bodies, attributes, generics, comments or semicolons. Use built-in C# types only. Include only operations required by the task, no UI or entry point.",task,ct,schema));
                var apiText=string.Join("\n",methods.Select(m=>"public static "+m+";"));
                var data=task+"\n\nRequired AppLogic methods:\n"+apiText;
                Mark("pair","ok","Общи методи · "+methods.Length);
                var inputs=new[]{main,partner};
                var names=new[]{display,"Логика"};
                var writers=new[]{spec+(Terminal?"Write Program with static Main and console input/output. ":"Write Program with [STAThread] static Main, ApplicationConfiguration.Initialize(), Application.Run(new MainForm()) and MainForm : Form, wired events, Bulgarian UI and responsive WinForms layout. ")+
                    "Call every listed method as AppLogic.Method. Do not define AppLogic. Do not duplicate its logic.",
                    spec+"Write only one public static class AppLogic implementing every listed public static method with exact types and order. Handle invalid inputs. No Main, UI or console I/O."};
                int logicIndex=-1;
                void View(string label){
                    ui.versions.Add(new());
                    ui.attempts.Items.Add(label);
                    ui.attempts.SelectedIndex=ui.versions.Count-1;
                }
                if(ui.building&&!ui.IsDisposed&&ui.versions.Count>0){
                    logicIndex=ui.versions.Count-1;
                    ui.attempts.Items[logicIndex]="AppLogic.cs · "+partner.Model;
                    View("Program.cs · "+main.Model);
                }
                using var stop=CancellationTokenSource.CreateLinkedTokenSource(ct);
                async Task<string> Part(int i){
                    string label=names[i]+" · "+inputs[i].Label();
                    Mark("parallel"+i,"active",label);
                    int chars=0;long next=0;
                    try{
                        var src=await TeamRequest(inputs[i],writers[i],data,stop.Token,codeStream:s=>{
                            chars+=s.Length;
                            if(i==0)stream?.Invoke(s);
                            else if(logicIndex>=0&&!ui.IsDisposed&&s.Length>0){
                                ui.versions[logicIndex].Append(s);
                                ui.received+=s.Length;ui.lastChunk=ui.buildClock.Elapsed;
                                if(ui.monitorPane.Visible&&ui.attempts.SelectedIndex==logicIndex&&ui.followCode.Checked)ui.codeFrame.Start();
                            }
                            if(Environment.TickCount64>=next){
                                next=Environment.TickCount64+800;
                                Mark("parallel"+i,"active",label+" · "+chars+" знака");
                            }
                        });
                        Mark("parallel"+i,"ok",label+" · "+chars+" знака");
                        return src;
                    }catch{stop.Cancel();Mark("parallel"+i,"fail",label);throw;}
                }
                tell("Паралелно · Program.cs и AppLogic");
                if(ui.building)ui.receiving=true;
                var parts=await Task.WhenAll(Part(0),Part(1));
                ct.ThrowIfCancellationRequested();
                var source=PairCode(parts[0],parts[1],methods);
                if(logicIndex>=0&&!ui.IsDisposed)View("Обединен код");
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
