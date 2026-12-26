using System.Text.Json;

partial class Pilot {
    ComfyOptions comfy=new();
    static string ComfyFile=>Path.Combine(root,"comfy.json");
    void LoadComfy(){
        try{
            if(File.Exists(ComfyFile)&&JsonSerializer.Deserialize<ComfyOptions>(File.ReadAllText(ComfyFile)) is {Valid:true} saved)comfy=saved;
        }catch(Exception){status.Text="Не успях да заредя настройките на ComfyUI.";}
    }
    void SaveComfy(ComfyOptions options){
        Directory.CreateDirectory(root);
        File.WriteAllText(ComfyFile+".tmp",JsonSerializer.Serialize(options));
        File.Move(ComfyFile+".tmp",ComfyFile,true);comfy=options;
    }
    void ShowComfy(Form owner){
        using var d=new Sheet{Text="ComfyUI",Icon=Icon,ClientSize=new(630,Math.Min(606,Screen.FromControl(owner).WorkingArea.Height-50)),AutoScroll=true};
        using var lifetime=new CancellationTokenSource();
        var ct=lifetime.Token;
        d.FormClosing+=(_,_)=>lifetime.Cancel();
        Label LabelAt(string text,int x,int y,int w,int h=25,bool title=false){
            var l=new Label{Text=text,Bounds=new(x,y,w,h),Font=F(title?23:14,title),ForeColor=title?ink:muted,TextAlign=ContentAlignment.MiddleLeft,UseMnemonic=false};
            d.Controls.Add(l);return l;
        }
        NumericUpDown Number(string title,int x,int y,int w,int min,int max,long val,int inc=1){
            LabelAt(title,x,y,w);
            var n=new NumericUpDown{Minimum=min,Maximum=max,Value=val,Increment=inc,Bounds=new(x,y+29,w,34),Font=F(16),AccessibleName=title};
            d.Controls.Add(n);return n;
        }
        LabelAt("Изображения · ComfyUI",26,16,390,40,true);
        var enabled=new CheckBox{Text="Активирай",Checked=comfy.Enabled,Font=F(16,true),ForeColor=Color.Teal,Bounds=new(461,20,140,34)};
        var port=Number("Локален порт",26,71,140,1,65535,comfy.Port);
        var check=Btn("Провери връзката");check.SetBounds(183,94,186,38);
        LabelAt("127.0.0.1  ·  локално",381,93,222,38);
        LabelAt("Модел · SD 1.5 или SDXL",26,146,555);
        var models=new ComboBox{DropDownStyle=ComboBoxStyle.DropDownList,Bounds=new(26,174,573,34),Font=F(16),AccessibleName="Модел на ComfyUI"};
        if(comfy.Model!=""){models.Items.Add(comfy.Model);models.SelectedIndex=0;}
        port.ValueChanged+=(_,_)=>models.Items.Clear();
        var width=Number("Ширина",26,216,125,256,1536,comfy.Width,64);
        var height=Number("Височина",169,216,125,256,1536,comfy.Height,64);
        var steps=Number("Стъпки",312,216,110,1,80,comfy.Steps);
        var strength=Number("Промяна, %",441,216,158,1,100,comfy.Strength);
        var seed=Number("Seed · −1 е случаен",26,289,185,-1,int.MaxValue,comfy.Seed);
        LabelAt("Какво да се избягва",230,289,360);
        var negative=new TextBox{Text=comfy.Negative,MaxLength=1000,Bounds=new(230,318,369,32),Font=F(16),AccessibleName="Негативно описание"};
        LabelAt("В AUTO използвай /image за нова снимка. С /comfy избираш този генератор директно. За редакция прикачи снимка и напиши /img2img с описание на желания резултат.",26,359,573,68);
        LabelAt("При редакция се изпраща копие до 1536 px. ComfyUI може да пази входните и изходните снимки. По-висок процент означава по-голяма промяна.",26,429,573,58);
        var state=LabelAt("Стартирай ComfyUI и натисни „Провери връзката“.",26,488,573,54);
        var cancel=Btn("Откажи");cancel.SetBounds(303,551,136,41);cancel.DialogResult=DialogResult.Cancel;
        var apply=Btn("Запази");apply.SetBounds(452,551,147,41);apply.ForeColor=Color.White;apply.BackColor=blue;
        d.CancelButton=cancel;d.Controls.AddRange([enabled,check,models,negative,cancel,apply]);
        check.Click+=async(_,_)=>{
            check.Enabled=port.Enabled=apply.Enabled=false;state.Text="Проверявам моделите…";
            using var timeout=CancellationTokenSource.CreateLinkedTokenSource(ct);timeout.CancelAfter(6000);
            try{
                using var client=ComfyApi((int)port.Value);
                var names=await ComfyModels(client,timeout.Token);
                if(ct.IsCancellationRequested)return;
                string selected=models.SelectedItem as string??comfy.Model;
                models.Items.Clear();models.Items.AddRange(names);models.SelectedIndex=Math.Max(0,Array.IndexOf(names,selected));
                state.Text="Свързан · налични модели "+names.Length+". Избери модел и запази настройките.";
            }catch(Exception ex){
                if(!ct.IsCancellationRequested)state.Text=ex is InvalidDataException?ex.Message:"Няма връзка с ComfyUI. Провери порта и дали сървърът работи.";
            }finally{if(!ct.IsCancellationRequested)check.Enabled=port.Enabled=apply.Enabled=true;}
        };
        apply.Click+=(_,_)=>{
            var next=new ComfyOptions(enabled.Checked,(int)port.Value,models.SelectedItem as string??"",(int)width.Value,(int)height.Value,(int)steps.Value,(int)strength.Value,negative.Text,(long)seed.Value);
            if(!next.Valid){state.Text="Ширината и височината трябва да са кратни на 8.";return;}
            if(next.Enabled&&next.Model==""){state.Text="Провери връзката и избери модел.";return;}
            try{SaveComfy(next);d.DialogResult=DialogResult.OK;}catch(Exception ex) when(ex is IOException or UnauthorizedAccessException){state.Text=ex.Message;}
        };
        d.ShowDialog(owner);
    }
}
