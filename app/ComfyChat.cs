using System.Text.RegularExpressions;

partial class Pilot {
    static bool ComfyExplicit(string q)=>Regex.IsMatch(q,@"(?i)^/(?:comfy|img2img)\b");
    static bool ComfyEdit(string q)=>Regex.IsMatch(q,@"(?i)^(?:/img2img\b|(?:редактирай|промени|преработи|стилизирай)\s+(?:ми\s+)?(?:тази\s+|прикачената\s+)?(?:снимка(?:та)?|изображение(?:то)?|картинка(?:та)?)\b|(?:смени|промени|замени)\s+фона\b)");
    bool UseComfy(string q)=>ComfyExplicit(q)||comfy.Enabled&&InAuto&&(photo!=null&&(ImageRequest(q)||ComfyEdit(q))||ImageRequest(q)&&assignments.GetValueOrDefault(Job.Image,"auto") is "auto" or "comfy");
    async Task RunComfy(string question){
        if(active!=null)return;
        if(Observing){Say("LocalPilot","В режим „Наблюдение“ генерирането е изключено.");return;}
        if(!comfy.Enabled){Say("LocalPilot","В Настройки → По задача → ComfyUI провери връзката, избери модел и включи генератора.");return;}
        if(documents.Count!=0){Say("LocalPilot","Махни документите. За редакция прикачи само една снимка PNG или JPG до 8 MB.");return;}
        string? source=photo;
        if(ComfyEdit(question)&&source==null){Say("LocalPilot","Прикачи снимка или избери „Редактирай“ под изображение в чата.");return;}
        string prompt=Regex.Replace(question,@"(?i)^/(?:image|img2img|comfy)\b\s*","").Trim();
        if(prompt.Length is 0 or >4000){Say("LocalPilot","Опиши желания резултат с до 4000 знака.");return;}
        var options=comfy;
        long seed=options.Seed<0?Random.Shared.NextInt64(2147483648):options.Seed;
        active=new CancellationTokenSource(TimeSpan.FromMinutes(15));var ct=active.Token;
        string phase="Свързвам се";
        var started=System.Diagnostics.Stopwatch.StartNew();
        using var timer=new System.Windows.Forms.Timer{Interval=500};
        timer.Tick+=(_,_)=>status.Text="ComfyUI · "+phase+" · "+(int)started.Elapsed.TotalSeconds+" сек.";
        Control[] controls=[skillsKey,pilotWeb,web,strip,keysAttach,removePhoto,agent,model,folder,reset,reload];
        var previous=controls.Select(c=>c.Enabled).ToArray();
        try{
            foreach(var c in controls)c.Enabled=false;
            timer.Start();send.Text="Стоп";input.Clear();Say("ТИ",question,source);
            Say("LocalPilot",(source==null?"Генерирам":"Редактирам")+" · ComfyUI · "+options.Model,step:true);
            using var local=ComfyApi(options.Port);
            var bytes=await ComfyRun(local,options,prompt,source,seed,s=>phase=s,ct);
            ct.ThrowIfCancellationRequested();
            Directory.CreateDirectory(WrittenFolder);
            if(Linked(WrittenFolder))throw BadChange("Папката за снимки е пренасочена.");
            string path=Path.Combine(WrittenFolder,"LP-Comfy-"+Guid.NewGuid().ToString("N")+".png");
            using(var output=new FileStream(path,FileMode.CreateNew,FileAccess.Write))output.Write(bytes);
            if(source!=null&&photo==source)ClearAttachment();
            string message="Готово · ComfyUI · Seed "+seed+"\n"+path;
            Say("LocalPilot",message,Convert.ToBase64String(bytes),document:path);
            history.Add(new("user",question));history.Add(new("assistant",message,Document:path));Persist();
        }catch(OperationCanceledException){
            if(!IsDisposed)Say("СТОП","Изчакването спря. Ако генерирането вече е започнало, то може да продължи в ComfyUI.");
        }catch(Exception e){
            Diagnostics.Error("comfy",e);
            if(!IsDisposed)Say("ГРЕШКА",e is HttpRequestException?"Няма връзка с ComfyUI на 127.0.0.1:"+options.Port+". Провери сървъра и порта.":e.Message);
        }finally{
            timer.Stop();active.Dispose();active=null;
            if(!IsDisposed){
                for(int i=0;i<controls.Length;i++)controls[i].Enabled=previous[i];
                send.Text="Изпрати ↑";status.Text="ComfyUI · "+options.Model;
                input.Focus();
            }
        }
    }
}
