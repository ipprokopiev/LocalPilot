using System.Text.Json;
using Microsoft.Web.WebView2.WinForms;
partial class Pilot {
    sealed record StatsFilter(int period,int group,string start,string end,string model,string project,bool chat);
    void ShowUsage(){
        if(refreshStats!=null)return;
        using var form=new Form{Text="Статистика на токените",Icon=Icon,ClientSize=new Size(998,642),MinimumSize=new Size(650,485),
            BackColor=Color.FromArgb(245,245,248),StartPosition=FormStartPosition.CenterParent};
        var web=new WebView2{Dock=DockStyle.Fill,CreationProperties=new(){UserDataFolder=Path.Combine(root,"ChatView")}};
        form.Controls.Add(web);
        bool fallback=false;
        var names=Library().ToDictionary(p=>p.Id,p=>p.Title);
        string Title(string id)=>id==""?"Без проект":names.GetValueOrDefault(id,"Проект")+" · "+Clip(id,6).TrimEnd('…');
        StatsFilter? query=null;
        void Render(){
            if(query is not {} q||web.IsDisposed||form.IsDisposed)return;
            var rows=UsageRows();var today=DateTime.Today;
            var from=q.period switch{1=>today,2=>WeekStart(today),3=>new DateTime(today.Year,today.Month,1),
                4=>today.AddDays(-6),5=>today.AddDays(-29),6 when DateTime.TryParse(q.start,out var a)=>a,
                _=>rows.Length==0?today:rows.Min(r=>r.Day)};
            var to=q.period==6&&DateTime.TryParse(q.end,out var b)?b:today;
            var data=FilterUsage(rows,from,to,q.model,q.project,q.chat?ChatKey:null);
            var sorted=q.group>=2?data.OrderByDescending(r=>r.At).ToArray():data;
            var sets=sorted.Select((r,i)=>(r,i)).GroupBy(x=>q.group switch{
                1=>x.r.Project,2=>x.r.Day.ToString("dd.MM.yyyy"),3=>WeekStart(x.r.Day).ToString("dd.MM.yyyy"),
                4=>x.r.Day.ToString("MM.yyyy"),5=>x.i.ToString(),_=>x.r.Model},x=>x.r);
            var items=sets.Select(g=>new{
                name=q.group==1?Title(g.Key):q.group==5?g.First().At.LocalDateTime.ToString("dd.MM.yy HH:mm:ss")+" · "+g.First().Model:g.Key,
                count=g.Count(),input=g.Sum(r=>r.Input),output=g.Sum(r=>r.Output),total=g.Sum(r=>r.Total),rate=Rate(g)
            }).OrderByDescending(g=>q.group<2?g.total:0);
            web.CoreWebView2.PostWebMessageAsJson(JsonSerializer.Serialize(new{
                models=rows.Select(r=>r.Model).Distinct().Order().Select(m=>new[]{m,m}),
                projects=rows.Select(r=>r.Project).Distinct().Select(id=>new[]{id,Title(id)}).OrderBy(a=>a[1]),
                start=from.ToString("yyyy-MM-dd"),end=to.ToString("yyyy-MM-dd"),group=q.group,
                totals=new long[]{data.Sum(r=>r.Total),data.Sum(r=>r.Input),data.Sum(r=>r.Output),data.Length},
                tasks=data.Select(r=>r.TaskId).Distinct().Count(),rate=Rate(data),items,
                error=usageError!=""?usageError:from>to?"Началната дата трябва да е преди крайната.":data.Length==0?"Няма заявки за избраните филтри.":""
            }));
        }
        refreshStats=Render;
        form.Shown+=async(_,_)=>{
            try{
                await web.EnsureCoreWebView2Async();
                if(web.IsDisposed)return;
                web.ZoomFactor=96.0/web.DeviceDpi;
                var core=web.CoreWebView2;
                core.Settings.AreHostObjectsAllowed=false;core.Settings.AreDevToolsEnabled=false;
                core.NewWindowRequested+=(_,e)=>e.Handled=true;
                core.NavigationStarting+=(_,e)=>{if(e.Uri!="about:blank"&&!e.Uri.StartsWith("data:text/html"))e.Cancel=true;};
                core.WebMessageReceived+=(_,e)=>{
                    if(e.Source!="about:blank"||web.IsDisposed)return;
                    try{
                        var filter=JsonSerializer.Deserialize<StatsFilter>(e.WebMessageAsJson);
                        if(filter==null||filter.group is <0 or >5)return;
                        query=filter;Render();
                    }catch(JsonException){}
                };
                core.NavigateToString(StatsHtml);
            }catch(Exception){if(!form.IsDisposed){fallback=true;form.Close();}}
        };
        try{form.ShowDialog(this);}finally{refreshStats=null;}
        if(fallback&&!IsDisposed)NativeUsage();
    }
    const string StatsHtml="""
<!doctype html><html lang="bg"><meta charset="utf-8">
<meta http-equiv="Content-Security-Policy" content="default-src 'none'; script-src 'unsafe-inline'; style-src 'unsafe-inline'">
<style>
*{box-sizing:border-box}
body{margin:0;background:#f5f5f8;color:#1c1c21;font:14px "Segoe UI",sans-serif;font-variant-numeric:tabular-nums;padding:24px clamp(16px,3vw,42px)}
main{max-width:1300px;margin:auto}
header,.line,.legend,.switch,article,.metrics,nav{display:flex;align-items:center}
header,.line{justify-content:space-between;gap:12px;flex-wrap:wrap}
h1{font-size:27px;letter-spacing:-.7px;margin:0;font-weight:650}
.switch{position:relative;gap:10px;font-weight:500;cursor:pointer}
.switch input{opacity:0;position:absolute}
.switch i{background:#ceced4;border-radius:20px;padding:3px;width:42px;transition:background .16s}
.switch i:before{display:block;content:'';background:white;width:20px;height:20px;border-radius:50%;box-shadow:0 1px 4px #0003;transition:transform .16s}
.switch input:checked+i{background:#2cbf63}
.switch input:checked+i:before{transform:translateX(16px)}
:focus-visible,.switch input:focus-visible+i{outline:3px solid #007aff80;outline-offset:2px}
.filters{display:grid;grid-template-columns:1.32fr 1fr 1fr 1.53fr 1.56fr;gap:12px;margin:21px 0}
.filters label{min-width:0;font-size:13px;font-weight:500;color:#62626c}
select,input[type=date]{display:block;margin-top:6px;border:1px solid #dedee4;background:white;border-radius:10px;width:100%;height:37px;padding:0 9px;color:#1d1d23;font:14px "Segoe UI";cursor:pointer;box-shadow:0 1px 2px #15152406;text-overflow:ellipsis}
.date{position:relative}
.date span{position:absolute;left:11px;bottom:9px;color:#1d1d23;font:14px "Segoe UI";pointer-events:none}
.date input:not(:focus)::-webkit-datetime-edit{opacity:0}
.date input:focus+span{display:none}
select:hover,input[type=date]:hover{border-color:#9898a5}
.metrics{gap:14px;display:grid;grid-template-columns:repeat(4,1fr)}
section,article{background:white;border-radius:17px;box-shadow:0 2px 6px #15153006,0 0 0 1px #14143108}
article{padding:18px 15px;gap:13px;min-width:0}
article i{width:37px;height:37px;display:grid;place-items:center;flex:none;border-radius:12px;background:var(--tint);color:var(--accent)}
svg{width:22px;height:22px;fill:none;stroke:currentColor;stroke-width:1.85;stroke-linecap:round;stroke-linejoin:round}
article span{font-size:13px;color:#61616a;font-weight:500}
strong{display:block;font-size:26px;letter-spacing:-.6px;font-weight:650;line-height:1.24;margin-top:2px}
section{margin-top:19px;overflow:hidden}
.summary{padding:19px 21px 12px}
h2{font-size:18px;letter-spacing:-.35px;margin:0}
#speed,footer,#error{font-size:13px;color:#65656f}
nav{background:#eeeef2;border-radius:10px;padding:3px;gap:2px;margin:16px 0 0}
button{color:#454551;border:0;background:none;font:500 14px "Segoe UI";padding:7px 4px;border-radius:8px;cursor:pointer;flex:1}
button:hover{background:#ffffff80}
button:active{background:#dadbe1}
button[aria-pressed=true]{color:#14141a;background:white;box-shadow:0 1px 4px #15153520;font-weight:600}
#bar{display:flex;height:10px;gap:2px;overflow:hidden;border-radius:8px;margin:21px 0 7px;background:#ededf3}
#bar div{min-width:2px}
.table{max-height:max(170px,calc(100vh - 460px));overflow:auto}
table{width:100%;border-spacing:0;text-align:right;font-size:14px}
th,td{padding:13px 10px;white-space:nowrap}
th{font-weight:500;font-size:13px;color:#63636f;background:#fafafd;position:sticky;top:0}
td{border-top:1px solid #eeeef2}
td:first-child,th:first-child{text-align:left;padding-left:22px}
td:last-child,th:last-child{padding-right:22px}
td:first-child{max-width:30vw;overflow:hidden;text-overflow:ellipsis;font-weight:500}
td:nth-child(5){font-weight:650}
td small{font-size:12px;color:#63636e;display:inline-block;width:54px;font-weight:400}
td i{display:inline-block;border-radius:50%;width:10px;height:10px;margin-right:10px}
tr:hover td{background:#f6f9ff}
#error{padding:20px;text-align:center}
footer{padding:14px 3px 4px;line-height:1.5}
@media(max-width:890px){.filters{grid-template-columns:repeat(6,1fr)}.filters label{grid-column:span 2}.filters label:nth-last-child(-n+2){grid-column:span 3}article{padding:14px 10px;gap:7px}article i{width:27px;height:27px;border-radius:8px}strong{font-size:21px}.metrics{gap:8px}}
@media(max-width:735px){.metrics{grid-template-columns:repeat(2,1fr)}nav{display:grid;grid-template-columns:repeat(3,1fr)}}
@media(prefers-reduced-motion:reduce){*{transition:none!important}}
</style>
<main>
<header><h1>Използвани токени</h1><label class="switch">Само този чат<input id="chat" type="checkbox" role="switch"><i></i></label></header>
<div class="filters"><label>Период<select id="period"></select></label><label class="date">От<input type="date" id="start"><span></span></label><label class="date">До<input type="date" id="end"><span></span></label><label>Модел<select id="model"></select></label><label>Проект<select id="project"></select></label></div>
<div class="metrics"></div>
<section><div class="summary"><div class="line"><h2>Разпределение</h2><div id="speed"></div></div>
<nav aria-label="Групиране"></nav><div id="bar"></div></div>
<div class="table"><table><thead><tr><th>Модел</th><th>Заявки</th><th>Вход</th><th>Изход</th><th>Общо</th><th>Токена/сек.</th></tr></thead><tbody></tbody></table><div id="error" role="status" hidden></div></div></section>
<footer>Данни от Ollama за чат, код, планиране и тестове. Прекъснатите заявки без отчет не се броят.</footer>
</main><script>
const $=s=>document.querySelector(s),fmt=n=>n.toLocaleString('fr-FR'),el=(tag,parent,text='')=>{let e=document.createElement(tag);e.textContent=text;parent.append(e);return e}
let group=0
const periods=['Всички периоди','Днес','Тази седмица','Този месец','Последни 7 дни','Последни 30 дни','По избор']
periods.forEach((s,i)=>$('#period').add(new Option(s,i)))
const colors=['#007aff','#8956e8','#00a887','#f78c26','#e95279','#599fae']
const totals=['Общо токени','Входящи','Изходящи','Заявки'].map((label,i)=>{
 let a=el('article',$('.metrics')),icon=el('i',a),text=el('div',a)
 a.style.setProperty('--accent',colors[i]);a.style.setProperty('--tint',colors[i]+'19')
 const path=['M3 7l9-4 9 4-9 4z M3 12l9 4 9-4 M3 17l9 4 9-4','M12 3v16 M5 12l7 7 7-7','M12 21V5 M5 12l7-7 7 7','M4 4h16v13H9l-5 4z M8 9h8 M8 13h5'][i]
 icon.innerHTML='<svg viewBox="0 0 24 24"><path d="'+path+'"/></svg>'
 el('span',text,label);return el('strong',text,'—')
})
function update(){
 const v=id=>$('#'+id).value
 chrome.webview.postMessage({period:+v('period'),group,start:v('start'),end:v('end'),model:v('model')||'*',project:$('#project').options.length?v('project'):'*',chat:$('#chat').checked})
}
const tabs=['Модели','Проекти','Дни','Седмици','Месеци','Заявки'].map((t,i)=>{
 let b=el('button',$('nav'),t);b.onclick=()=>{group=i;update()};return b
})
document.onchange=e=>{if(e.target.type==='date')$('#period').value=6;update()}
function fill(id,all,items){
 const s=$(id),old=s.options.length?s.value:'*'
 s.replaceChildren(new Option(all,'*'),...items.map(([v,t])=>new Option(t,v)))
 if(items.some(([v])=>v===old))s.value=old
 s.title=s.selectedOptions[0].text
}
chrome.webview.addEventListener('message',({data:d})=>{
 if(d.group!==group)return
 fill('#model','Всички модели',d.models);fill('#project','Всички проекти',d.projects)
 $('#start').value=d.start;$('#end').value=d.end
 for(let field of document.querySelectorAll('.date input'))field.nextElementSibling.textContent=field.value.split('-').reverse().join('.')
 totals.forEach((e,i)=>{e.textContent=fmt(d.totals[i]);e.title=e.textContent;e.style.fontSize=e.textContent.length>9?'17px':''})
 $('#speed').textContent='Задачи  '+fmt(d.tasks)+'　·　Средна скорост  '+d.rate+' токена/сек.'
 tabs.forEach((b,i)=>b.setAttribute('aria-pressed',String(i===group)))
 $('th').textContent=['Модел','Проект','Ден','Седмица от','Месец','Час и модел'][group]
 const body=$('tbody'),bar=$('#bar');body.replaceChildren();bar.replaceChildren()
 const all=d.totals[0]
 d.items.forEach((r,i)=>{
   const color=colors[i%colors.length],tr=el('tr',body),name=el('td',tr),share=all?(r.total*100/all).toLocaleString('bg-BG',{maximumFractionDigits:1})+'%':'—'
   el('i',name).style.background=color;name.append(r.name);name.title=r.name
   for(const v of [r.count,r.input,r.output])el('td',tr,fmt(v))
   el('small',el('td',tr,fmt(r.total)),share);el('td',tr,r.rate)
   if(r.total&&d.items.length<=60){let part=el('div',bar);part.style.background=color;part.style.flex=r.total;part.title=r.name+' · '+share}
 })
 bar.style.display=bar.childElementCount?'flex':'none'
 $('.table').scrollTop=0;$('#error').textContent=d.error;$('#error').hidden=!d.error
})
update()
</script></html>
""";
}
