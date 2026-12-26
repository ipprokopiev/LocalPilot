using System.Diagnostics;
using System.Net.Http.Json;
using System.Text.Json.Nodes;

partial class Pilot
{
    Microsoft.Web.WebView2.WinForms.WebView2 chat = new() { Dock = DockStyle.Fill, DefaultBackgroundColor = Color.White };
    List<string> queued = new();
    bool ready, feedFailed;
    void Post(object message)
    {
        var json = System.Text.Json.JsonSerializer.Serialize(message);
        if (feedFailed) return; if (!ready) queued.Add(json); else chat.CoreWebView2.PostWebMessageAsJson(json);
    }
    readonly Dictionary<string, string> buildActions = new();
    static string? TurnExe(Turn turn)
    {
        if (turn.role != "assistant" || !turn.content.StartsWith("**Компилирах MyApp.exe**\n", StringComparison.Ordinal)) return null;
        var file = turn.content.Split('\n', 3)[1].Trim();
        if (!file.EndsWith(@"\MyApp.exe", StringComparison.OrdinalIgnoreCase)) return null;
        if (turn.BuiltExe != null) return turn.BuiltExe == file ? file : null;
        return turn.Plan != null && Path.GetDirectoryName(file) is { } dir && PilotProject(dir) ? file : null;
    }
    void SaveReply(string question, string result, string? exe = null)
    {
        Say("LocalPilot", result, exe: exe);
        history.Add(new("user", question)); history.Add(new("assistant", result, live?.Final, exe)); Persist();
    }
    readonly List<string> sentMessages = new();
    int recallIndex = -1, draftCaret;
    string draftText = "";
    bool recalling;
    void EndRecall() { recallIndex = -1; draftText = ""; }
    bool RecallMessage(KeyEventArgs e)
    {
        if (e.Modifiers != Keys.None || e.KeyCode is not (Keys.Up or Keys.Down) || input.SelectionLength != 0 || sentMessages.Count == 0) return false;
        bool up = e.KeyCode == Keys.Up;
        int caret = input.SelectionStart;
        if (recallIndex < 0)
        {
            if (!up || input.GetLineFromCharIndex(caret) > 0) return false;
            draftText = input.Text; draftCaret = caret; recallIndex = sentMessages.Count;
        }
        else if (caret != input.TextLength)
        {
            int row = input.GetLineFromCharIndex(caret);
            if (up ? row > 0 : row < input.GetLineFromCharIndex(input.TextLength)) return false;
        }
        e.SuppressKeyPress = true;
        recallIndex = Math.Max(0, recallIndex + (up ? -1 : 1));
        bool draft = recallIndex == sentMessages.Count;
        recalling = true;
        try
        {
            input.Text = draft ? draftText : sentMessages[recallIndex];
            input.Select(draft ? draftCaret : input.TextLength, 0);
            input.ScrollToCaret();
        }
        finally { recalling = false; }
        if (draft) EndRecall();
        return true;
    }
    void ResetFeed() { fileCheckpoint=null;if(filePane is {IsDisposed:false}){filePane.Dispose();Side(false);}ClearDocuments(); sentMessages.Clear(); EndRecall(); buildActions.Clear(); docActions.Clear(); log.Clear(); queued.Clear(); Post(new { kind = "clear" }); }
    async Task BuildFeed()
    {
        try
        {
            chat.CreationProperties = new() { UserDataFolder = Path.Combine(root, "ChatView") };
            await chat.EnsureCoreWebView2Async();
            if (IsDisposed) return;
            chat.ZoomFactor = 96.0 / DeviceDpi; var core = chat.CoreWebView2;
            core.Settings.AreHostObjectsAllowed = false; core.Settings.AreDevToolsEnabled = false;
            core.NewWindowRequested += (_, e) => e.Handled = true;
            core.NavigationStarting += (_, e) => { if (e.Uri != "about:blank" && !e.Uri.StartsWith("data:text/html")) e.Cancel = true; };
            core.WebMessageReceived += (_, e) =>
            {
                var payload = e.TryGetWebMessageAsString();
                if(e.Source=="about:blank"&&payload.Split(':',3) is ["canvasText",var lang,var body]&&body.Length<=200000){
                    BeginInvoke((Action)(()=>OpenCanvas(body,lang)));return;
                }
                if (e.Source == "about:blank" && payload.Split(':', 2) is ["canvasDoc" or "previewDoc" or "versionsDoc" or "openDoc" or "editDoc" or "showDoc", var docKey])
                {
                    BeginInvoke((Action)(() => DocumentAction(payload.Split(':')[0], docKey))); return;
                }
                if (e.Source == "about:blank" && payload.Split(':', 2) is ["runBuild" or "showBuild", var token] && buildActions.TryGetValue(token, out var file))
                {
                    BeginInvoke((Action)(() => { if (buildActions.ContainsKey(token)) OpenBuild(file, payload.StartsWith("runBuild:", StringComparison.Ordinal)); })); return;
                }
                if (e.Source == "about:blank" && resumePlanKey is string key && payload == "resumePlan:" + key)
                {
                    BeginInvoke((Action)(async () => await ResumeFromPlan(key))); return;
                }
                if (e.Source == "about:blank" && codePlan != null && payload == "viewCode:" + codePlan) { ToggleView(true); return; }
                if (payload.StartsWith("copy:", StringComparison.Ordinal) && e.Source == "about:blank")
                {
                    int separator = payload.IndexOf(':', 5);
                    if (separator <= 5 || !int.TryParse(payload[5..separator], out int id)) return;
                    var value = payload[(separator + 1)..].ReplaceLineEndings();
                    bool ok = false;
                    try { if (!string.IsNullOrWhiteSpace(value) && !value.Contains('\0')) { Clipboard.SetText(value); ok = true; } }
                    catch (System.Runtime.InteropServices.ExternalException) { }
                    Post(new { kind = "copyResult", id, ok }); return;
                }
                if (payload != "ready") return; ready = true; foreach (var m in queued) core.PostWebMessageAsJson(m); queued.Clear();
            };
            core.NavigateToString("""
<!doctype html><html lang="bg"><meta charset="utf-8">
<meta http-equiv="Content-Security-Policy" content="default-src 'none'; script-src 'unsafe-inline'; style-src 'unsafe-inline'; img-src data:">
<style>
*{box-sizing:border-box}body{margin:0;color:#192131;font:17px/1.62 "Segoe UI",sans-serif;overflow-wrap:anywhere;scrollbar-width:thin;scrollbar-color:#d6dbe2 transparent}
main{max-width:950px;padding:12px 12px 34px;margin:auto}
article{margin:0 0 28px;white-space:pre-wrap}article:last-child{margin-bottom:0}
.build-actions{display:flex;flex-wrap:wrap;gap:10px;margin-top:16px}
.build-actions button{display:inline-flex;align-items:center;justify-content:center;gap:8px;min-height:40px;padding:8px 15px;border:0;border-radius:11px;background:#edf3ff;color:#2154bd;font:600 14px "Segoe UI",sans-serif;cursor:pointer}
.build-actions button:last-child{background:#007c69;color:white}
.build-actions button:hover{filter:brightness(.94)}
.build-actions button:focus-visible{outline:3px solid #86afff;outline-offset:3px}
.build-actions button:active{transform:translateY(1px)}
article.build-step:has(+ article.build-step){margin-bottom:5px}
.build-step:has(.build-progress) section{font-weight:600}
.build-progress{display:block;color:#60718a;font-size:14px;line-height:1.55;font-variant-numeric:tabular-nums;margin-top:2px;white-space:normal}
.build-progress.waiting{color:#98500f}
.mine{display:flex;flex-direction:column;align-items:flex-end;gap:10px;margin-bottom:25px}
.mine section{padding:12px 19px;max-width:84%;background:#edf3ff;color:#183263;border-radius:22px 22px 6px 22px}
main img{width:100px;height:100px;object-fit:contain;border:1px solid #e1e4e9;border-radius:15px;cursor:zoom-in}
.taskplan img{display:block;width:auto;height:auto;max-width:100%;max-height:240px;margin:12px auto 0;border-radius:7px}
html:has(#viewer[open]){overflow:hidden}
#viewer{border:0;padding:0;margin:0;width:100vw;height:100vh;max-width:none;max-height:none;background:#151921ee;color:white}
#viewer::backdrop{background:transparent}
#viewer[open]{display:flex;flex-direction:column}
#viewer header{display:flex;align-items:center;gap:6px;padding:10px 12px;font:14px "Segoe UI",sans-serif}
#viewer header span{flex:1;overflow:hidden;text-overflow:ellipsis;white-space:nowrap;min-width:0}
#viewer button{background:#ffffff19;color:white;border:0;border-radius:10px;height:34px;min-width:34px;cursor:pointer;font:20px "Segoe UI",sans-serif}
#viewer button:hover{background:#ffffff35}
#viewer button:disabled{opacity:.4;cursor:default}
#viewer #fit{font-size:14px;min-width:66px}
#viewer #dismiss{margin-left:6px}
#viewport{display:flex;flex:1;min-height:0;overflow:auto;padding:12px;overscroll-behavior:contain}
#viewport img{margin:auto;flex:none;height:auto;cursor:zoom-in;box-shadow:0 6px 24px #0005}
details{color:#777e87;font-size:15px;margin-bottom:16px}summary{cursor:pointer;list-style:none;width:fit-content}
summary:after{content:" ›";font-size:20px;margin-left:5px}details[open] summary:after{content:" ⌄"}

.snippet{margin:14px 0 18px;border:1px solid #e1e6ed;border-radius:16px;background:#f7f9fc;overflow:hidden;white-space:normal}
.snippet header{display:flex;align-items:center;gap:8px;padding:5px 12px 5px 7px;background:#eef2f8;border-bottom:1px solid #e4e9f1;color:#4a586d;font:600 13px "Segoe UI";user-select:none}
.snippet button{display:grid;place-items:center;cursor:pointer;border:0;background:transparent;color:#344863;width:34px;height:34px;border-radius:9px}
.snippet button:hover{background:#dce7f8;color:#0058bf}
.snippet button:focus-visible{outline:2px solid #1467dc}
.snippet button:active{background:#c9dcf9}
.snippet button:disabled{opacity:.5;cursor:default}
.snippet button:before,.snippet button:after{grid-area:1/1;content:"";width:11px;height:13px;border:1.6px solid currentColor;border-radius:3px;transform:translate(-2px,-2px)}
.snippet button:before{clip-path:polygon(0 0,100% 0,100% 20%,24% 20%,24% 100%,0 100%)}
.snippet button:after{transform:translate(2px,2px)}
.snippet button.ok:before{display:none}
.snippet button.ok:after{width:7px;height:13px;border-width:0 2px 2px 0;border-radius:0;transform:translateY(-2px) rotate(45deg);color:#077854}
.snippet output{font-weight:500;color:#08765a;margin-left:auto}
.snippet pre{margin:0;padding:16px 19px;color:#152541;white-space:pre;overflow:auto;font:15px/1.6 Consolas,monospace;tab-size:4;user-select:text}
code{font:15px Consolas;background:#f1f3f6;padding:2px 5px;border-radius:5px}
strong{font-weight:650}.note{font-size:14px;color:#637189;margin-bottom:9px}
.taskplan{margin:12px 0 16px;padding:14px 17px;border-radius:17px;border:1px solid #dfe5f1;background:#fbfcff;font-size:14px;color:#27324b;line-height:1.45}
.taskplan summary:after,details.taskplan[open] summary:after{display:none}
.taskplan summary{width:100%;display:flex;align-items:center;gap:8px;cursor:pointer;font-size:15px;color:#20283b;font-weight:600;list-style:none}
.taskplan summary:before{content:'›';font-size:21px;color:#62718a;line-height:1}
.taskplan[open] summary:before{transform:rotate(90deg)}
.taskplan summary small{margin-left:auto;font-size:13px;font-weight:500;color:#586882}
.plan-head{display:flex;align-items:center;gap:8px 14px;flex-wrap:wrap;font-size:15px;font-weight:600}
.plan-head small{color:#586882;font-size:13px;font-weight:500}
.plan-actions{margin-left:auto;display:inline-flex;align-items:center;gap:8px}
.resume-plan{display:grid;place-items:center;width:36px;height:36px;border:none;border-radius:10px;background:#008c86;color:white;cursor:pointer;transition:background .15s}
.resume-plan:before{content:'';width:14px;height:16px;background:currentColor;clip-path:polygon(12% 2%,98% 50%,12% 98%)}
.resume-plan:hover{background:#007670}
.resume-plan:active{background:#005e5c}
.resume-plan:focus-visible{outline:2px solid #007670;outline-offset:3px}
.resume-plan:disabled{opacity:.5;cursor:default}
.view-plan{display:inline-flex;align-items:center;gap:10px;border:0;border-radius:9px;padding:8px 14px;background:#ece9ff;color:#503ab8;cursor:pointer;font:600 14px "Segoe UI",sans-serif}
.view-plan:hover{background:#ded9ff}
.view-plan:focus-visible{outline:2px solid #7054d8;outline-offset:2px}
.view-plan:after{content:'';width:7px;height:7px;border:solid currentColor;border-width:0 2px 2px 0;transform:translateY(-2px) rotate(45deg)}
.view-plan[aria-expanded=true]:after{transform:translateY(2px) rotate(225deg)}
.taskplan:has(.plan-steps[hidden]) .plan-bottom{border:0;padding-top:0}
.taskplan:has(.plan-steps[hidden]) .rail:last-of-type{margin-bottom:0}
.taskplan .rail{height:4px;background:#e8ebf3;margin:12px 0;border-radius:4px;overflow:hidden}
.rail div{height:100%;background:#7260df;transition:width .25s}
.taskplan .row{display:flex;align-items:baseline;gap:9px;padding:3px 0;overflow-wrap:anywhere}
.taskplan .goal{margin-left:24px;font-size:13px}
.taskplan i{display:inline-block;min-width:16px;text-align:center;font-style:normal;font-weight:600}
.taskplan .todo{color:#66728a}.taskplan .ok i{color:#108351}.taskplan .active{color:#5441c6;font-weight:600}
.taskplan .fail{color:#b33432}.taskplan .unknown,.taskplan .stop,.taskplan .skip{color:#925714}
.taskplan .plan-bottom{display:flex;align-items:flex-end;justify-content:space-between;flex-wrap:wrap;gap:8px 14px;margin-top:8px;border-top:1px solid #e3e7f0;padding-top:10px}
.taskplan .phase{color:#54617b;font-size:13px;flex:1 1 190px;overflow-wrap:anywhere;min-width:0}
.taskplan .view-code{display:inline-flex;align-items:center;justify-content:center;gap:9px;min-height:40px;padding:0 15px;margin-left:auto;border:0;border-radius:8px;background:#007a67;color:white;font:600 15px "Segoe UI",sans-serif;cursor:pointer;white-space:nowrap}
.view-code:before{content:'</>';font:600 16px Consolas,monospace;letter-spacing:-1px}
.taskplan .view-code:hover{background:#006454}
.taskplan .view-code:focus-visible{outline:2px solid #007a67;outline-offset:3px}
.reply-tools{display:flex;align-items:center;gap:8px;margin-top:8px;color:#66758a;font-size:13px}
.reply-tools button{border:0;background:transparent;color:inherit;padding:5px 8px;cursor:pointer;display:flex;gap:7px;align-items:center;font:inherit;border-radius:9px}
.reply-tools button:hover,.reply-tools button:focus-visible{background:#edf3ff;color:#2263e2}
.reply-tools button:before{content:"";width:10px;height:12px;border:1.5px solid currentColor;border-radius:3px;box-shadow:-3px -3px 0 -1px white,-3px -3px 0 0 currentColor;margin:3px 0 0 3px}
.snippet button.toCanvas,.reply-tools button.toCanvas{display:flex;width:auto;height:30px;padding:0 10px;background:#eeedff;color:#5744bb;font:600 13px "Segoe UI";align-items:center;gap:6px;border-radius:8px}
.snippet button.toCanvas:before,.reply-tools button.toCanvas:before{content:"";width:11px;height:11px;border:1.5px solid currentColor;border-radius:3px;box-shadow:inset 4px 0 #b9b1f8;transform:none;margin:0;clip-path:none}
.snippet button.toCanvas:after{display:none}
.toCanvas:hover{filter:brightness(.96)}
.reply-tools output{color:#087564}
@media(max-width:500px){body{font-size:16px}main{padding:10px 6px 22px}.mine section{max-width:94%}.taskplan{padding:11px}}
</style><main></main>
<dialog id="viewer" aria-label="Преглед на снимка">
<header><span></span><button id="minus" title="Намали">−</button><button id="fit" title="Побери в прозореца"></button><button id="plus" title="Увеличи">+</button><button id="dismiss" title="Затвори (Esc)" autofocus>×</button></header>
<div id="viewport"><img draggable="false" alt=""></div>
</dialog><script>
const viewer=document.querySelector('#viewer'),viewport=viewer.querySelector('#viewport'),photoView=viewport.querySelector('img');
const minus=viewer.querySelector('#minus'),plus=viewer.querySelector('#plus'),fit=viewer.querySelector('#fit');
let zoomLevel=1;
function zoomTo(value){
 if(!viewer.open||!photoView.naturalWidth)return;
 const scale=Math.min((viewport.clientWidth-24)/photoView.naturalWidth,(viewport.clientHeight-24)/photoView.naturalHeight);
 zoomLevel=Math.min(6,Math.max(.5,value));
 photoView.style.width=Math.max(1,Math.floor(photoView.naturalWidth*scale*zoomLevel))+'px';
 fit.textContent=Math.round(100*scale*zoomLevel)+'%';
 minus.disabled=zoomLevel<=.5;plus.disabled=zoomLevel>=6;
 photoView.style.cursor=zoomLevel>1?'zoom-out':'zoom-in';
 viewport.scrollLeft=(viewport.scrollWidth-viewport.clientWidth)/2;
 viewport.scrollTop=(viewport.scrollHeight-viewport.clientHeight)/2;
}
function previewable(pic){
 pic.tabIndex=0;pic.setAttribute('role','button');pic.title='Уголеми снимката';
 pic.onclick=()=>{
   viewer.querySelector('span').textContent=photoView.alt=pic.alt;
   photoView.onload=()=>zoomTo(1);
   photoView.src=pic.src;viewer.showModal();
   if(photoView.complete)zoomTo(1);
 };
 pic.onkeydown=e=>{if(e.key==='Enter'||e.key===' '){e.preventDefault();pic.click()}};
}
plus.onclick=()=>zoomTo(zoomLevel*1.35);
minus.onclick=()=>zoomTo(zoomLevel/1.35);
fit.onclick=()=>zoomTo(1);
photoView.onclick=()=>zoomTo(zoomLevel>1?1:2);
viewport.onclick=e=>{if(e.target===viewport)viewer.close()};
viewer.querySelector('#dismiss').onclick=()=>viewer.close();
viewer.onclose=()=>{photoView.removeAttribute('src');photoView.style.width=''};
window.addEventListener('resize',()=>zoomTo(zoomLevel));
const feed=document.querySelector('main');
let last,raw='',buildProgress=null;
function node(tag,parent,txt,cls){let a=document.createElement(tag);if(cls)a.className=cls;if(txt)a.textContent=txt;parent.append(a);return a}

let serial=0;
const command=/^(?:ollama|dotnet|winget|pip3?|python3?|py|npm|npx|node|yarn|pnpm|git|docker|curl|wget|ssh|powershell|pwsh|cmd|bash|sudo|apt|brew|cargo|java|javac|go|mkdir|cd|choco|conda|Get-ChildItem|Set-Location|Install-Module|Invoke-WebRequest)(?:\.exe)?\s+\S/i;
function canvasLink(bar,text,lang){
 if(!text.trim()||text.length>200000)return;
 const b=node('button',bar,'Canvas','toCanvas');b.title='Редактирай в Canvas';
 b.onclick=()=>window.chrome.webview.postMessage("canvasText:"+String(lang||"txt").replace(/[^a-z0-9+#]/ig,"").slice(0,20)+":"+text);
}
function copyReply(section,text){
 if(!section||!text.trim()||section.parentElement.querySelector('.reply-tools'))return;
 const bar=node('div',section.parentElement,null,'reply-tools');
 const button=node('button',bar,'Копирай отговора');
 if(!section.parentElement.querySelector('.build-actions'))canvasLink(bar,text,'md');
 node('output',bar);
 button.onclick=()=>{
  button.dataset.copy=String(++serial);
  window.chrome.webview.postMessage("copy:"+serial+":"+text);
 };
}
function snippet(parent,lang,source,open=false){
 const box=node('div',parent,null,'snippet');
 const bar=node('header',box);
 const btn=node('button',bar);
 btn.title='Копирай';btn.setAttribute('aria-label','Копирай кода');btn.disabled=open||!source.trim();
 node('span',bar,lang||'Код');
 const result=node('output',bar,open?'Пише се…':'');
 if(!open)canvasLink(bar,source,lang);
 const pre=node('pre',box,source);
 btn.onclick=()=>{
  btn.dataset.copy=String(++serial);
  window.chrome.webview.postMessage("copy:"+serial+":"+pre.textContent);
 };
 return box;
}
function inline(el,text){
 text=text.replace(/^#{1,5} (.+)$/gm,'**$1**');
 for(const part of text.split(/(\*\*[^*\n]+\*\*|\x60[^\x60\n]+\x60)/g)){
 if(part.startsWith("**")&&part.endsWith("**")&&part.length>4)node("strong",el,part.slice(2,-2));
 else if(part.startsWith("\x60")&&part.endsWith("\x60")&&part.length>2)node("code",el,part.slice(1,-1));
 else el.append(document.createTextNode(part));
 }
}
function format(el,text,streaming=false){
 const lines=text.replace(/\r\n?/g,"\n").split("\n");
 const fragment=document.createDocumentFragment();
 const previous=[...el.querySelectorAll(".snippet")];let count=0;
 function add(lang,src,open){
  let box=previous[count++];
  if(box&&box.querySelector('pre').textContent===src&&box.querySelector('span').textContent===(lang||'Код')&&!box.querySelector('button').disabled&&!open)fragment.append(box);
  else snippet(fragment,lang,src,open);
 }
 let plain=[];
 function flush(){if(plain.length)inline(fragment,plain.join('\n'));plain=[];}
 for(let i=0;i<lines.length;i++){
  const line=lines[i], fence=line.match(/^([ \t]*)(\x60{3,}|~{3,})[ \t]*([^ \t\x60~]*)[^\x60~]*$/);
  if(fence){
   flush();let body=[];
   while(++i<lines.length&&!lines[i].trim().startsWith(fence[2])){
    const v=lines[i];body.push(v.startsWith(fence[1])?v.slice(fence[1].length):v);
   }
   if(body.length||i<lines.length)add(fence[3],body.join('\n'),streaming&&i===lines.length);
   continue;
  }
  const clean=line.trim().replace(/^\x60([^\x60]+)\x60$/,'$1').replace(/^(?:\$ |PS [^>]+> |[A-Z]:\\[^>]*> ?)/i,'');
  if(command.test(clean)&&!clean.includes('\x60')&&(!streaming||i<lines.length-1)){
    flush();add("Команда",clean,false);
  }else plain.push(line);
 }
 flush();el.replaceChildren(fragment);
}
function down(){window.scrollTo(0,document.documentElement.scrollHeight)}
window.chrome.webview.addEventListener("message",e=>{
 const m=e.data;
 if(m.kind==="copyResult"){
  const b=feed.querySelector('button[data-copy="'+m.id+'"]');
  if(!b)return;
  const notice=b.parentElement.querySelector("output");
  b.classList.toggle("ok",m.ok);
  notice.textContent=m.ok?"Копирано":"Опитай отново";
  notice.style.color=m.ok?"":"#bb3724";
  setTimeout(()=>{if(b.dataset.copy===String(m.id)){notice.textContent="";b.classList.remove("ok");}},2000);
  return;
 }
 const follow=document.documentElement.scrollHeight-innerHeight-scrollY<75;
 if(m.kind==="clear"){if(viewer.open)viewer.close();feed.replaceChildren();last=null;buildProgress=null;return}
 if(m.kind==="visual"){
   const card=node('details',feed,null,'taskplan');card.open=!!m.expanded;
   node('summary',card,m.label);
   const img=node('img',card);img.alt=m.label;img.src='data:image/png;base64,'+m.image;
   previewable(img);if(m.expanded&&follow)img.onload=down;
   return;
 }
 if(m.kind==="resumePlan"){
   const target=m.key&&document.getElementById(m.key)?.querySelector('.plan-actions');
   feed.querySelectorAll('.resume-plan').forEach(b=>{if(b.parentNode!==target)b.remove()});
   if(!target)return;
   const play=target.querySelector('.resume-plan')||node('button',target,null,'resume-plan');
   play.title='Продължи задачата';
   play.setAttribute('aria-label',play.title);
   play.disabled=m.busy;
   play.onclick=()=>window.chrome.webview.postMessage('resumePlan:'+m.key);
   return;
 }
 if(m.kind==="clearCode"){
   feed.querySelectorAll('.view-code').forEach(b=>{const footer=b.parentNode;b.remove();if(!footer.children.length)footer.remove()});
   return;
 }
 if(m.kind==="plan"){
   let a=document.getElementById(m.key),p=m.plan,rows=p.Rows;
   if(!a){
     a=node('div',feed,null,'taskplan');a.id=m.key;
     const title=node('div',a,null,'plan-head');
     node('span',title);node('small',title);
     const actions=node('div',title,null,'plan-actions');
     const toggle=node('button',actions,'Виж плана','view-plan');
     node('div',node('div',a,null,'rail'));
     const steps=node('div',a,null,'plan-steps');
     steps.id='steps-'+m.key;steps.hidden=true;
     toggle.setAttribute('aria-controls',steps.id);
     toggle.setAttribute('aria-expanded','false');
     toggle.onclick=()=>{
       steps.hidden=!steps.hidden;
       toggle.textContent=steps.hidden?'Виж плана':'Скрий плана';
       toggle.setAttribute('aria-expanded',String(!steps.hidden));
     };
   }
   const steps=a.querySelector('.plan-steps');
   steps.replaceChildren();
   a.querySelector('.plan-bottom')?.remove();
   const n=rows.filter(r=>r.State==='ok').length;
   a.querySelector('.plan-head span').textContent='План · '+p.Caption;
   a.querySelector('.plan-head small').textContent=n+' от '+rows.length+' готови';
   a.querySelector('.rail div').style.width=(100*n/Math.max(1,rows.length))+'%';
   const marks={ok:'✓',todo:'○',active:'●',fail:'×',stop:'■',skip:'–',unknown:'?'};
   for(const r of rows){
      const row=node('div',steps,null,'row '+r.State+(r.Id.startsWith('g')?' goal':''));
      node('i',row,marks[r.State]);node('span',row,r.Label);
   }
   const footer=(!m.done||m.code)?node('div',a,null,'plan-bottom'):null;
   if(!m.done){const phase=node('div',footer,p.Detail,'phase');buildProgress=node('small',phase,'','build-progress')}
   else buildProgress=null;
   if(m.code){
     const button=node('button',footer,'Виж кода','view-code');
     button.onclick=()=>window.chrome.webview.postMessage('viewCode:'+m.key);
   }
 }
 else if(m.kind==="buildProgress"){
  if(!buildProgress)return;
  if(buildProgress.textContent!==m.text)buildProgress.textContent=m.text;
  buildProgress.classList.toggle("waiting",m.waiting);
  if(m.done)buildProgress=null;
 }
 else if(m.kind==="chunk"){if(!last)return;raw+=m.text;if(raw.includes("\x60\x60\x60")||raw.includes("~~~")||m.text.includes("\n"))format(last,raw,true);else last.append(document.createTextNode(m.text));}
 else if(m.kind==="end"){if(last){format(last,raw);copyReply(last,raw)}}
 else{
 const a=node("article",feed,null,m.mine?"mine":m.step?"build-step":"");
 if(m.img){const pic=node("img",a);pic.alt="Прикачена снимка";pic.onload=down;pic.src="data:image/png;base64,"+m.img;previewable(pic)}
 if(m.time){let det=node('details',a);node('summary',det,m.time);node('div',det,m.who)}
 if(m.note)node("div",a,m.who,"note");
 last=node("section",a);raw=m.text;
 if(m.mine)last.textContent=raw;else format(last,raw);
 if(m.docToken){
  const actions=node("div",a,null,"build-actions");
  for(const [cmd,label] of [...(m.editable?[["canvasDoc","Canvas"]]:[]),["previewDoc","Преглед"],["versionsDoc","Версии"],["showDoc","Покажи в папката"],["editDoc","Редактирай"],["openDoc","Отвори"]]){
   const b=node("button",actions,label);b.type="button";
   b.onclick=()=>window.chrome.webview.postMessage(cmd+":"+m.docToken);
  }
 }
 if(m.buildToken){
  const actions=node("div",a,null,"build-actions");
  for(const [cmd,label,path] of [
   ["showBuild","Покажи в папката","M3 19V5h6l3 3h9v11H3Z M3 11h18"],
   ["runBuild","Стартирай","M7 4v16l13-8Z"]]){
   const b=node("button",actions);b.type="button";
   const ns="http://www.w3.org/2000/svg",icon=document.createElementNS(ns,"svg"),p=document.createElementNS(ns,"path");
   icon.setAttribute("viewBox","0 0 24 24");icon.setAttribute("width","18");icon.setAttribute("height","18");icon.setAttribute("aria-hidden","true");
   p.setAttribute("d",path);p.setAttribute("stroke","currentColor");p.setAttribute("stroke-linejoin","round");p.setAttribute("stroke-width","1.8");
   p.setAttribute("fill",cmd==="runBuild"?"currentColor":"none");icon.append(p);b.append(icon,label);
   b.onclick=()=>window.chrome.webview.postMessage(cmd+":"+m.buildToken);
  }
 }
 if(!m.mine&&!m.step&&!m.build&&raw.length>0&&(!m.note||m.time||raw.length>=80))copyReply(last,raw);
 if(m.build){
  buildProgress?.remove();
  buildProgress=node("small",a,"","build-progress");
 }
 }
 if(follow||m.mine)down();
});
window.chrome.webview.postMessage("ready");
</script></html>
""");
        }
        catch (Exception e) { if (!IsDisposed) { feedFailed = true; chat.Visible = false; log.Visible = !welcome.Visible; status.Text = e.Message; } }
    }
    void Say(string who, string msg, string? img = null, string? time = null, bool step = false, string? exe = null, string? document = null)
    {
        welcome.Visible = false; chat.Visible = !monitorPane.Visible && !feedFailed; log.Visible = !monitorPane.Visible && feedFailed;
        bool mine = who == "ТИ" || who.StartsWith("ТЪРСЕНЕ В ", StringComparison.Ordinal);
        if (mine && !string.IsNullOrWhiteSpace(msg)) { EndRecall(); sentMessages.Add(msg); }
        string? buildToken = null;
        if (exe != null && !mine) { buildToken = Guid.NewGuid().ToString("N"); buildActions.Add(buildToken, exe); }
        string? docToken = null;
        if (document != null && !mine && WrittenFile(document)) { docToken = Guid.NewGuid().ToString("N"); docActions.Add(docToken, document); }
        Post(new { kind = "line", docToken, editable=document!=null&&CanvasInput(document), buildToken, who, text = msg, mine, img, time, step, build = step && building, note = !mine && time == null && who != "LocalPilot" && who != "LOCALPILOT" });
        log.AppendText(who + "\n" + msg + "\n\n");
    }
}
