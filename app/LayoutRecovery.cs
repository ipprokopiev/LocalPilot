using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;
using System.Text.RegularExpressions;

partial class Pilot {
    sealed partial class WorkPlan {
        public void BackupNotice(string message)=>ui.Say("LocalPilot",message);
    }
    sealed partial class Diagnostics {
        internal static void Geometry(string id,Rectangle box,string other,Rectangle sibling){
            static string Rect(Rectangle r)=>$"{r.X},{r.Y},{r.Width},{r.Height}";
            Event($"layout.control {id} xywh={Rect(box)} {other} xywh={Rect(sibling)}");
        }
        internal static void LayoutStep(int count)=>Event($"layout.repeat count={count} strategy={(count==3?"reflow":"local")}");
        internal static void SavedCopy()=>Event("layout.backup saved=True");
    }
    sealed class LayoutWatch {
        string last="";
        int count;
        public bool Observe(string error){
            if(!error.StartsWith("Layout:")){count=0;last="";return false;}
            var ids=Regex.Matches(error,@"(?:Button|Edit|Label)#\d+").Select(x=>x.Value).Order();
            string key=(error.Contains("overlap")?"overlap":error.Contains("outside main")?"main":"parent")+string.Join(",",ids);
            if(last!=key){count=0;last=key;}
            Diagnostics.LayoutStep(++count);
            if(count<3)return false;
            count=0;return true;
        }
    }
    sealed class VisualBackup(string project){
        readonly string dir=Path.Combine(project,"LocalPilot-Recovery",Guid.NewGuid().ToString("N"));
        bool saved;
        public string? Save(string exe,string source,string issue){
            Directory.CreateDirectory(dir);
            var target=Path.Combine(dir,"MyApp.exe");
            string stage=Path.Combine(dir,Guid.NewGuid().ToString("N")+".tmp");
            File.Copy(exe,stage);
            File.WriteAllText(Path.Combine(dir,"Program.cs"),source);
            File.WriteAllText(Path.Combine(dir,"MyApp.csproj"),SingleProject);
            File.WriteAllText(Path.Combine(dir,"README.txt"),"Стартира, но не премина визуалния тест. Функциите не са потвърдени.\n"+issue);
            File.Move(stage,target,true);
            Diagnostics.SavedCopy();
            if(saved)return null;
            saved=true;return target;
        }
    }

    // Use actual scaled bounds once the form is shown. Leave layout engines and anchored controls alone.
    static Change? Reflow(string source){
        if(source.Contains("lpPlacedBounds"))return null;
        var root=CSharpSyntaxTree.ParseText(source).GetRoot();
        var runs=root.DescendantNodes().OfType<InvocationExpressionSyntax>()
            .Where(i=>i.Expression.ToString().EndsWith("Application.Run")&&i.ArgumentList.Arguments.Count==1
                &&i.Parent is ExpressionStatementSyntax&&i.Parent.Parent is BlockSyntax).ToArray();
        if(runs.Length!=1)return null;
        var run=runs[0];
        string form;
        int offset;
        if(run.ArgumentList.Arguments[0].Expression is IdentifierNameSyntax id&&source.Contains(id+".Controls.")){
            form=id.Identifier.Text;offset=run.SpanStart;
        }else{
            var constructors=root.DescendantNodes().OfType<ConstructorDeclarationSyntax>()
                .Where(c=>c.Body!=null&&c.Parent is ClassDeclarationSyntax cls&&cls.BaseList?.Types.Any(t=>t.Type.ToString().Split('.').Last()=="Form")==true).ToArray();
            if(constructors.Length!=1)return null;
            form="this";offset=constructors[0].Body!.CloseBraceToken.SpanStart;
        }
        string patch=$$"""
        {{form}}.Shown += (lpSender, lpArgs) =>
        {
            if (lpSender is not System.Windows.Forms.Form lpWindow || lpWindow.AutoSize) return;
            var lpPlacedBounds = new System.Collections.Generic.List<System.Drawing.Rectangle>();
            foreach (System.Windows.Forms.Control lpChild in lpWindow.Controls)
            {
                if (!lpChild.Visible) continue;
                if (lpChild.Dock != System.Windows.Forms.DockStyle.None ||
                    lpChild.Anchor != (System.Windows.Forms.AnchorStyles.Left | System.Windows.Forms.AnchorStyles.Top) ||
                    lpChild is not (System.Windows.Forms.Button or System.Windows.Forms.TextBoxBase or System.Windows.Forms.Label)) return;
                var lpBox = lpChild.Bounds;
                lpBox.X = System.Math.Max(0, lpBox.X);
                lpBox.Y = System.Math.Max(0, lpBox.Y);
                foreach (var lpPrior in System.Linq.Enumerable.OrderBy(lpPlacedBounds, lpR => lpR.Top))
                    if (lpBox.IntersectsWith(lpPrior)) lpBox.Y = lpPrior.Bottom + 8;
                lpPlacedBounds.Add(lpBox);
            }
            int lpIndex = 0;
            foreach (System.Windows.Forms.Control lpChild in lpWindow.Controls)
                if (lpChild.Visible) lpChild.Location = lpPlacedBounds[lpIndex++].Location;
            if (lpPlacedBounds.Exists(lpR => !lpWindow.ClientRectangle.Contains(lpR))) lpWindow.AutoScroll = true;
        };

        """;
        var fix=AssembleFix(root,[new TextChange(new TextSpan(offset,0),patch)],source);
        return fix==null?null:new(new SourceFile("Program.cs","Program.cs",source,System.Text.Encoding.UTF8,LinesOf(source)),fix);
    }
}
