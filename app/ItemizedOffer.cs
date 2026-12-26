using System.Globalization;
using System.Text.RegularExpressions;

partial class Pilot {
    // Only use local arithmetic when the entire item list can be accounted for.
    static DocPlan? ItemizedWordOffer(string task){
        if(task.Length>12000)return null;
        task=task.TrimEnd().TrimEnd('\\').TrimEnd();
        var days=Regex.Match(task,@"(?i)[ ,;]+(?:и\s+)?валидност(?: на офертата)?\s*(?:от\s+)?([1-9]\d{0,3})\s*(?:дни|дена|ден)\.?$");
        if(days.Success)task=task[..days.Index];
        var tax=Regex.Match(task,@"(?i)[ ,;]+(?:и\s+)?(?:начисли|добави|сметни|изчисли)(?: общо с)?\s+(?:ддс\s*(?:от\s*)?\d{1,3}(?:[.,]\d{1,2})?\s*%|\d{1,3}(?:[.,]\d{1,2})?\s*%\s*ддс)\.?$");
        var rate=tax.Success?VatRate(tax.Value):null;
        if(tax.Success&&rate.HasValue)task=task[..tax.Index];
        if(DocumentLanguage(task)!="bg"||
            !Regex.IsMatch(task,@"(?i)\bоферт(?:а|ата)\b")||
            Regex.IsMatch(task,@"(?i)без таблица|отстъпк|доставк|аванс|гаранц|надценк|\bс(?:ъс)?\s+ддс|валидност|получател|добави|включи|подпис|%"))return null;
        const string quantity=@"(?<![\d.,\-])(?<qty>[1-9]\d{0,7})\s*(?:броя|брой|бр)\b\.?\s+";
        var starts=Regex.Matches(task,quantity,RegexOptions.IgnoreCase);
        if(starts.Count is <1 or >498)return null;
        string intro=task[..starts[0].Index].Trim().TrimEnd(':',',','-');
        var issuer=Regex.Match(intro,@"(?i)\bот\s+(.+?)\s+за\s*$");
        if(!Regex.IsMatch(intro,@"(?i)\bза\s*$")||intro.Contains('|'))return null;
        string source=issuer.Groups[1].Value.Trim();
        if(source.Length>120||Regex.IsMatch(intro,@"(?i)\b(?:до|към|за клиент|на името|със|адрес|формат на|език)\b"))return null;
        bool net=Regex.IsMatch(task,@"(?i)\bбез\s+ддс\b");
        if(rate!=null&&!net)return null;
        var entries=new List<(string Description,int Quantity,decimal Unit)>();
        string? currency=null;
        foreach(Match start in starts){
            int next=entries.Count+1;
            string part=task[(start.Index+start.Length)..(next<starts.Count?starts[next].Index:task.Length)];
            var match=Regex.Match(part,@"(?i)^(?<name>[^|\r\n]{1,140}?)\s+(?:по|на цена(?: от)?|с единична цена)\s+(?<unit>\d{1,9}(?:[.,]\d{1,2})?)\s*(?<cur>евро|ерво|еур|eur|€|лв\.?|bgn|usd|\$)(?:\s+(?:за|на)\s+брой)?(?:\s+без\s+ддс)?[\s,;.+]*(?:и\s+)?$");
            if(!match.Success||next==starts.Count&&Regex.IsMatch(part,@"(?i)\bи\s*$"))return null;
            var denomination=match.Groups["cur"].Value.ToLowerInvariant() switch{
                "евро" or "ерво" or "еур" or "eur" or "€"=>"€","лв" or "лв." or "bgn"=>"лв.",_=>"USD"};
            if(currency!=null&&currency!=denomination)return null;
            currency=denomination;
            string label=match.Groups["name"].Value.Trim();
            if(label.Length==0||Regex.IsMatch(label,@"(?i)\b(?:по\s+\d|броя|евро|ддс)\b"))return null;
            // Only correct a doubled initial when another item establishes the material.
            if(Regex.IsMatch(task,@"(?i)\b(?:пла|pla)\b"))
                label=Regex.Replace(label,@"(?i)\bппла\b","PLA");
            label=Regex.Replace(label,@"(?i)\b(?:пла|pla|petg|abs|tpu)\b",m=>m.Value.ToUpperInvariant()=="ПЛА"?"PLA":m.Value.ToUpperInvariant());
            label=char.ToUpperInvariant(label[0])+label[1..];
            entries.Add((label,int.Parse(start.Groups["qty"].Value,CultureInfo.InvariantCulture),
                decimal.Parse(match.Groups["unit"].Value.Replace(',','.'),CultureInfo.InvariantCulture)));
        }
        string Money(decimal amount)=>amount.ToString("0.00",CultureInfo.InvariantCulture).Replace('.',',')+" "+currency;
        var rows=new List<string>{"Продукт|Брой|Ед. цена|Стойност"};
        foreach(var item in entries)
            rows.Add($"{item.Description}|{item.Quantity}|{Money(item.Unit)}|{Money(item.Quantity*item.Unit)}");
        var changes=new List<DocChange>();
        if(source!="")changes.Add(new("heading","","Доставчик: "+(source.All(c=>!char.IsUpper(c))?source.ToUpperInvariant():source)));
        changes.Add(new("table","",string.Join("\n",rows)));
        changes.Add(new("heading","",(net?"Общо без ДДС: ":"Общо: ")+Money(entries.Sum(x=>x.Quantity*x.Unit))));
        if(rate is decimal pct){
            decimal sum=entries.Sum(x=>x.Quantity*x.Unit);
            decimal vat=decimal.Round(sum*pct/100,2,MidpointRounding.AwayFromZero);
            changes.Add(new("paragraph","","ДДС "+pct.ToString("0.##",CultureInfo.GetCultureInfo("bg-BG"))+"%: "+Money(vat)));
            changes.Add(new("heading","","Общо с ДДС: "+Money(sum+vat)));
        }
        if(days.Success)changes.Add(new("paragraph","","Валидност на офертата: "+days.Groups[1].Value+(days.Groups[1].Value=="1"?" ден":" дни")));
        if(net&&rate==null)changes.Add(new("paragraph","","Всички цени са без ДДС."));
        return new("Ценова оферта",changes);
    }
}
