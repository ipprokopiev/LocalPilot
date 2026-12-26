using System.Text.RegularExpressions;

partial class Pilot {
    static DocPlan? ExcelDirect(string task){
        var chart=Regex.Match(task,@"(?i)^(?:добави |направи |създай )?(?:(линейна|колонна|стълбовидна|кръгова) )?(?:графика|диаграма|chart)\s*(?:на |за |от |: *)?((?:[^!\n]+!)?[a-z]{1,3}\d+:[a-z]{1,3}\d+)(?:\s+(.+))?$");
        if(chart.Success){
            string kind=chart.Groups[1].Value.ToLowerInvariant() switch{"линейна"=>"line","кръгова"=>"pie",_=>"column"};
            return new("Графика",[new("chart",chart.Groups[2].Value,kind+"|"+chart.Groups[3].Value)]);
        }
        var report=Regex.Match(task,@"(?is)^(?:(?:създай|направи|изготви) (?:нов )?)?(?:финансов отчет|отчет за приходи и разходи|отчет)\s*:\s*(.+)$");
        if(report.Success&&report.Groups[1].Value.Contains('|'))return new("Финансов отчет",[new("report","",report.Groups[1].Value)]);
        return null;
    }
    static DocPlan IncomeReport(string text){
        var lines=text.ReplaceLineEndings("\n").Split('\n',StringSplitOptions.RemoveEmptyEntries|StringSplitOptions.TrimEntries);
        if(lines.Length>1001)throw BadChange("Ограничение от 1000 периода.");
        var changes=new List<DocChange>{new("row","","Период|Приходи|Разходи|Печалба|Марж")};
        int r=1;
        foreach(var line in lines){
            var v=line.Split('|',StringSplitOptions.TrimEntries);
            if(r==1&&v.Length==3&&Regex.IsMatch(line,@"(?i)^(период|месец|година)\s*\|\s*приходи\s*\|\s*разходи$"))continue;
            if(v.Length!=3||v[0]==""||v.Skip(1).Any(s=>!Regex.IsMatch(s,@"^-?(0|[1-9][0-9]{0,11})([.,][0-9]{1,2})?$")||s.Length>15))
                throw BadChange("За всеки период посочи период|приходи|разходи с числови суми, например Януари|1250,50|800.");
            r++;
            changes.Add(new("row","",string.Join('|',v)));
            changes.Add(new("formula","D"+r,$"ROUND(B{r}-C{r},2)"));
            changes.Add(new("formula","E"+r,$"IF(B{r}=0,\"\",D{r}/B{r})"));
        }
        if(r==1)throw BadChange("Не са подадени суми за отчета.");
        int total=r+1;
        changes.Add(new("cell","A"+total,"Общо"));
        foreach(var col in "BCD")changes.Add(new("formula",col+total.ToString(),$"SUM({col}2:{col}{r})"));
        changes.Add(new("formula","E"+total,$"IF(B{total}=0,\"\",D{total}/B{total})"));
        changes.Add(new("chart","A1:D"+r,"column|Приходи, разходи и печалба"));
        return new("Финансов отчет",changes);
    }
}
