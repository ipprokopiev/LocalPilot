using System.Drawing.Drawing2D;
partial class Pilot {
    static readonly Dictionary<string,Bitmap> brandImages=new();
    static string Brand(string label){
        var name=label.ToLowerInvariant().Split('·').Last().Trim();
        if(name.StartsWith("sd •"))return "stability";
        name=name.Split('/').Last().Split(':')[0];
        if(name.Contains("qwen"))return "qwen";
        if(name.Contains("gemma"))return "gemma";
        if(name.Contains("llama"))return "meta";
        if(name.Contains("deepseek"))return "deepseek";
        if(name.Contains("mistral")||name.Contains("mixtral")||name.Contains("codestral")||name.Contains("devstral"))return "mistral";
        if(name.StartsWith("phi"))return "microsoft-color";
        if(name.StartsWith("gpt-oss"))return "openai";
        if(name.StartsWith("glm"))return "zai";
        if(name.StartsWith("yi-")||name=="yi")return "yi";
        foreach(string key in new[]{"gemini","kimi","minimax","grok"})if(name.StartsWith(key))return key;
        return "ollama";
    }
    static void DrawBrand(Graphics g,string label,int cx,int cy,int side){
        if(label=="Няма съвместим модел")return;
        string key=Brand(label);
        if(!brandImages.TryGetValue(key,out var icon)){
            using var stream=typeof(Pilot).Assembly.GetManifestResourceStream("Brand."+key+".png");
            if(stream==null)return;
            using var source=Image.FromStream(stream);
            icon=new Bitmap(source,new Size(96,96));brandImages.Add(key,icon);
        }
        var state=g.Save();
        g.InterpolationMode=InterpolationMode.HighQualityBicubic;
        g.PixelOffsetMode=PixelOffsetMode.HighQuality;
        for(int i=0;i<(key=="gemma"?3:1);i++)g.DrawImage(icon,new Rectangle(cx-side/2,cy-side/2,side,side));
        g.Restore(state);
    }
}
