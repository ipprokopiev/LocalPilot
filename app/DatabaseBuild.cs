using System.Text.RegularExpressions;
partial class Pilot {
    static bool UsesSqlite(string task)=>Regex.IsMatch(task,@"(?i)\bsqlite(?:3)?\b|Microsoft\.Data\.Sqlite|^/exe\s+/studio\s+/data\s");
    const string DatabaseHint=" Microsoft.Data.Sqlite is already provided. Use SqliteConnection, parameterized SQL, CREATE TABLE IF NOT EXISTS, a relative file path and dispose each connection. No JSON or other packages.";
    static readonly string[] DbAssemblies=["Microsoft.Data.Sqlite","SQLitePCLRaw.core","SQLitePCLRaw.batteries_v2","SQLitePCLRaw.provider.e_sqlite3"];
    static string DbProject(string project)=>project.Replace("</Project>",
        "<PropertyGroup><IncludeNativeLibrariesForSelfExtract>true</IncludeNativeLibrariesForSelfExtract></PropertyGroup><ItemGroup>"+
        string.Concat(DbAssemblies.Select(n=>$"<Reference Include=\"{n}\" HintPath=\".dbrefs/{n}.dll\" Private=\"true\"/>"))+
        "<Content Include=\".dbrefs/e_sqlite3.dll\" Link=\"e_sqlite3.dll\" CopyToOutputDirectory=\"PreserveNewest\"/></ItemGroup></Project>");
    static void CopyDatabaseRuntime(string dir){
        var target=Directory.CreateDirectory(Path.Combine(dir,".dbrefs")).FullName;
        foreach(var name in DbAssemblies.Append("e_sqlite3")){
            var path=Path.Combine(AppContext.BaseDirectory,name+".dll");
            if(name=="e_sqlite3"&&!File.Exists(path))path=Path.Combine(AppContext.BaseDirectory,"runtimes","win-x64","native","e_sqlite3.dll");
            File.Copy(path,Path.Combine(target,name+".dll"),true);
        }
        var license=Path.Combine(AppContext.BaseDirectory,"Document-Licenses.txt");
        if(File.Exists(license))File.Copy(license,Path.Combine(target,"Document-Licenses.txt"),true);
    }
}
