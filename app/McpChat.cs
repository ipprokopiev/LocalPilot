using System.Text.Json;
using System.Text.RegularExpressions;

partial class Pilot {
    bool ConfirmServer(McpHost s,Form owner){
        if(!s.Enabled)throw BadChange("Сървърът е изключен. Включи го от /mcp.");
        CheckMcpHost(s);
        using var dialog=DialogView(Notice.Access,s.Stdio?"Да стартирам ли MCP сървъра?":"Да се свържа ли с MCP сървъра?",
            s.Stdio?"Програмата ще работи с твоите права. Стартирай само доверени програми. Ще поискам списъка с инструменти.":"Ще поискам списъка с инструменти. Няма да изпращам чатове или прикачени файлове.",
            s.Stdio?"Стартирай":"Свържи",s.Name,s.Target);
        return dialog.ShowDialog(owner)==DialogResult.OK;
    }
    static string McpCatalog(string host,IList<ModelContextProtocol.Client.McpClientTool> tools){
        if(tools.Count==0)return "Сървърът няма инструменти.";
        var lines=tools.Select(t=>t.Name+" · "+Clip(t.Description??"",240)+"\n"+Clip(t.JsonSchema.ToString(),900));
        return "MCP · "+host+" · "+tools.Count+" инструмента\n/mcp "+host+" ? опиши задачата\n/mcp "+host+" име {аргументи}\n\n"+Clip(string.Join("\n\n",lines),18000);
    }
    async Task RunMcp(string command){
        if(active!=null)return;
        if(command==""){input.Clear();ShowMcp(this);return;}
        if(Observing){Say("LocalPilot","MCP е изключен в режим „Наблюдение“.");return;}
        if(photo!=null||documents.Count!=0){Say("LocalPilot","Махни прикачените файлове. MCP приема само изрично посочени аргументи.");return;}
        string original=input.Text;
        string name=Regex.Match(command,@"^\S+").Value,request=command[name.Length..].Trim();
        McpHost server;
        try{
            server=ReadMcp().SingleOrDefault(s=>s.Name.Equals(name,StringComparison.OrdinalIgnoreCase))??throw BadChange("Не намирам сървър „"+name+"“. Отвори /mcp, за да го добавиш.");
            if(!ConfirmServer(server,this))return;
        }catch(Exception e){Say("ГРЕШКА",e.Message);return;}
        active=new CancellationTokenSource(TimeSpan.FromMinutes(3));var ct=active.Token;
        Control[] controls=[skillsKey,pilotWeb,web,strip,keysAttach,removePhoto,agent,model,folder,reset,reload];
        var previous=controls.Select(c=>c.Enabled).ToArray();
        bool dispatched=false;
        try{
            foreach(var c in controls)c.Enabled=false;
            send.Text="Стоп";status.Text="MCP · свързвам се с "+name;
            string result=await McpSession(server,async(client,tools)=>{
                ct.ThrowIfCancellationRequested();
                if(request.Length==0)return McpCatalog(server.Name,tools);
                if(tools.Count==0)throw BadChange("Сървърът не предлага инструменти.");
                string toolName,raw;
                if(request.StartsWith('?')){
                    status.Text="MCP · избирам инструмент с Ollama";
                    (toolName,raw)=await McpSuggest(tools,request[1..].Trim(),ct);
                }else{
                    var call=Regex.Match(request,@"(?s)^([\w.-]+)(?:\s+(\{.*\}))?$");
                    if(!call.Success)throw BadChange("За задача използвай /mcp "+name+" ? описание. За директна команда напиши име на инструмент и JSON обект.");
                    toolName=call.Groups[1].Value;raw=call.Groups[2].Success?call.Groups[2].Value:"{}";
                }
                var tool=tools.SingleOrDefault(t=>t.Name==toolName)??throw BadChange("Липсва инструмент „"+toolName+"“. Виж списъка с /mcp "+name+".");
                var args=McpArguments(tool,raw);
                ct.ThrowIfCancellationRequested();
                var preview=JsonSerializer.Serialize(new{server=server.Name,tool=toolName,arguments=args},McpJson);
                if(!AskUser(Notice.Access,"Да изпълня ли инструмента?","Външният инструмент може да промени данни или да ги изпрати към друга услуга. Провери аргументите.","Изпълни",server.Name+" · "+toolName,preview))throw new OperationCanceledException();
                ct.ThrowIfCancellationRequested();dispatched=true;
                status.Text="MCP · изпълнявам "+toolName;
                var reply=await client.CallToolAsync(toolName,args,cancellationToken:ct);
                return "MCP · "+server.Name+" · "+toolName+"\n"+McpText(reply);
            },ct);
            if(IsDisposed)return;
            if(input.Text==original)input.Clear();
            Say("ТИ",original);Say("LocalPilot",result);
            history.Add(new("user",original,KnowledgeOnly:true));history.Add(new("assistant",result,KnowledgeOnly:true));Persist();
        }catch(OperationCanceledException){
            if(!IsDisposed)Say("СТОП",dispatched?"Изчакването спря. Действието може да е изпълнено на сървъра.":"Заявката е отказана или времето изтече. Не е извикан инструмент.");
        }catch(Exception e){
            if(!IsDisposed)Say("ГРЕШКА",(dispatched?"Инструментът може вече да е изпълнен. Провери резултата преди повторение.\n":"")+"MCP · "+Clip(e.Message,600));
        }finally{
            active.Dispose();active=null;
            if(!IsDisposed){
                for(int i=0;i<controls.Length;i++)controls[i].Enabled=previous[i];
                send.Text="Изпрати ↑";status.Text="MCP · "+name;input.Focus();
            }
        }
    }
}
