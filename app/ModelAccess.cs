using System.Text.Json;
using System.Net.NetworkInformation;
partial class Pilot {
    static string TestConfigPath(){
        var path=Environment.GetEnvironmentVariable("LP_TEST_CONFIG");
        if(!string.IsNullOrWhiteSpace(path))return Path.GetFullPath(path);
        return File.Exists(ModelFile)?ModelFile:Path.Combine(root,"test-models.json");
    }
    static string ModelFile=>Path.Combine(root,"models.json");
    sealed record ModelAccess(string Server,string[] Models,string? TestModel=null);
    static ModelAccess? Access(){
        if(!File.Exists(ModelFile))return null;
        try{
            var config=JsonSerializer.Deserialize<ModelAccess>(File.ReadAllText(ModelFile))!;
            var url=OllamaAddress(config.Server);
            if(config.Models is not {Length:>0 and <=256}||config.Models.Any(id=>string.IsNullOrWhiteSpace(id)||id.Length>160||id.Any(char.IsControl)||id.Contains("cloud",StringComparison.OrdinalIgnoreCase))||
               config.TestModel!=null&&!config.Models.Contains(config.TestModel))throw new InvalidDataException();
            return config with{Server=url.AbsoluteUri};
        }catch(Exception e)when(e is JsonException or InvalidDataException or ArgumentException or NullReferenceException or FormatException){
            throw new InvalidDataException("Провери Server, Models и TestModel в "+ModelFile,e);
        }
    }
    static bool Allowed(ModelAccess? policy,Uri endpoint,string modelName)=>policy==null||
        (endpoint==new Uri(policy.Server)&&policy.Models.Contains(modelName,StringComparer.Ordinal));
    static void CheckModel(HttpClient client,string id){
        if(!Allowed(Access(),client.BaseAddress!,id))throw new InvalidOperationException("Моделът или сървърът не е разрешен в models.json. Виж Настройки → Сървър → Избор на модели.");
    }
    static TeamNode TestWorker(ModelAccess? config){
        if(config?.TestModel==null)throw new InvalidDataException("Избери LAN модел за тестове в models.json.");
        var uri=OllamaAddress(config.Server);
        if(uri.IsLoopback||NetworkInterface.GetAllNetworkInterfaces().SelectMany(n=>n.GetIPProperties().UnicastAddresses).Any(x=>x.Address.Equals(System.Net.IPAddress.Parse(uri.IdnHost))))
            throw new InvalidOperationException("Тестовете изискват отделен LAN сървър.");
        return new(uri.AbsoluteUri,config.TestModel);
    }
    async Task ModelAccessDialog(Form parent,Uri target,CancellationToken ct){
        string[] names;
        try{names=await TeamModels(target.AbsoluteUri,ct);}
        catch(Exception)when(File.Exists(ModelFile)&&!ct.IsCancellationRequested){names=[];}
        if(ct.IsCancellationRequested)return;
        ModelAccess? prior=null;
        try{prior=Access();}catch(InvalidDataException){}
        using var form=new Sheet{Text="Избор на модели",Icon=Icon,ClientSize=new(580,475)};
        var options=new CheckedListBox{Bounds=new(24,83,532,220),CheckOnClick=true,Font=F(16),BorderStyle=BorderStyle.None,BackColor=soft};
        var test=new ComboBox{Bounds=new(24,344,532,35),DropDownStyle=ComboBoxStyle.DropDownList,Enabled=!target.IsLoopback};
        test.Items.Add("Без тестов модел");test.SelectedIndex=0;
        foreach(var name in names){
            options.Items.Add(name,prior==null||prior.Server!=target.AbsoluteUri||prior.Models.Contains(name));
            test.Items.Add(name);
            if(!target.IsLoopback&&prior?.Server==target.AbsoluteUri&&prior.TestModel==name)test.SelectedItem=name;
        }
        var save=Btn("Запази");save.SetBounds(418,409,138,41);save.BackColor=blue;save.ForeColor=Color.White;
        var clear=Btn("Без ограничения");clear.SetBounds(24,409,188,41);
        var info=new Label{Bounds=new(24,12,532,67),Text="Само избраните модели на "+target.Authority+" ще получават AI заявки. Другите сървъри и местните задачи се блокират, ако са извън списъка.",Font=F(15),ForeColor=ink};
        if(names.Length==0){
            info.Text="Няма достъпни модели. Провери сървъра или премахни ограничението.";
            save.Enabled=false;
        }
        form.Controls.AddRange([info,options,new Label{Text="Модел за тестове на отделен LAN сървър",Bounds=new(24,307,530,30),Font=F(15,true)},test,save,clear]);
        save.Click+=(_,_)=>{
            var selected=options.CheckedItems.Cast<string>().ToArray();
            string? tester=test.SelectedIndex>0?test.SelectedItem?.ToString():null;
            if(selected.Length==0||tester!=null&&!selected.Contains(tester)){info.Text="Маркирай поне един модел и включи избрания тестов модел.";return;}
            try{
                Directory.CreateDirectory(root);
                LocalStore.Write(ModelFile,new ModelAccess(target.AbsoluteUri,selected,tester));
                form.DialogResult=DialogResult.OK;
            }catch(Exception e){info.Text=e.Message;}
        };
        clear.Click+=(_,_)=>{try{File.Delete(ModelFile);form.DialogResult=DialogResult.OK;}catch(Exception e){info.Text=e.Message;}};
        if(form.ShowDialog(parent)==DialogResult.OK){
            if(!File.Exists(ModelFile))target=api.BaseAddress!;
            await ActivateServer(target,ServerSettings().Recent);
            parent.DialogResult=DialogResult.OK;
        }
    }
}
