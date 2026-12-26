partial class Pilot {
    const string CanvasHtml="""
<!doctype html><html lang="bg"><meta charset="utf-8">
<meta http-equiv="Content-Security-Policy" content="default-src 'none'; script-src 'unsafe-inline'; style-src 'unsafe-inline'; img-src data:; frame-src about:; form-action 'none'; base-uri 'none'">
<style>
*{box-sizing:border-box}body{margin:0;height:100dvh;display:flex;flex-direction:column;font:14px 'Segoe UI',sans-serif;color:#202538;background:#f6f7fa;--violet:#5d48d9;--line:#e4e6ed}
button,select,input,textarea{font:inherit;color:inherit;background:transparent;border:0;min-width:0}button,select{cursor:pointer;padding:7px 10px;border-radius:9px;font-weight:600;white-space:nowrap}button:hover,select:hover{background:#eeeff6}button:active{transform:scale(.97)}button:disabled,select:disabled{opacity:.42;pointer-events:none}button:focus-visible,select:focus-visible{outline:2px solid #8e7af5}input,textarea{outline:0}
header,nav,footer,.row{display:flex;align-items:center;gap:6px;min-width:0}
header,nav{background:white;padding:10px 14px}header{border-bottom:1px solid #f1f2f6}
#mark{width:32px;height:32px;color:#fff;flex:none;border-radius:10px;background:linear-gradient(140deg,#8d7aff,#5038c9);padding:6px}
#title{flex:1;font-size:16px;font-weight:600;width:80px;padding:5px;border-radius:6px}#title:focus{background:#f4f3fc}
#save,#apply,#ask{background:var(--violet);color:white}#save:hover,#apply:hover,#ask:hover{background:#4834bd}
nav{gap:4px;padding-block:7px;flex-wrap:wrap;border-bottom:1px solid var(--line);font-size:13px}
#tabs{display:flex;padding:3px;background:#eff0f5;border-radius:11px}#tabs button{padding:5px 9px;color:#686e82}#tabs .on{background:white;color:#232638;box-shadow:0 1px 3px #1e234322}
.icon{padding:4px 8px;font-size:19px;font-weight:400;line-height:24px}#format{max-width:95px;color:#4f42ac;background:#f0eefe}
.spacer{flex:1}main{min-height:80px;flex:1;display:flex;position:relative;margin:14px 14px 0;background:white;overflow:hidden;border:1px solid var(--line);border-radius:16px;box-shadow:0 3px 14px #2c375406}
#editor,#preview{width:100%;height:100%;padding:clamp(20px,5vw,58px);resize:none;line-height:1.75;font-size:17px;overflow:auto;tab-size:4;overflow-wrap:anywhere;white-space:pre-wrap}
#editor.code{background:#1b2130;color:#e5e9f4;font:15px/1.65 Consolas,monospace;padding:24px;white-space:pre;caret-color:#c5baff}
#editor::selection{background:#b4a1ff60}#preview h1,#preview h2,#preview h3{line-height:1.25;margin:1em 0 .4em}#preview>:first-child{margin-top:0}#preview code,#preview pre{border-radius:7px;background:#eeedf8;padding:3px 6px}#preview pre{white-space:pre-wrap;padding:16px}#preview iframe{width:100%;height:100%;border:0}#preview.html{padding:0}
#review{flex:1;overflow:auto;padding:20px}#review label{font-weight:600;display:block;padding:6px 0}#review pre{padding:16px;white-space:pre-wrap;overflow-wrap:anywhere;margin:3px 0 15px;border-radius:11px;background:#fff0ee;color:#843931;font:15px/1.6 'Segoe UI'}#review pre#after{background:#e8f8ef;color:#075c42}
#review .row{position:sticky;bottom:0;background:white;padding:8px 0}
footer{padding:7px 20px;font-size:12px;color:#68718a;justify-content:space-between}#count{white-space:nowrap}
aside{background:white;border:1px solid var(--line);box-shadow:0 4px 16px #22244a08;border-radius:17px;margin:0 14px 14px;padding:9px}
aside:focus-within{border-color:#b4a6f7;box-shadow:0 0 0 3px #6f52e80b}aside .row{flex-wrap:wrap}
#instruction{flex:1;padding:9px;font-size:15px}#scope{font-size:12px;color:#5a46be;font-weight:600;padding:4px}
.quick{border:1px solid #e7e7ef;padding:4px 9px;font-weight:500;font-size:12px;color:#484c62;border-radius:18px}
#status{font-size:13px;overflow:auto;max-height:68px;padding:8px 16px;color:#5848aa;background:#eeecfe}#status.error{background:#fff0ea;color:#983b21}
#drawer{position:absolute;z-index:5;right:10px;top:51px;max-height:70vh;width:min(330px,94%);padding:7px;overflow:auto;background:white;border-radius:14px;box-shadow:0 10px 48px #18264a24;border:1px solid var(--line)}
#drawer button{display:block;width:100%;text-align:left;text-overflow:ellipsis;overflow:hidden;padding:10px}#drawer hr{border:0;border-bottom:1px solid var(--line)}#drawer .danger{color:#bb3333}
[hidden]{display:none!important}
@media(max-width:480px){nav,header{padding-inline:7px;gap:2px}main{margin:8px 7px 0}aside{margin:0 7px 7px}footer{padding:6px 10px}#mark{width:27px;height:27px}#save{padding:7px}#format{width:66px}.icon{padding:4px 6px}#tabs button{padding-inline:6px}}
@media(prefers-reduced-motion:no-preference){button{transition:background .12s,transform .12s}#drawer,#review{animation:appear .14s ease-out}@keyframes appear{from{opacity:0;transform:translateY(-3px)}}}
</style>
<header><svg id="mark" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.8" stroke-linejoin="round"><path d="M4 5h8M4 10h5M4 15h2M7 21l4-1L22 9l-4-4L7 16zM16 7l4 4"/></svg>
<input id="title" placeholder="Без заглавие" maxlength="80" aria-label="Заглавие">
<button id="menu" class="icon" title="Чернови, импорт и експорт">•••</button>
<button id="save" title="Запази копие · Ctrl+S">Запази</button><button class="icon" id="close" title="Затвори Canvas">×</button></header>
<div id="drawer" hidden></div>
<nav><div id="tabs"><button class="on" id="edit">Редактор</button><button id="look">Преглед</button></div>
<div id="tools"><button id="bold" class="icon" title="Получер · Ctrl+B"><b>B</b></button><button id="italic" class="icon" title="Курсив · Ctrl+I"><i>I</i></button><button id="heading" class="icon" title="Заглавие">H2</button><button id="list" class="icon" title="Списък">☷</button></div>
<div class="spacer"></div><button id="undo" class="icon" title="Отмени · Ctrl+Z">↶</button><button id="redo" class="icon" title="Повтори · Ctrl+Y">↷</button>
<select id="format" aria-label="Формат"></select></nav>
<div id="status" role="status" hidden></div>
<main><textarea id="editor" maxlength="200000" placeholder="Започни да пишеш или опиши задачата на AI долу…" aria-label="Съдържание"></textarea>
<div id="preview" hidden></div><div id="review" hidden><label>Оригинал</label><pre id="before"></pre><label>Предложение на AI</label><pre id="after"></pre><div class="row"><div class="spacer"></div><button id="reject">Отхвърли</button><button id="apply">Приеми промяната</button></div></div></main>
<footer><span id="state">Canvas</span><span id="count"></span></footer>
<aside><div class="row" id="actions"><span id="scope"></span></div><div class="row"><input id="instruction" maxlength="3000" aria-label="Указание за AI" placeholder="Опиши промяната…"><button id="ask">✦  Промени</button></div></aside>
<script>
const $=id=>document.getElementById(id), ed=$('editor'),fmt=$('format'),box=$('instruction'),pane=$('preview'),bridge=window.chrome.webview;
const send=(op,extra={})=>bridge.postMessage({op,...extra});
let draft,all=[],persist=false,mode='edit',busy='',offer=null,stack=[],index=0,stamp=0;
function note(message='',error=false){$('status').textContent=message;$('status').hidden=!message;$('status').className=error?'error':''}
function update(){send('update',{text:ed.value,title:$('title').value,ext:fmt.value});$('state').textContent=persist?'Записвам черновата…':'Само в сесията'}
function state(){return {text:ed.value,a:ed.selectionStart,b:ed.selectionEnd}}
function push(group=false){
 const now=Date.now();
 if(group&&now-stamp<600&&index===stack.length-1&&index>0)stack[index]=state();
 else{stack.splice(++index);stack.push(state());if(stack.length>50){stack.shift();index--}}
 stamp=group?now:0;update();refresh()
}
function restore(i){
 if(!stack[i]||busy||offer)return;
 stamp=0;index=i;const s=stack[i];ed.value=s.text;show('edit');ed.focus();ed.setSelectionRange(s.a,s.b);update();refresh()
}
function formatText(left,right){
 if(busy||offer||mode!=='edit'||fmt.value!=='.md')return;
 let a=ed.selectionStart,b=ed.selectionEnd;
 if(!right)a=ed.value.lastIndexOf('\n',a-1)+1;
 const part=ed.value.slice(a,b);
 const value=right?left+(part||'текст')+right:part.split('\n').map(line=>left+line).join('\n');
 if(ed.value.length+value.length-(b-a)>200000)return note('Текстът е твърде дълъг.');
 stack[index]=state();ed.setRangeText(value,a,b,'select');ed.focus();ed.setSelectionRange(a+left.length,a+value.length-(right||'').length);push()
}
$('bold').onclick=()=>formatText('**','**');$('italic').onclick=()=>formatText('*','*');
$('heading').onclick=()=>formatText('## ');$('list').onclick=()=>formatText('- ');
function refresh(){
 $('tools').hidden=mode!=='edit'||fmt.value!=='.md'||!!busy||!!offer;
 const n=ed.selectionEnd-ed.selectionStart;
 $('count').textContent=(ed.value.trim().match(/\S+/g)||[]).length+' думи · '+ed.value.length+' знака';
 $('scope').textContent=n?'✦ Избрани · '+n:ed.value?'✦ Целият текст':'✦ Нов текст';
 $('ask').textContent=busy==='ask'?'Спри':ed.value?'Промени':'Създай';
 for(const id of ['menu','save','title','format','edit','look','instruction'])$(id).disabled=!!busy||!!offer;
 $('ask').disabled=(!!busy&&busy!=='ask')||!!offer;
 $('undo').disabled=!!busy||!!offer||index===0;$('redo').disabled=!!busy||!!offer||index>=stack.length-1;
 ed.readOnly=!!busy||!!offer;ed.className=['.md','.txt','.log'].includes(fmt.value)?'':'code';ed.spellcheck=!ed.className;
 for(const b of document.querySelectorAll('.quick'))b.disabled=!!busy||!!offer;
}
function quick(){
 for(const b of document.querySelectorAll('.quick'))b.remove();
 for(const label of ed.className?['Поправи грешките','Оптимизирай','Добави коментари']:['Съкрати','Подобри стила','Правопис']){
  const b=document.createElement('button');b.textContent=label;b.className='quick';b.onclick=()=>{box.value=label;runAI()};$('actions').append(b)
 }
}
function render(){
 pane.replaceChildren();pane.className='';
 if(fmt.value==='.html'){const frame=document.createElement('iframe');frame.setAttribute('sandbox','');frame.srcdoc=ed.value;pane.className='html';pane.append(frame);return}
 if(fmt.value!=='.md'){const p=document.createElement(ed.className?'pre':'div');p.textContent=ed.value;pane.append(p);return}
 let code=null;
 for(const line of ed.value.split('\n')){
  if(line.startsWith('\x60\x60\x60')){if(code)code=null;else{code=document.createElement('pre');pane.append(code)}continue}
  if(code){code.append(line+'\n');continue}
  const head=line.match(/^(#{1,3})\s+/);
  const el=document.createElement(head?'h'+head[1].length:'div');
  const body=head?line.slice(head[0].length):line.replace(/^[-*] /,'• ');
  if(!body)el.append(document.createElement('br'));
  for(const s of body.split(/(\*\*[^*]+\*\*|\*[^*]+\*|\x60[^\x60]+\x60)/g)){
   let k=s.startsWith('**')&&s.endsWith('**')?2:s.startsWith('*')&&s.endsWith('*')&&s.length>2?1:s.startsWith('\x60')&&s.endsWith('\x60')?1:0;
   if(k){let tag=document.createElement(k===2?'strong':s.startsWith('*')?'em':'code');tag.textContent=s.slice(k,-k);el.append(tag)}else el.append(s)
  }
  pane.append(el)
 }
}
function show(next){
 mode=next;ed.hidden=mode!=='edit';pane.hidden=mode!=='look';$('review').hidden=mode!=='review';
 for(const id of ['edit','look'])$(id).classList.toggle('on',id===mode);
 if(next==='look')render();else pane.replaceChildren();
 refresh()
}
function start(op,extra){if(busy||offer)return;busy=op;refresh();note(op==='ask'?'AI подготвя предложение…':'Обработвам…');send(op,extra)}
function runAI(){
 if(busy==='ask'){send('stop');return}
 if(!box.value.trim()){box.focus();note('Опиши какво да създам или променя.');return}
 let start=ed.selectionStart,end=ed.selectionEnd;
 if(start===end){start=0;end=ed.value.length}
 startJob(start,end)
}
function startJob(startAt,endAt){start('ask',{instruction:box.value,start:startAt,end:endAt})}
function decide(ok){
 if(!offer)return;
 const {start,end,proposal}=offer;offer=null;show('edit');ed.focus();
 if(ok){stack[index]=state();ed.setRangeText(proposal,start,end,'select');push();box.value='';note('Промяната е приета. Ctrl+Z я отменя.')}
 else{ed.setSelectionRange(start,end);note('Промяната е отхвърлена.')}
 refresh()
}
function menu(){
 const d=$('drawer');d.hidden=!d.hidden;if(d.hidden)return;d.replaceChildren();
 function item(label,fn,cls=''){let b=document.createElement('button');b.className=cls;b.textContent=label;b.onclick=()=>{d.hidden=true;fn()};d.append(b)}
 item('＋  Нова чернова',()=>send('new'));item('Отвори файл…',()=>start('import'));
 item('Експорт на текста в Word',()=>start('save',{target:'.docx'}));item('Експорт на текста в PDF',()=>start('save',{target:'.pdf'}));
 if(draft.Origin)item('Преглед и версии',()=>send('versions'));
 d.append(document.createElement('hr'));
 for(const t of all)if(t.Id!==draft.Id)item((t.Title||'Без заглавие')+t.Ext,()=>send('switch',{id:t.Id}));
 item('Изтрий черновата',()=>send('remove'),'danger')
}
document.addEventListener('click',e=>{if(!e.target.closest('#menu,#drawer'))$('drawer').hidden=true});
$('menu').onclick=menu;$('close').onclick=()=>send('close');$('save').onclick=()=>start('save',{target:fmt.value});
$('ask').onclick=runAI;$('apply').onclick=()=>decide(true);$('reject').onclick=()=>decide(false);
$('edit').onclick=()=>show('edit');$('look').onclick=()=>show('look');$('undo').onclick=()=>restore(index-1);$('redo').onclick=()=>restore(index+1);
ed.oninput=()=>{note();push(true)};ed.onselect=refresh;ed.onkeyup=refresh;ed.onmouseup=refresh;
fmt.onchange=()=>{update();show(mode);quick()};$('title').oninput=update;
document.addEventListener('keydown',e=>{
 if(e.key==='Escape'){$('drawer').hidden=true;if(offer)decide(false);else if(busy==='ask')send('stop')}
 if(e.ctrlKey&&e.key.toLowerCase()==='s'){e.preventDefault();$('save').click()}
 if(e.target===box&&e.key==='Enter'){e.preventDefault();runAI()}
 if(e.target!==ed||busy||offer)return;
 if(e.ctrlKey&&fmt.value==='.md'&&['KeyB','KeyI'].includes(e.code)){e.preventDefault();$(e.code==='KeyB'?'bold':'italic').click()}
 if(e.ctrlKey&&['z','y'].includes(e.key.toLowerCase())){e.preventDefault();restore(index+(e.shiftKey||e.key.toLowerCase()==='y'?1:-1))}
 if(e.key==='Tab'&&!e.shiftKey&&ed.className){e.preventDefault();ed.setRangeText('    ',ed.selectionStart,ed.selectionEnd,'end');push()}
});
bridge.addEventListener('message',({data:m})=>{
 if(m.kind==='stored'){$('state').textContent='Чернова на този компютър';return}
 if(m.kind==='focus'){if(m.instruction)box.value=m.instruction;box.focus();return}
 busy='';note();
 if(m.kind==='load'){
  draft=m.draft;all=m.drafts;persist=m.persist;offer=null;index=stamp=0;
  $('title').value=draft.Title;ed.value=draft.Text;stack=[state()];box.value='';
  fmt.replaceChildren(...m.formats.map(f=>new Option(f.toUpperCase(),'.'+f)));fmt.value=draft.Ext;
  $('state').textContent=persist?'Canvas · локална чернова':'Само в сесията';
  note(m.note);show('edit');quick();ed.focus();
 }else if(m.kind==='proposal'){
  offer=m;$('before').textContent=ed.value.slice(m.start,m.end)||'Празен документ';$('after').textContent=m.proposal;show('review')
 }else if(m.kind==='saved'){
  if(m.file)draft.Origin=true;note(m.file?'Запазено • '+m.file:'Записът е отказан.')
 }else if(m.kind==='error')note(m.message,true);
 refresh()
});
send('ready');
</script></html>
""";
}
