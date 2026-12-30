using Microsoft.CodeAnalysis.CSharp.Syntax;
using System.Text.RegularExpressions;

partial class Pilot {
    const string DesignBrief=" Design a polished desktop UI: use a consistent 8px spacing scale, clear headings, accessible labels, 40px action targets and one obvious primary action. Prefer TableLayoutPanel with padding, Dock and AutoSize over hard-coded coordinates. Resize cleanly and set MinimumSize. Provide helpful empty states, inline validation and keyboard navigation. Respect explicit design requests.";
    static bool DefaultAppearance(string goal)=>!Regex.IsMatch(goal,@"(?i)без стил|класическ|ретро|\bclassic\b|unstyled|native style|без оформлен|стандартен вид");
    // Only decorate a known Form. Avoid changing arbitrary ApplicationContext calls.
    static string DressWindow(string code,string goal){
        if(!DefaultAppearance(goal)||code.Contains("ApplyDesktopStyle")||
           code.Contains("SystemInformation.HighContrast")||Regex.IsMatch(goal,@"(?i)dark mode|тъм(?:ен|на|но)|черен фон"))return code;
        var unit=ParseProgram(code);
        if(unit.ContainsDiagnostics)return code;
        var types=unit.DescendantNodes().OfType<ClassDeclarationSyntax>().Where(x=>x.BaseList?.Types.Any(b=>b.Type.ToString().Split('.').Last()=="Form")==true)
            .Select(t=>t.Identifier.ValueText).Append("Form").ToHashSet();
        foreach(var run in unit.DescendantNodes().OfType<InvocationExpressionSyntax>()){
            if(run.Expression.ToString() is not ("Application.Run" or "System.Windows.Forms.Application.Run")||
               run.ArgumentList.Arguments.Count!=1||run.Ancestors().OfType<MethodDeclarationSyntax>().FirstOrDefault() is not {Identifier.ValueText:"Main",Parent:ClassDeclarationSyntax owner})continue;
            var arg=run.ArgumentList.Arguments[0].Expression;
            var value=arg is IdentifierNameSyntax id?run.Ancestors().OfType<MethodDeclarationSyntax>().First().DescendantNodes()
                .OfType<VariableDeclaratorSyntax>().FirstOrDefault(d=>d.Identifier.ValueText==id.Identifier.ValueText)?.Initializer?.Value:arg;
            if(value is not ObjectCreationExpressionSyntax ctor||!types.Contains(ctor.Type.ToString().Split('.').Last()))continue;
            string changed=code.Insert(owner.CloseBraceToken.SpanStart,"\n"+StyleMethod+"\n")
                .Insert(arg.Span.End,")").Insert(arg.SpanStart,"ApplyDesktopStyle(");
            return SyntaxErrors(changed)==0?changed:code;
        }
        return code;
    }
    const string StyleMethod="""
    static System.Windows.Forms.Form ApplyDesktopStyle(System.Windows.Forms.Form window){
        if(System.Windows.Forms.SystemInformation.HighContrast || window.BackColor!=System.Drawing.SystemColors.Control)return window;
        var ink=System.Drawing.Color.FromArgb(25,41,60);
        var accent=System.Drawing.Color.FromArgb(0,112,101);
        var canvas=System.Drawing.Color.FromArgb(244,247,250);
        window.BackColor=canvas;
        if(window.ForeColor==System.Drawing.SystemColors.ControlText)window.ForeColor=ink;
        if(window.StartPosition==System.Windows.Forms.FormStartPosition.WindowsDefaultLocation)
            window.StartPosition=System.Windows.Forms.FormStartPosition.CenterScreen;
        bool primary=false;
        void Apply(System.Windows.Forms.Control host){
            foreach(System.Windows.Forms.Control item in host.Controls){
                if(item is System.Windows.Forms.Button b && b.FlatStyle==System.Windows.Forms.FlatStyle.Standard &&
                   (b.BackColor==canvas||b.BackColor==System.Drawing.SystemColors.Control) && b.Image==null && b.ForeColor==ink){
                    bool strong=window.AcceptButton==b || window.AcceptButton==null&&!primary&&b.DialogResult!=System.Windows.Forms.DialogResult.Cancel;
                    primary|=strong;
                    b.FlatStyle=System.Windows.Forms.FlatStyle.Flat;
                    b.FlatAppearance.BorderSize=strong?0:1;
                    b.FlatAppearance.BorderColor=System.Drawing.Color.FromArgb(206,219,229);
                    b.BackColor=strong?accent:System.Drawing.Color.White;
                    b.ForeColor=strong?System.Drawing.Color.White:ink;
                    b.FlatAppearance.MouseOverBackColor=strong?System.Drawing.Color.FromArgb(0,92,83):System.Drawing.Color.FromArgb(227,245,242);
                    b.Cursor=System.Windows.Forms.Cursors.Hand;
                }else if(item is System.Windows.Forms.DataGridView grid&&!grid.VirtualMode&&grid.BackgroundColor==System.Drawing.SystemColors.AppWorkspace){
                    grid.BackgroundColor=System.Drawing.Color.White;
                    grid.BorderStyle=System.Windows.Forms.BorderStyle.None;
                    grid.GridColor=System.Drawing.Color.FromArgb(221,230,238);
                    grid.EnableHeadersVisualStyles=false;
                    grid.ColumnHeadersDefaultCellStyle.BackColor=canvas;
                    grid.ColumnHeadersDefaultCellStyle.ForeColor=ink;
                    grid.DefaultCellStyle.SelectionBackColor=accent;
                    grid.DefaultCellStyle.SelectionForeColor=System.Drawing.Color.White;
                }
                if(item is System.Windows.Forms.Panel or System.Windows.Forms.GroupBox or System.Windows.Forms.TabControl)Apply(item);
            }
        }
        Apply(window);
        return window;
    }
    """;
}
