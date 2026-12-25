using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

partial class Pilot {
    sealed record PriceRow(string Product,string Url,decimal Price,string Currency,decimal Markup=0){
        public decimal Total=>decimal.Round(Price*(1+Markup/100m),2,MidpointRounding.AwayFromZero);
    }
    static string ProductQuery(string body){
        string query=Regex.Split(body,@"(?i)[,;]\s*(?!\d)|\s+(?:и\s+)?(?:сравни|направи|създай|подготви|изготви|експортирай|запази)\b")[0];
        query=Regex.Replace(query,@"(?i)^(?:намери|потърси|търси|сравни|избери|провери)\s+(?:ми\s+)?(?:всички(?:те)?\s+)?(?:цени(?:те)? на )?","");
        query=Cheapest.Replace(query,"").Trim();
        if(query.Length is <2 or >120||FlowFormats.IsMatch(query))throw BadChange("Посочи продукта след „намери“, отделен със запетая от задачите за файлове.");
        return query;
    }
    static List<PriceRow> ApplyMarkup(List<PriceRow> prices,string task){
        var rates=Regex.Matches(task,@"(?i)(?:(?<n>\d+(?:[.,]\d+)?)\s*%\s*надценка|надценка\s*(?:от\s*)?(?<n>\d+(?:[.,]\d+)?)\s*%)");
        if(prices.Count==0||prices.Any(x=>x.Price<=0)||prices.Select(x=>x.Currency).Distinct().Count()!=1)throw BadChange("Необходими са сравними цени в една валута.");
        if(Regex.IsMatch(task,@"(?i)ддс|отстъпк|брой|броя|\d\s*бр\b|доставк|валидност")||task.Count(c=>c=='%')!=rates.Count||rates.Count>1||rates.Count==0&&task.Contains("надцен",StringComparison.OrdinalIgnoreCase))
            throw BadChange("Поддържам единична цена и една надценка в проценти. Уточни допълнителните условия отделно.");
        var rate=rates.Count==0?0:decimal.Parse(rates[0].Groups["n"].Value.Replace(',','.'),CultureInfo.InvariantCulture);
        if(rate>1000)throw BadChange("Провери надценката.");
        return prices.OrderBy(x=>x.Price).Select(x=>x with{Markup=rate}).ToList();
    }
    static WriteIntent OfferStep(string ext,List<PriceRow> prices,string task){
        string Num(decimal n)=>n.ToString("0.00",CultureInfo.InvariantCulture);
        bool table=ext is ".xlsx" or ".csv" or ".tsv";
        var selected=(!table&&Cheapest.IsMatch(task)?prices.Take(1):prices).ToList();
        string title=table?"Сравнение на цени":"Оферта";
        var edits=new List<DocChange>();
        if(table){
            var grid=new List<string[]>{new[]{"Продукт","Цена","Валута","Надценка %","Крайна цена","Източник"}};
            grid.AddRange(selected.Select(p=>new[]{p.Product,Num(p.Price),p.Currency,Num(p.Markup),Num(p.Total),p.Url}));
            if(ext==".xlsx")edits=grid.SelectMany((row,i)=>row.Select((s,j)=>new DocChange("cell",ColumnName(j+1)+(i+1),s))).ToList();
            else edits.Add(new("content","",GridText(grid,ext)));
        }else{
            foreach(var p in selected){
                string text=p.Product+"\nЦена за 1 бр. • "+Num(p.Total)+" "+p.Currency+"\nИзточник • "+p.Url;
                edits.Add(new(ext==".pdf"?"page":"paragraph","",text));
            }
        }
        return new(ext,"Сравнение по единична цена",false,new(title,edits));
    }
    async Task<(List<PriceRow>? prices,string? page)> CollectSource(string site,string task,bool catalog,CancellationToken ct){
        var address=KnownAddress(site)??throw BadChange("Невалиден адрес.");
        string query=catalog?ProductQuery(task):"Прочит за обобщение с Ollama";
        if(!ConfirmBrowsing("Да прочета ли сайта за документите?",address+"\n"+query,[Origin(address)],true))throw new OperationCanceledException();
        driving=true;
        try{
            OpenBrowser();
            for(int j=0;j<160&&view?.CoreWebView2==null;j++)await Task.Delay(100,ct);
            var core=view?.CoreWebView2??throw BadChange("Браузърът не е готов.");
            string origin=Origin(address);
            void GuardSite(){
                ct.ThrowIfCancellationRequested();
                if(usingGrant&&!Authorized([origin])||view?.CoreWebView2!=core||split.Panel2Collapsed||!ValidUrl(core.Source)||Origin(core.Source)!=origin)throw BadChange("Променен сайт или изтекъл достъп.");
            }
            async Task Visit(string url){
                ct.ThrowIfCancellationRequested();
                if(!ValidUrl(url)||Origin(url)!=origin||Regex.IsMatch(url,@"(?i)add.to.cart|checkout|logout|remove.item"))throw BadChange("Връзката не е за четене в избрания сайт.");
                pageFailure=null;core.Navigate(url);await WaitPage(ct);GuardSite();
            }
            await Visit(address);
            if(!catalog){
                var data=await WebEvidence(core,ct);GuardSite();
                if(string.IsNullOrWhiteSpace(data.Text))throw BadChange("Няма четим текст.");
                return (null,data.Url+"\n"+data.Text);
            }
            async Task<JsonObject> Inspect(object request){
                GuardSite();
                var raw=await core.ExecuteScriptAsync(shopCode+"("+JsonSerializer.Serialize(request)+")").WaitAsync(ct);
                GuardSite();return JsonNode.Parse(raw)?.AsObject()??throw BadChange("Нечетим каталог.");
            }
            var offers=await CollectOffers(query,Inspect,Visit);
            var results=offers.Where(x=>ValidUrl(x.Key)&&Origin(x.Key)==origin).Select(x=>new PriceRow(x.Value.name,x.Key,x.Value.value,x.Value.currency)).ToList();
            if(results.Count!=offers.Count||results.Count>82)throw BadChange("Уточни категорията до 82 оферти от един сайт.");
            Say("LocalPilot","Сравнявам видимите каталожни цени без доставка. Наличността и цената в количката не са потвърдени.",step:true);
            return (results,null);
        }finally{driving=false;usingGrant=false;}
    }
}
