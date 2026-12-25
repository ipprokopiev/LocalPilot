using System.Globalization;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

partial class Pilot {
    static readonly Regex ShopPrefix=new(@"^(?:влез (?:в|във)|отвори|зареди|посети|(?:от)?иди (?:на|в)|open|go to) (?:сайта )?((?:https?://)?(?:[\w-]+\.)+[\p{L}]{2,}/?)(?:,? (?:и |после |and |then )?)",RegexOptions.IgnoreCase);
    static readonly Regex Cheapest=new(@"\b(?:най[ ‑–-]*евтин(?:ия[т]?|ата|ото|ите|а|о|и)?|(?:с )?най[ ‑–-]*ниска(?:та)? цена|(?:the )?(?:cheapest|lowest[ -]priced))\b",RegexOptions.IgnoreCase);
    static (string? address,string body) StoreCommand(string input){
        var s=Regex.Replace(input.Trim(),@"[ \t]+"," ");
        s=Regex.Replace(s,@"(?i)^(?:/web\b|(?:уеб агент|браузър)\s*[:,])\s*","");
        var m=ShopPrefix.Match(s);
        return m.Success?(m.Groups[1].Value,s[m.Length..]):(null,s);
    }
    const string CatalogCode="""
function salePrice(node){
 if(!node)return '';
 const copy=(all('ins,.sale-price,.special-price',node)[0]||node).cloneNode(true);
 copy.querySelectorAll('del,s,.old-price,.screen-reader-text,.sr-only,[hidden],.price-per-unit,.unit-price').forEach(e=>e.remove());
 return text(copy).slice(0,120);
}
if(args.op==='catalog'){
 const aliases=['white бял бяла бяло бели','black черен черна черно черни','red червен червена червено червени','green зелен зелена зелено зелени','blue син синя синьо сини','yellow жълт жълта жълто жълти','pink розов розова розово розови','grey gray сив сива сиво сиви','filament filaments филамент филаменти филаментите','kg кг','mm мм','g г гр'].map(s=>s.split(' '));
 const words=s=>norm(s).split(' ').filter(Boolean).map(w=>aliases.find(g=>g.includes(w))?.[0]||w);
 const colors=aliases.slice(0,8).map(g=>g[0]), terms=words(args.query), color=terms.find(t=>colors.includes(t));
 const base=terms.filter(t=>!colors.includes(t)), items=[], categories=[];
 let filter='',next='';
 const cards='.product,.product-grid-item,.wd-product,.type-product,.product-card,.product-item,[data-product-id],article,li.product';
 const prices='.price,.product-price,.product__price,[itemprop=price],.money,[data-price]';
 for(const a of anchors){
  const href=link(a).split('#')[0], n=text(a)||a.getAttribute('aria-label')||a.querySelector('img')?.alt||'';
  if(!href||a.getAttribute('href')?.startsWith('#')||href===location.href.split('#')[0]||unsafe.test(n)||add.test(n)||basket.test(n)||a.closest('footer,.related,.upsells,.cross-sells,.recommendations'))continue;
  if(a.matches('[rel~=next],.next.page-numbers,.pagination .next,.next a,.pagination-next')||a.closest('.pagination,nav')&&/^(next|следваща|следващ|›|→)$/i.test(n)){next=href;continue;}
  if(!n||n.length>300)continue;
  const w=words(n);
  let card=a.closest(cards);
  if(!card&&a.closest('h2,h3,h4,.product-title,.product-name')){
   for(let p=a.parentElement,i=0;p&&i<4;i++,p=p.parentElement){
    if(p.querySelectorAll('h2,h3,h4').length>1)break;
    if(p.querySelector(prices)){card=p;break;}
   }
  }
  if(card){
   if(!terms.length||!terms.every(t=>w.includes(t))||color&&w.some(t=>colors.includes(t)&&t!==color))continue;
   if(card.matches('.outofstock,.sold-out')||all('.out-of-stock,.sold-out',card).length||/изчерпан|out of stock|sold out/i.test(text(card)))continue;
   const price=salePrice(all(prices,card).find(e=>!e.closest('del,s,.old-price')));
   items.push({name:n,url:href,price});
  }else{
   const clean=w.filter(t=>!/^\d+$/.test(t)&&!['виж','всички','view','all'].includes(t));
   if(color&&clean.length===1&&clean[0]===color&&!filter)filter=href;
   if(clean.length&&clean.every(t=>base.includes(t)))categories.push({url:href,score:new Set(clean).size});
  }
 }
 return {items:items.slice(0,250),overflow:items.length>250,category:categories.sort((a,b)=>b.score-a.score)[0]?.url,filter,next};
}
""";
    static (decimal value,string currency)? UnitPrice(string raw){
        var m=Regex.Match(raw.Trim(),@"(?i)^(€|\$|£|лв\.?|EUR|BGN|USD|GBP)?\s*(\d{1,3}(?:[\s.,]\d{3})+|\d+)(?:[.,](\d{1,2}))?\s*(€|\$|£|лв\.?|EUR|BGN|USD|GBP)?$");
        if(!m.Success||m.Groups[1].Success==m.Groups[4].Success)return null;
        var currency=(m.Groups[1].Value+m.Groups[4].Value).ToUpperInvariant() switch {"€"=>"EUR","ЛВ" or "ЛВ."=>"BGN","£"=>"GBP",var c=>c};
        var number=Regex.Replace(m.Groups[2].Value,@"\D","")+"."+m.Groups[3].Value;
        return decimal.TryParse(number,NumberStyles.AllowDecimalPoint,CultureInfo.InvariantCulture,out var v)&&v>0?(v,currency):null;
    }
    async Task<Dictionary<string,(string name,decimal value,string currency)>> CollectOffers(string query,Func<object,Task<JsonObject>> inspect,Func<string,Task> visit){
        var offers=new Dictionary<string,(string name,decimal value,string currency)>(StringComparer.Ordinal);
        var seen=new HashSet<string>();
        bool category=false,filtered=false,searched=false;
        int skipped=0;
        for(int page=1;page<=10;page++){
            var data=await inspect(new{op="catalog",query});
            if(data["overflow"]!.GetValue<bool>())throw new Exception("Твърде много оферти. Уточни продукта.");
            string PathFor(string key)=>data[key]?.ToString()??"";
            string dest="",step="";
            if(!category&&!filtered&&!searched&&PathFor("category")!=""){
                category=true;dest=PathFor("category");step="Отварям подходящата категория";
            }else if(!filtered&&PathFor("filter")!=""){
                filtered=true;dest=PathFor("filter");step="Прилагам филтъра за цвят";
            }else{
                foreach(var item in data["items"]!.AsArray()){
                    if(UnitPrice(item!["price"]!.ToString()) is not {} p){skipped++;continue;}
                    offers.TryAdd(item["url"]!.ToString(),(item["name"]!.ToString(),p.value,p.currency));
                }
                MarkWeb($"Страница {page} · {offers.Count} различни оферти с разчетена цена до момента.");
                dest=PathFor("next");step="Преглеждам следващата страница";
                if(dest==""&&offers.Count==0&&!searched){
                    searched=true;
                    dest=(await inspect(new{op="search",query}))["search"]?.ToString()??"";
                    step="Пробвам търсачката на магазина";
                }
            }
            if(dest=="")break;
            if(page==10||!seen.Add(dest))throw new Exception("Не успях да обходя всички страници. Уточни продукта или отвори по-тясна категория.");
            MarkWeb(step+"…");await visit(dest);
        }
        if(offers.Count==0)throw new Exception("Не намерих налични оферти с еднозначна цена за „"+query+"“. Отвори категорията или уточни името.");
        if(offers.Values.Select(x=>x.currency).Distinct().Count()!=1)throw new Exception("Цените са в различни валути. Избери една валута в магазина.");
        MarkWeb($"Сравнявам {offers.Count} оферти по цена за брой. Пропуснати записи с неясна цена • {skipped}.");
        return offers;
    }
    async Task<JsonObject> CompareOffers(string query,int amount,Func<object,Task<JsonObject>> inspect,Func<string,Task> visit){
        var offers=await CollectOffers(query,inspect,visit);
        foreach(var (url,offer) in offers.OrderBy(x=>x.Value.value).Take(12)){
            MarkWeb($"Проверявам {offer.name} · {offer.value:0.00} {offer.currency} за брой");
            await visit(url);
            var product=await inspect(new{op="inspect",query=offer.name,amount,compare=true});
            if(product["unavailable"]!=null){MarkWeb("Магазинът не допуска "+amount+" бр. Продължавам…");continue;}
            if(product["url"]!.ToString()!=url)throw new Exception("Магазинът пренасочи към друга страница. Провери офертата.");
            if(UnitPrice(product["price"]!.ToString())!=(offer.value,offer.currency)||product["variant"]!.ToString()!="")
                throw new Exception("Цената или вариантът се различава от каталога. Провери отворената оферта.");
            MarkWeb($"Най-ниска цена сред проверените оферти за този брой · {amount} × {offer.value:0.00} = {amount*offer.value:0.00} {offer.currency} без доставка.");
            return product;
        }
        throw new Exception("Не потвърдих исканото количество сред проверените оферти.");
    }
}
