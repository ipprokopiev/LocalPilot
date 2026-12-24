using System.Text.RegularExpressions;
using System.Windows.Automation;

partial class Pilot {
    static bool ValidTestFile(string name)=>Regex.IsMatch(name,@"(?i)^[\p{L}\d_-]{1,60}\.(txt|json)\z")&&
        !Regex.IsMatch(name,@"(?i)^(con|prn|nul|aux|com\d|lpt\d)\.");
    static partial class WindowTests {
        static async Task<TestResult> FreshCase(string exe,string goal,CancellationToken cancel,TestSession session,string key,int index){
            if(!session.Generated)return await RunCase(exe,goal,cancel,session,key,index);
            var folder=Directory.CreateTempSubdirectory("LocalPilot-case-");
            try{
                var copy=Path.Combine(folder.FullName,Path.GetFileName(exe));
                File.Copy(exe,copy);
                return await RunCase(copy,goal,cancel,session,key,index);
            }finally{
                try{folder.Delete(true);}catch(Exception e)when(e is IOException or UnauthorizedAccessException){Diagnostics.Error("test.cleanup",e);}
            }
        }
        static async Task<string> SavedText(string exe,string name,CancellationToken ct){
            if(!ValidTestFile(name))throw new NoCoverage("Недопустим тестов файл.");
            var folder=Path.GetDirectoryName(exe)!;
            var path=Path.Combine(folder,name);
            for(int i=0;i<12&&!File.Exists(path);i++)await Task.Delay(100,ct);
            if(!File.Exists(path))throw new IOException("Файлът не беше записан.");
            if(Linked(folder)||Linked(path)||new FileInfo(path).Length>65536)throw new NoCoverage("Неподходящ тестов файл.");
            using var reader=new StreamReader(path);
            var buffer=new char[65537];
            int count=await reader.ReadBlockAsync(buffer.AsMemory(),ct);
            return new string(buffer,0,count);
        }

        static async Task<string[]> MenuItems(nint window,int pid,string? expand,CancellationToken ct){
            try{
                return await Task.Run(()=>{
                    var root=AutomationElement.FromHandle(window);
                    if(root.Current.ProcessId!=pid)return Array.Empty<string>();
                    var condition=new AndCondition(new PropertyCondition(AutomationElement.ProcessIdProperty,pid),
                        new PropertyCondition(AutomationElement.ControlTypeProperty,ControlType.MenuItem));
                    var entries=root.FindAll(TreeScope.Descendants,condition).Cast<AutomationElement>().Take(40)
                        .Where(e=>!e.Current.IsOffscreen&&e.Current.IsEnabled&&e.TryGetCurrentPattern(ExpandCollapsePattern.Pattern,out _)).ToArray();
                    if(expand==null)return entries.Select(e=>e.Current.Name).Where(s=>s.Length is >0 and <100)
                        .GroupBy(s=>s).Where(g=>g.Count()==1).Select(g=>g.Key).ToArray();
                    var match=entries.Where(e=>e.Current.Name==expand).ToArray();
                    if(match.Length!=1)throw new NoCoverage("Менюто е променено.");
                    var item=match[0];
                    var pattern=(ExpandCollapsePattern)item.GetCurrentPattern(ExpandCollapsePattern.Pattern);
                    if(pattern.Current.ExpandCollapseState==ExpandCollapseState.LeafNode)throw new NoCoverage("Няма подменю.");
                    ct.ThrowIfCancellationRequested();
                    pattern.Expand();
                    for(int i=0;i<8;i++){
                        ct.ThrowIfCancellationRequested();
                        var children=item.FindAll(TreeScope.Descendants,condition).Cast<AutomationElement>()
                            .Where(e=>!e.Current.IsOffscreen).Select(e=>e.Current.Name).Take(40).ToArray();
                        if(children.Length>0)return children;
                        Thread.Sleep(55);
                    }
                    return Array.Empty<string>();
                },ct).WaitAsync(TimeSpan.FromSeconds(3),ct);
            }catch(Exception e)when(e is ElementNotAvailableException or InvalidOperationException or System.Runtime.InteropServices.COMException or TimeoutException){
                if(expand==null)return [];
                throw new IOException("Менюто не отговори.",e);
            }
        }
    }
}
