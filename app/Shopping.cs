using Microsoft.Web.WebView2.Core;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

partial class Pilot {
    const string shopCode="""
(args=>{
'use strict';
const text=n=>(n?.innerText||n?.textContent||'').trim().replace(/\s+/g,' ');
const label=e=>[text(e),e.getAttribute('aria-label'),e.title,e.matches('input')?e.value:''].filter(Boolean).join(' ').trim();
const visible=e=>!!e&&!!e.getClientRects().length&&getComputedStyle(e).visibility!=='hidden';
const all=(s,p=document)=>[...p.querySelectorAll(s)].filter(visible);
const norm=s=>(s||'').normalize('NFKC').toLowerCase().replace(/(\d),(\d)/g,'$1.$2').replace(/(\d)(мм|кг|гр|kg|mm|ml|г|g)(?!\p{L})/gu,'$1 $2').replace(/[^\p{L}\d]+/gu,' ').trim();
const matches=(actual,query)=>{
 const words=norm(actual).split(' ');
 return norm(query).length>0&&norm(query).split(' ').every(t=>words.includes(t));
};
const unsafe=/checkout|check-out|payment|place.order|buy.now|add.to.cart|wc-ajax|remove|unsubscribe|delete|logout|плащане|поръчка|купи сега|премахни|изтрий|плати|завърши|buy now|order now/i;
function link(a){
 if(!a?.href||a.hasAttribute('download'))return '';
 try {
 const u=new URL(a.href,document.baseURI);
 if(!['https:','http:'].includes(u.protocol)||u.origin!==location.origin||u.username||u.password||unsafe.test(decodeURI(u.pathname+u.search))||u.searchParams.has('action'))return '';
 return u.href;
 } catch {return '';}
}
const anchors=all('a[href]');
const nameSelector='h1.product_title,h1.product-name,[itemprop="name"] h1,.product__title h1,[data-product-title],main h1,h1';
const title=text(all('.product_title,h1.product-name,.product__title h1,main h1,[data-product-title]')[0]||all(nameSelector).find(e=>!e.closest('header,nav,footer')));
const dangerousAction=/checkout|check[-_ ]out|payment|place.order|buy.now|remove.item|delete|logout|плащане|поръчка|купи сега|премахни|изтрий|плати|завърши|order now|kasse|bezahlen|commander|pagar|pagamento|оформить заказ/i;
const basket=/кошниц|количк|корзин|\b(cart|shopping bag|basket|warenkorb|panier|carrito|carrello|carrinho|mandje|koszyk)\b|\/(cart|basket|kolichka|koshnitsa)(\/|$)/i;
const add=/добав(и|яне|ете|и го).{0,26}(кошниц|количк)|сложи.{0,14}(кошниц|количк)|\badd\b.{0,16}\b(cart|bag|basket)\b|в корзину|in den warenkorb|ajouter au panier|añadir al carrito|aggiungi al carrello|adicionar ao carrinho|do koszyka|in winkelwagen/i;
const controls=all('button,input[type="submit"],input[type="button"],[role="button"],a.btn,a.button,[data-add-to-cart]');
function focus(e){
 e.scrollIntoView({block:'center',behavior:'smooth'});
 e.animate([{outline:'4px solid #1973ff',outlineOffset:'4px'},{outline:'3px solid #1973ff',outlineOffset:'4px'}],{duration:5000});
}
function err(error){return {error};}
""" + CatalogCode + """
if(args.op==='current'){
 if(!title||title.length>300||!controls.some(b=>add.test(label(b))))return err('Отвори страницата на конкретния продукт и повтори командата.');
 return {title};
}
if(args.op==='find'){
 const found=new Map();
 for(const a of anchors){
  const n=(text(a)||a.getAttribute('aria-label')||a.querySelector('img')?.alt||'').trim();
  if(!n||n.length>260||!matches(n,args.query)||unsafe.test(n)||add.test(n)||basket.test(n))continue;
  const href=link(a);if(!href||href===location.href)continue;
  const key=href.split('#')[0];if(!found.has(key)||found.get(key).name.length>n.length)found.set(key,{name:n,url:href});
 }
 const choices=[...found.values()].sort((a,b)=>a.name.length-b.name.length);
 const exact=choices.filter(x=>norm(x.name)===norm(args.query));
 const current=matches(title,args.query)&&controls.some(b=>add.test(label(b)));
 if(current)return {current:true};
 if(exact.length===1||choices.length===1){
  const pick=exact[0]||choices[0];
  const a=anchors.find(a=>a.href===pick.url);if(a)focus(a);return pick;
 }
 if(choices.length)return {multiple:choices.slice(0,6).map(x=>x.name)};
 }
if(args.op==='find'||args.op==='search'){
 const search=all('input[type=search],input[name=s],input[name=q],input[name=search],input[role=searchbox]').find(e=>e.form);
 if(search&&search.name&&!/action|checkout|remove|delete|add[-_]to[-_]cart/i.test(search.name)&&search.form.method.toLowerCase()==='get'){
  const f=search.form;const url=new URL(f.action||location.href,location.href);
  if(url.origin===location.origin&&!url.username&&!url.password&&!unsafe.test(decodeURI(url.pathname))&&!f.querySelector('input[type=password]')){
   url.search='';url.hash='';
   for(const h of f.querySelectorAll('input[type=hidden]'))if(['post_type','type','route','controller'].includes(h.name)&&!unsafe.test(h.value))url.searchParams.set(h.name,h.value);
   url.searchParams.set(search.name,args.query);
   return {search:url.href};
  }
 }
 return {};
}
if(args.op==='cart'){
 const rows=all('tr.cart_item, .cart-item, .cart_item, .cart__item, .cart-line, .cart-row, .cart-product, .cart-items__row, .wc-block-cart-items__row, .woocommerce-mini-cart-item, [data-cart-item], [data-line-item], .product-cart, .basket-item, .cartItem, .cartItemRow, .cart__row, [data-testid="cart-item"], [data-testid="basket-item"], [role="listitem"][data-product-id], .cart-grid .product-line-grid, .shopping-cart-item, #content table tbody tr, main table tbody tr');
 const clean=rows.filter(r=>!rows.some(x=>x!==r&&r.contains(x)));
 const same=clean.filter(r=>{
  const names=all('.product-name a,.product-name,.cart-item__name,.cart-item__title,.wc-block-components-product-name,a[href],h2,h3,h4,[data-product-name]',r);
  const target=new URL(args.url);
  const sameLink=all('a[href]',r).some(a=>{
   if(!link(a))return false;
   const dest=new URL(a.href);
   return dest.pathname===target.pathname&&dest.search===target.search&&dest.hash===target.hash;
  });
  return names.some(e=>norm(text(e))===norm(args.name))||(!names.length&&matches(text(r),args.name))||sameLink;
 });
 if(same.length>1)return err("Има няколко реда за този продукт. Провери вариантите в кошницата.");
 if(same.length===1){
  const row=same[0];
  if(args.variant&&!matches(text(row),args.variant))return err("В кошницата не мога да потвърдя избрания вариант. Провери реда на продукта.");
  const fields=all('input.qty,input[type=number],input[name*="quantity"],select[name*="quantity"],input[name*="updates"],[role=spinbutton],select[name=qty],input[name=qty]',row);
  if(fields.length>1)return err("Има няколко количества на един ред. Провери кошницата.");
  const q=fields[0];
  const qty=q?.value||q?.getAttribute('aria-valuenow')||text(all('.quantity,.qty,.product-quantity,[data-quantity],[data-testid=quantity]',row)[0]).match(/^(?:qty|quantity|количество)?\s*:?\s*(\d+)(?:\s*[×x]\s*.*|\s*бр\.?)?$/i)?.[1]||text(row).match(/(?:^|\s)(\d+)\s*[×x]\s+/i)?.[1];
  if(qty&&Number.isInteger(+qty)&&+qty>0){focus(row);return {count:+qty};}
  return {};
 }
 const empty=all('.cart-empty,.empty-cart,.wc-block-cart__empty-cart__title,.cart__empty-text,.woocommerce-mini-cart__empty-message,[data-cart-empty]').length||/(количка|кошница)(та)?( ви)? е празна|няма продукти в (кошницата|количката)|(?:cart|bag|basket) is (?:currently )?empty|warenkorb ist leer|panier est vide|корзина пуста/i.test(document.body.innerText);
 if(clean.some(r=>matches(text(r),args.name)))return err("Виждам подобен продукт в кошницата, но не мога да потвърдя реда му.");
 const identified=clean.length>0&&clean.every(r=>r.querySelector('input.qty,input[name*="quantity"],input[name*="updates"],.wc-block-components-quantity-selector__input,.product-quantity,.quantity,.qty,select[name=qty],input[name=qty]'));
 return empty||identified?{count:0}:{};
}
const cart=anchors.filter(a=>basket.test(label(a)+' '+a.pathname)&&link(a)&&!add.test(label(a))&&!unsafe.test(label(a))&&!a.hash&&a.href!==location.href&&!a.closest('.related,.upsells,.product-grid-item,.product-card,.products,.recommendations')).sort((a,b)=>Number(basket.test(b.pathname))-Number(basket.test(a.pathname)))[0];
const openDrawer=controls.find(e=>basket.test(label(e)+' '+(e.getAttribute('aria-label')||''))&&!add.test(label(e))&&!unsafe.test(label(e))&&!e.form&&!e.href&&!e.matches('[data-add-to-cart],.add_to_cart_button,[name=add]')&&!e.closest('.product-form,.product-card,form.cart'));
if(args.op==='drawer'){
 if(!openDrawer)return err("Не намирам бутон за преглед на кошницата.");
 openDrawer.click();return {ok:true};
}
if(!matches(title,args.query))return err("Името на отворения продукт не съвпада с описанието.");
if(args.compare&&all('.summary .out-of-stock,.product-info .sold-out,main .stock.out-of-stock').some(e=>!e.closest('.related,.products')))return {unavailable:true};
const buttons=controls.filter(b=>add.test(label(b))&&!unsafe.test(label(b))&&!b.closest('.related,.upsells,.cross-sells,.product-grid-item,.product-card,.products,.recommendations,[data-recommendations],footer'));
const primary=buttons.filter(b=>b.matches('.single_add_to_cart_button,[name=add],#button-cart,[data-add-to-cart]')||b.closest('form.cart,.product-form,.product-info,.product__info-container'));
const eligible=primary.length?primary:buttons;
if(eligible.length!==1)return err("Не открих един сигурен бутон за добавяне. Отвори страницата на конкретния продукт.");
const button=eligible[0], form=button.form||button.closest('form');
const scope=form||button.closest('.product-info,.product__info-container,.product-detail,.summary,main')||document;
if(button.disabled||button.getAttribute('aria-disabled')==='true'||button.classList.contains('disabled')||all('.out-of-stock,.sold-out',scope).length)return err("Продуктът е изчерпан или не е избран задължителен вариант.");
if(button.href&&(new URL(button.href).origin!==location.origin||dangerousAction.test(decodeURI(button.href))))return err("Бутонът води до непознато действие.");
if(form&&(new URL(form.action,location.href).origin!==location.origin||dangerousAction.test(decodeURI(form.action))||form.querySelector('input[type=password],input[autocomplete^=cc-]')))return err("Формата не е разпозната като обикновено добавяне в кошница.");
if(button.formAction&&button.getAttribute('formaction')&&(new URL(button.formAction).origin!==location.origin||dangerousAction.test(decodeURI(button.formAction))))return err("Неподдържан адрес на бутона.");
function fields(selector){
 const list=all(selector,scope);
 if(form)for(const e of form.elements)if(e.matches(selector)&&visible(e)&&!list.includes(e))list.push(e);
 return list;
}
const qty=fields('input[name=quantity],input.qty,input[name=qty],input[type=number][id*=quantity],select[name=quantity],select[name=qty],input[name*=quantity],input[role=spinbutton],input[id=quantity],input[aria-label*="quantity" i],input[aria-label*="количество" i]');
if(qty.length>1||(!qty.length&&args.amount!==1))return err("Магазинът не показва еднозначно поле за това количество.");
const q=qty[0];
if(args.compare&&q&&((q.max&&+q.max<args.amount)||(q.tagName==='SELECT'&&![...q.options].some(o=>!o.disabled&&+o.value===args.amount))))return {unavailable:true};
if(q&&((q.max&&+q.max<args.amount)||(q.min&&+q.min>args.amount)||q.disabled||q.readOnly&&+q.value!==args.amount))return err("Избраното количество не е разрешено от магазина.");
if(q?.tagName==='SELECT'&&![...q.options].some(o=>!o.disabled&&+o.value===args.amount))return err("Този брой липсва в списъка с количества.");
const variants=fields('select,input[type=radio]:checked,input[type=checkbox]:checked').filter(e=>e!==q);
if(variants.some(e=>!e.value))return err("Избери вариант на продукта преди добавяне.");
const variant=variants.map(e=>e.tagName==='SELECT'?text(e.selectedOptions[0]):text(e.labels?.[0])||e.value).join(', ');
const priceBox=all('.summary .price,.product-info .price,.product__info-container .price,main [itemprop=price],.product-price,.product__price,.price').find(e=>!e.closest('header,footer,.related,.products,.upsells,.cart-widget,.product-card,.product-grid-item,del'));
const price=salePrice(priceBox);
const product={name:title,price,variant,max:q?.max||'',url:location.href,cart:cart?.href||'',drawer:!!openDrawer,id:button.value||button.dataset.productId||'',label:label(button)};
if(title.length>300||variant.length>180||product.label.length>260)return err("Данните за продукта не са достатъчно ясни.");
if(args.op==='inspect'){focus(button);return product;}
if(!Object.keys(product).every(key=>product[key]===args.expected[key]))return err("Продуктът, цената или вариантът се промениха. Няма да натискам бутона.");
if(args.op==='set'){
 if(q&&+q.value!==args.amount){
  const proto=q.tagName==='SELECT'?HTMLSelectElement.prototype:HTMLInputElement.prototype;
  Object.getOwnPropertyDescriptor(proto,'value').set.call(q,String(args.amount));
  for(const name of ['input','change'])q.dispatchEvent(new Event(name,{bubbles:true}));
 }
 focus(button);return {ok:true};
}
if(args.op==='add'){
 if(q&&(+q.value!==args.amount||!q.checkValidity())||!q&&+(button.dataset.quantity||1)!==args.amount)return err("Количеството се промени или е невалидно.");
 if(form&&!form.checkValidity())return err("Има непопълнени полета. Провери избрания вариант.");
 button.click();return {ok:true};
}
return {};
})
""";
    static readonly Regex CartVerb=new(@"^(?:(?:моля[,\s]+|можеш ли да\s+|искам да\s+|please\s+))*(?:добави(?:ш|те)?|сложи(?:ш|те)?|постави(?:ш|те)?|прибави(?:ш|те)?|add|put)\s+",RegexOptions.IgnoreCase);
    static readonly Regex BasketWords=new(@"\b(?:(?:във моята|в моята|в(?:ъв)?|към|to (?:the |my )?|in (?:the |my )?)\s*)?(?:кошница(?:та)?|количка(?:та)?|cart|basket)\b",RegexOptions.IgnoreCase);
    static bool CartRequest(string input)=>CartVerb.IsMatch(StoreCommand(input).body)&&BasketWords.IsMatch(input);
    static (string product,int count) OrderTerms(string input){
        var s=Regex.Replace(CartVerb.Replace(input,"").Trim(),@"(?i)^ми\s+","");
        if(Regex.IsMatch(s,@"(?i)\b(плати|поръчай|купи|checkout|pay|order|изпрати|завърши)\b"))throw new Exception("Задай само добавяне на един вид продукт без поръчване или плащане.");
        s=BasketWords.Replace(s," ").Trim(' ',':','.',',','?','!');
        if(Regex.IsMatch(s,@"(?i)(?:^|\s)(?:\d+[,.]\d+|[-−]\d+)\s*(?:броя|брой|бр\.?|pcs|pieces|x|×)"))throw new Exception("Посочи цяло количество от 1 до 99 броя.");
        var qty=Regex.Match(s,@"(?i)(?:^|\s)(\d+)\s*(?:броя|брой|бр\.?|pcs|pieces|x|×)(?=\s|$|[-–])");
        if(!qty.Success)qty=Regex.Match(s,@"^(\d{1,2})\s+(?=[\p{L}])");
        int count=1;
        if(qty.Success){
            if(!int.TryParse(qty.Groups[1].Value,out count)||count<1||count>99)throw new Exception("Посочи цяло количество от 1 до 99 броя.");
            s=s.Remove(qty.Index,qty.Length);
        }
        s=Clean(s.Trim(' ','-',':','–','—',',','.'));
        s=Regex.Replace(s,@"(?i)^от\s+","");
        if(s.Length<2||s.Length>250||s.Contains('\n')||Regex.IsMatch(s,@"(?i)\d+\s*(?:брой|броя|бр\.)"))throw new Exception("Посочи един продукт с име и количество, например „Добави 1 бр. [име на продукта] в кошницата“.");
        return (s,count);
    }
    async Task<string> Shop(CoreWebView2 core,string request,CancellationToken ct){
        var (address,body)=StoreCommand(request);
        var compare=Cheapest.IsMatch(body);
        var (query,amount)=OrderTerms(Regex.Replace(Cheapest.Replace(body,""),@"[ \t]+"," "));
        void Stage(int stage){
            if(stage>1)live?.Mark("shop"+(stage-1),"ok");
            live?.Start("shop"+stage);
        }
        Stage(1);
        if(address!=null){
            address=KnownAddress(address)??throw new Exception("Провери адреса на магазина.");
            if(!ConfirmBrowsing("Да потърся ли продукта?",address+"\n"+query+" · "+amount+" бр.\nЩе поискам отделно потвърждение за добавяне.",[Origin(address)],true))return "Отказано.";
            MarkWeb("Отварям "+new Uri(address).Host);
            pageFailure=null;core.Navigate(address);await WaitPage(ct);
            if(!ValidUrl(core.Source)||Origin(core.Source)!=Origin(address))return "Сайтът пренасочи към друг адрес. Провери магазина.";
        }
        if(loadingPage)await WaitPage(ct);
        if(!ValidUrl(core.Source)||view?.Visible!=true)return "Първо отвори магазина вдясно. После повтори командата с името на продукта.";
        var site=Origin(core.Source);
        void Guard(){
            ct.ThrowIfCancellationRequested();
            if(usingGrant&&!Authorized([site]))throw new Exception("Временният достъп изтече.");
            if(!ValidUrl(core.Source)||Origin(core.Source)!=site||view?.Visible!=true)throw new Exception("Страницата или магазинът се промени. Операцията спря.");
        }
        async Task<JsonObject> Inspect(object requestObject){
            Guard();
            var data=await core.ExecuteScriptAsync(shopCode+"("+JsonSerializer.Serialize(requestObject)+")").WaitAsync(ct);
            var obj=JsonNode.Parse(data)?.AsObject()??throw new Exception("Магазинът не предостави четими данни.");
            if(obj["error"]!=null)throw new Exception(obj["error"]!.ToString());
            return obj;
        }
        async Task Visit(string url){
            Guard();
            if(!ValidUrl(url)||Origin(url)!=site)throw new Exception("Връзката води извън текущия магазин.");
            pageFailure=null;core.Navigate(url);await WaitPage(ct);Guard();
        }
        MarkWeb("1/5 · Търся "+query+" в "+new Uri(site).Host);
        JsonObject product;
        if(compare){
            Stage(2);
            product=await CompareOffers(query,amount,Inspect,Visit);
            query=product["name"]!.ToString();
        }else{
            if(Regex.IsMatch(query,@"(?i)^(?:този|текущия|отворения|избрания) (?:продукт|артикул)$|^this (?:product|item)$"))
                query=(await Inspect(new{op="current"}))["title"]!.ToString();
            for(int pass=0;pass<2;pass++){
                var hit=await Inspect(new{op="find",query});
                if(hit["current"]!=null)break;
                if(hit["multiple"] is JsonArray many)return "Намерих няколко съвпадения. Напиши точното име или отвори желания продукт.\n• "+string.Join("\n• ",many.Select(x=>x!.ToString()));
                if(hit["url"]!=null){
                    MarkWeb("Отварям "+hit["name"]);await Task.Delay(480,ct);
                    await Visit(hit["url"]!.ToString());break;
                }
                if(pass==0&&hit["search"]!=null){
                    MarkWeb("Проверявам търсачката на магазина…");
                    await Visit(hit["search"]!.ToString());continue;
                }
                return "Не открих точен продукт на страницата. Отвори продукта и повтори командата с пълното име.";
            }
            MarkWeb("2/5 · Проверявам името, варианта и допустимото количество…");
            Stage(2);
            product=await Inspect(new{op="inspect",query,amount});
        }
        Stage(3);
        string name=product["name"]!.ToString(),url=product["url"]!.ToString(),cart=product["cart"]!.ToString();
        if(cart==""&&product["drawer"]?.GetValue<bool>()!=true)return "Не открих достъп до кошницата за проверка. Нищо не е добавено.";
        string variant=product["variant"]!.ToString(),price=product["price"]!.ToString();
        async Task<int?> Count(bool after,int? expected=null){
            if(cart!=""){
                if(!ValidUrl(core.Source)||new Uri(core.Source).AbsoluteUri!=new Uri(cart).AbsoluteUri)await Visit(cart);
            }else if(!after||(await Inspect(new{op="cart",name,url,variant}))["count"]==null){
                await Inspect(new{op="drawer"});await Task.Delay(450,ct);
            }
            int? latest=null;
            for(int i=0;i<10;i++){
                var snapshot=await Inspect(new{op="cart",name,url,variant});
                latest=snapshot["count"]?.GetValue<int>();
                if(latest!=null&&(!after||latest==expected))break;
                await Task.Delay(350,ct);
            }
            return latest;
        }
        MarkWeb("3/5 · Проверявам наличното количество в кошницата…");
        var before=await Count(false);
        if(before==null)return "Не мога да установя началното количество в кошницата. Не натиснах бутона за добавяне.";
        await Visit(url);
        var now=await Inspect(new{op="inspect",query,amount});
        if(!JsonNode.DeepEquals(product,now))return "Данните за продукта се промениха след проверката на кошницата. Провери варианта и цената.";
        int total=checked(before.Value+amount);
        if(int.TryParse(product["max"]?.ToString(),out var limit)&&total>limit)return "Общият брой би надвишил показания лимит от "+limit+" бр. Нищо не е добавено.";
        var summary=name+(variant!=""?"\nВариант • "+variant:"")+"\nЦена на страницата • "+(price==""?"провери в магазина":price)+
                "\nВ кошницата сега • "+before+" бр.\nДобавям • "+amount+" бр.    Общо след това • "+total+" бр.";
        int version=navigationVersion;
        Stage(4);
        MarkWeb("4/5 · Изчаквам потвърждение за "+amount+" бр.");
        await Task.Delay(500,ct);
        Guard();
        if(version!=navigationVersion)throw new Exception("Страницата се промени. Провери продукта.");
        if(!AskUser(Notice.Cart,"Да добавя ли продукта?",site+"   •   Само добавяне в кошницата, без поръчка и плащане.","Добави "+amount+" бр.",summary))return "Отказано. Не натиснах бутона за добавяне.";
        Guard();
        if(version!=navigationVersion)throw new Exception("Страницата се промени. Провери продукта.");
        await Inspect(new{op="set",query,amount,expected=product});await Task.Delay(500,ct);
        if(version!=navigationVersion)throw new Exception("Магазинът промени страницата. Провери продукта.");
        var unsure="Не мога да потвърдя добавянето. Провери кошницата ръчно преди нов опит. Не повторих действието.";
        try{
            Stage(5);
            MarkWeb("5/5 · Натискам „Добави“ веднъж и сверявам количеството…");
            await Inspect(new{op="add",query,amount,expected=product});
            await Task.Delay(2000,ct);await WaitPage(ct);
            var result=await Count(true,total);
            if(result==total){live?.Mark("shop5","ok");live?.Finish("Готово");return "**Потвърдено в кошницата**\n"+name+(variant==""?"":" • "+variant)+"\nПреди • "+before+" бр.   Добавени • "+amount+" бр.   Общо • "+result+" бр.\nНе е направена поръчка.";}
            return unsure+(result==null?"":"\nОчаквах "+total+" бр., виждам "+result+" бр.");
        }catch(Exception e){return unsure+"\n"+e.Message;}
    }
}

