using System.Globalization;
using System.Text.RegularExpressions;

partial class Pilot {
    static bool WantsVat(string task)=>Regex.IsMatch(task,@"(?i)\b(?:с(?:ъс)?\s+(?:\d+(?:[.,]\d+)?\s*%\s*)?ДДС|начисли\s+ДДС|(?:добави|включи|изчисли|сметни)\s+(?:\d+(?:[.,]\d+)?\s*%\s*)?ДДС)\b");
    static decimal? VatRate(string text){
        var rates=Regex.Matches(text,@"(?i)(?:\bДДС\s*(?:от|е|на|:|=|\()?\s*(?<rate>\d{1,3}(?:[.,]\d+)?)\s*%|(?<![\d.,])(?<rate>\d{1,3}(?:[.,]\d+)?)\s*%\s*ДДС\b)")
            .Select(m=>decimal.Parse(m.Groups["rate"].Value.Replace(',','.'),CultureInfo.InvariantCulture)).Distinct().ToList();
        if(rates.Count!=1||rates[0]>100)return null;
        return rates[0];
    }
    decimal? ChooseRate(){
        using var d=new Sheet{Text="Ставка на ДДС",Icon=Icon,ClientSize=new(512,237)};
        var title=new Label{Text="Каква ставка на ДДС да използвам?",Font=F(21,true),Bounds=new(22,20,474,36)};
        var note=new Label{Text="Не открих еднозначна ставка. Въведи процент, за да изчисля сумите преди запис.",Font=F(15),ForeColor=muted,Bounds=new(23,62,460,51)};
        var rate=new TextBox{Font=F(19),Bounds=new(25,117,131,36),AccessibleName="ДДС в проценти",PlaceholderText="Процент"};
        var suffix=new Label{Text="%",Font=F(18),Bounds=new(161,120,40,30)};
        var ok=Btn("Продължи");ok.SetBounds(336,175,148,40);ok.BackColor=blue;ok.ForeColor=Color.White;ok.DialogResult=DialogResult.OK;ok.Enabled=false;
        var cancel=Btn("Откажи");cancel.SetBounds(198,175,128,40);cancel.DialogResult=DialogResult.Cancel;
        decimal value=0;
        rate.TextChanged+=(_,_)=>ok.Enabled=decimal.TryParse(rate.Text.Trim().TrimEnd('%').Replace(',','.'),NumberStyles.AllowDecimalPoint,CultureInfo.InvariantCulture,out value)&&value>=0&&value<=100;
        d.Controls.AddRange([title,note,rate,suffix,ok,cancel]);d.AcceptButton=ok;d.CancelButton=cancel;
        return d.ShowDialog(this)==DialogResult.OK?value:null;
    }
    static DocPlan? ChangeValidity(DocData data,string task){
        var requested=Regex.Match(task,@"(?i)^(?:(?:смени|промени|направи|поправи|задай)\s+)?(?:валидност(?:та)?|срок(?:а|ът)?)(?: на офертата)?(?: да (?:е|бъде|стане)| на| за|:)?\s*([1-9]\d{0,3})\s*(дни|дена|ден)\.?$");
        if(!requested.Success)return null;
        var found=data.Parts.Where(p=>Regex.IsMatch(p.Text,@"(?i)валидн|срок на офертата")).ToList();
        if(found.Count!=1)return null;
        var before=found.Single().Text;
        var old=Regex.Matches(before,@"(?i)\b\d+\s*(?:дни|дена|ден)\b");
        if(old.Count!=1)return null;
        string after=before.Replace(old[0].Value,requested.Groups[1].Value+" "+requested.Groups[2].Value);
        return new("Валидност",[new("replace",before,after)]);
    }
    static DocPlan? PriceTable(DocData data,string task,decimal rate){
        // Only calculate locally from a single unambiguous series of labelled net prices.
        var parts=data.Parts;
        var days=Regex.Match(task,@"(?i)\bвалидн\w*[^0-9\n]{0,40}([1-9]\d{0,3})\s*(дни|дена|ден)\b");
        if(Regex.IsMatch(task,@"(?i)\b(смени|замени|отстъпк\w*|закръгли|увеличи|намали|доставка|промени|махни|изтрий|добави още)\b")||
           !days.Success&&Regex.IsMatch(task,@"(?i)\bвалидн"))return null;
        var matches=parts.Select(p=>Regex.Match(p.Text,@"^[\s•·*\-]*(?<key>[^:|]{1,65}):\s*(?<value>[^|\n]+)$")).ToArray();
        int[] Find(string pattern)=>Enumerable.Range(0,matches.Length).Where(i=>matches[i].Success&&Regex.IsMatch(matches[i].Groups["key"].Value,pattern,RegexOptions.IgnoreCase)).ToArray();
        var net=Find(@"(?:общ|сума|стойност).*без\s+ДДС");
        var unit=Find(@"^(?:единична\s+)?цена.*без\s+ДДС");
        var quantity=Find(@"^(количество|брой)\b");
        if(net.Length!=1||unit.Length>1||quantity.Length>1||parts.Any(p=>Regex.IsMatch(p.Text,@"(?i)\bс(?:ъс)?\s+ДДС\b")))return null;
        int first=net[0],last=first;
        while(first>0&&matches[first-1].Success)first--;
        while(last+1<parts.Count&&matches[last+1].Success)last++;
        if(unit.Concat(quantity).Any(i=>i<first||i>last))return null;
        string Value(int i)=>matches[i].Groups["value"].Value.Trim();
        const string number=@"\d+(?:[ \u00a0\u202f]\d{3})*(?:[.,]\d{1,2})?";
        Match Money(int i)=>Regex.Match(Value(i),@"(?i)^("+number+@")\s*(евро|EUR|€|лв\.?|BGN|USD|\$)(?:\s*(?:на|/|за)\s*(?:брой|бр\.?))?$");
        decimal Amount(Match m)=>decimal.Parse(Regex.Replace(m.Groups[1].Value,@"\s","").Replace(',','.'),CultureInfo.InvariantCulture);
        var total=Money(net[0]);
        if(!total.Success)return null;
        decimal sum=Amount(total);
        string currency=total.Groups[2].Value;
        decimal Tax(decimal v)=>decimal.Round(v*rate/100m,2,MidpointRounding.AwayFromZero);
        string Display(decimal v)=>v.ToString("#,##0.00",CultureInfo.InvariantCulture).Replace(","," ").Replace('.',',')+" "+currency;
        var rows=new List<string>{"Показател|Стойност"};
        for(int i=first;i<=last;i++){
            string key=matches[i].Groups["key"].Value.Trim();
            if(Regex.IsMatch(key,@"(?i)валидн|^ДДС"))return null;
            rows.Add(key+"|"+Value(i));
            if(unit.Contains(i)){
                var price=Money(i);
                if(!price.Success||price.Groups[2].Value!=currency||quantity.Length==0&&!Regex.IsMatch(Value(i),@"(?i)брой|бр\."))return null;
                decimal single=Amount(price);
                if(quantity.Length==1){
                    var count=Regex.Match(Value(quantity[0]),@"(?i)^("+number+@")\s*(?:брой|броя|бр\.?)?$");
                    if(!count.Success)return null;
                    if(decimal.Round(single*Amount(count),2,MidpointRounding.AwayFromZero)!=sum)
                        throw BadChange("Количеството по единичната цена не съвпада с общата сума. Уточни коя стойност е вярна.");
                }
                rows.Add("Цена на брой с ДДС|"+Display(single+Tax(single)));
            }
        }
        rows.Add("ДДС ("+rate.ToString("0.####",CultureInfo.GetCultureInfo("bg-BG"))+"%)|"+Display(Tax(sum)));
        rows.Add("Обща сума с ДДС|"+Display(sum+Tax(sum)));
        var changes=new List<DocChange>();
        if(days.Success){
            string duration=days.Groups[1].Value+" "+days.Groups[2].Value;
            var old=parts.Where(p=>Regex.IsMatch(p.Text,@"(?i)валидн|срок на офертата")).ToList();
            if(old.Count>1)return null;
            if(old.Count==0)rows.Add("Валидност на офертата|"+duration);
            else{
                var periods=Regex.Matches(old[0].Text,@"(?i)\b\d+\s*(?:дни|дена|ден)\b");
                if(periods.Count!=1)return null;
                string revised=old[0].Text.Replace(periods[0].Value,duration);
                if(revised!=old[0].Text)changes.Add(new("replace",old[0].Text,revised));
            }
        }
        int Index(int i)=>int.Parse(parts[i].Location.Split(' ')[^1]);
        if(Index(last)-Index(first)!=last-first)return null;
        changes.Add(new("table",$"{Index(first)}-{Index(last)}",string.Join("\n",rows)));
        return new("Таблица",changes);
    }
}
