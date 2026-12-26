using System.Globalization;
using System.Text.RegularExpressions;

partial class Pilot {
    const string CorrectionPrefix="Речник · ";
    static readonly Regex TermPair=new(@"^([\p{L}][\p{L}\d-]{1,39})\s*=\s*([\p{L}][\p{L}\d-]{0,39})$");
    bool TeachTerm(string q){
        var m=Regex.Match(q,@"(?i)^/корекция(?:\s+(.*))?$");
        if(!m.Success)return false;
        var pair=TermPair.Match(m.Groups[1].Value);
        if(!pair.Success){Say("LocalPilot","Пример за запомняне на термин · /корекция филамнет = филамент");return true;}
        if(!contextOptions.Remember){Say("LocalPilot","Включи паметта от „Контекст“, за да запишеш корекция.");return true;}
        string scope=book?.Id??"",key=CorrectionPrefix+pair.Groups[1].Value+" = ";
        try{
            var rest=contextOptions.Facts.Where(f=>f.Project!=scope||!f.Text.StartsWith(key,StringComparison.OrdinalIgnoreCase));
            StoreOptions(contextOptions with{Facts=[..rest,new(Guid.NewGuid(),key+pair.Groups[2].Value,scope)]});
            input.Clear();Say("LocalPilot","Запомних "+pair.Value+(scope==""?" за всички чатове.":" за този проект.")+" Управление от „Контекст“.");
        }catch(Exception e){Inform(e.Message,true);}
        return true;
    }
    string NormalizeRequest(string q){
        if(q.Length>4000||q.IndexOfAny(['\n','|',(char)96,'"','„',':'])>=0)return q;
        if(!Regex.IsMatch(q,@"(?i)^(?:моля[ ,]+)?(?:напраив|направи|напарви|напрви|създаи|създай|саздай|сздай|изготви|подготви|искам|можеш ли да|генерирай|напиши)\b"))return q;
        if(Regex.IsMatch(q,@"(?i)\b(?:само в чата|пример за|как се|без да|не записвай|код|програма|скрипт|команда|приложение)\b"))return q;
        string s=Regex.Replace(q,@"(?i)^(?:моля[ ,]+)?(?:напраив|напарви|напрви|създаи|саздай|сздай|искам (?:да ми направиш|да направиш|една|един)|можеш ли да ми направиш)\b","направи");
        s=Regex.Replace(s,@"(?i)^искам (?=(?:оферта|таблица|презентация|документ)\b)","направи ");
        s=Regex.Replace(s,@"(?i)\b(уорд|ворд|wrod|екселска|exel|екзел|пдф|пауърпойнт|офрета|офета)\b",m=>m.Value.ToLowerInvariant() switch{
            "уорд" or "ворд" or "wrod"=>"Word","екселска" or "exel" or "екзел"=>"Excel","пдф"=>"PDF","пауърпойнт"=>"PowerPoint",_=>"оферта"});
        if(documents.Count==0&&Targets(s).Length==0&&!Regex.IsMatch(s,@"(?i)\b(?:csv|текстов|html|markdown|json|текст|шаблон за|снимка|изображение|презентация)\b")){
            if(Regex.IsMatch(s,@"(?i)^(?:направи|създай|изготви|подготви|генерирай) (?:ми )?(?:нова |ценова )?оферта\b"))s="/word "+s;
            else if(Regex.IsMatch(s,@"(?i)^(?:направи|създай|изготви|подготви) (?:ми )?(?:нова )?(?:електронна таблица|таблица с формули|финансов отчет)\b"))s="/excel "+s;
        }
        var start=Regex.Match(s,@"(?i)\bза\s+");
        if(contextOptions.Remember&&documents.Count==0&&start.Success&&Targets(s).Length==1){
            var terms=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
            foreach(var fact in contextOptions.Facts.Where(f=>f.Project==""||f.Project==book?.Id).OrderBy(f=>f.Project!="")){
                if(!fact.Text.StartsWith(CorrectionPrefix,StringComparison.Ordinal))continue;
                var m=TermPair.Match(fact.Text[CorrectionPrefix.Length..]);
                if(m.Success)terms[m.Groups[1].Value]=m.Groups[2].Value;
            }
            int pos=start.Index+start.Length;
            var revised=s[..pos]+Regex.Replace(s[pos..],@"[\p{L}\d-]+",m=>terms.GetValueOrDefault(m.Value,m.Value));
            if(Targets(revised).SequenceEqual(Targets(s))&&!IsWorkflow(revised))s=revised;
        }
        return s;
    }
    static string? LocalMath(string q){
        if(q.Length>250)return null;
        var bg=CultureInfo.GetCultureInfo("bg-BG");
        var pct=Regex.Match(q,@"(?i)^(?:(?:колко (?:е|са)|сметни|изчисли)\s+)?(\d{1,8}(?:[.,]\d{1,6})?)\s*%\s*от\s*(\d{1,12}(?:[.,]\d{1,6})?)\s*(€|евро|еур|лв\.?)?\??$");
        if(pct.Success){
            decimal Value(int i)=>decimal.Parse(pct.Groups[i].Value.Replace(',','.'),CultureInfo.InvariantCulture);
            return (Value(1)*Value(2)/100).ToString("0.################",bg)+(pct.Groups[3].Success?" "+pct.Groups[3].Value:"");
        }
        var m=Regex.Match(q,@"(?i)^(?:колко е|сметни|изчисли)\s+([0-9., +*/×÷()-]+)\??$");
        if(!m.Success||!Regex.IsMatch(m.Groups[1].Value,@"\d\s*[-+*/×÷]"))return null;
        try{
            var v=new NumericFormula(m.Groups[1].Value.Replace(',','.').Replace('×','*').Replace('÷','/'),"чат",_=>null).Parse();
            return double.IsFinite(v)?v.ToString("G15",bg):"Провери делението на нула или размера на числата.";
        }catch(InvalidDataException){return "Провери числата, знаците и скобите в израза.";}
    }
    static string RouteAction(string q){
        if(q.Length>400||q.Contains('\n')||q.StartsWith('/'))return q;
        var action=Regex.Replace(q,@"(?i)^(?:моля[ ,]+|можеш ли да (?:ми )?)","").Trim();
        if(NativeCommand("/pc "+action) is {Op:PcOp.Launch,Value.Length:>0} or {Op:PcOp.Windows})return "/pc "+action;
        var site=Regex.Match(action,@"(?i)^(?:влез в|иди на|зареди сайта)\s+((?:https?://)?[\w-]+(?:\.[\w-]+)+(?:/[^\s]*)?)$");
        if(site.Success)return "/web отвори "+site.Groups[1].Value;
        if(Regex.IsMatch(action,@"(?i)^(?:напраив|напарви|сздай|напрви)\s+(?:ми )?(?:калкулатор|програма|приложение)\b"))return Regex.Replace(action,@"^\S+","направи");
        return q;
    }
    bool PrepareAgentInput(){
        string q=input.Text.Trim();
        if(q==""||photo!=null||currentSkill.Value!=null)return false;
        if(documents.Count==0&&LocalMath(q) is {} result){
            input.Clear();Say("ТИ",q);Say("Калкулатор",result);
            history.Add(new("user",q));history.Add(new("assistant",result));Persist();return true;
        }
        var action=documents.Count==0&&!Observing?RouteAction(q):q;
        if(action!=q){
            Say("LocalPilot","Избрах · "+(action.StartsWith("/pc ")?"Windows":action.StartsWith("/web ")?"Браузър":"Програмиране"),step:true);
            input.Text=action;return false;
        }
        if(Observing)return false;
        string s=NormalizeRequest(q);
        if(q!=s&&!IsWorkflow(s)&&DocumentIntent(s)!=null){
            Say("LocalPilot","Разпознах · "+Clip(s,240),step:true);input.Text=s;
        }
        return false;
    }
}
