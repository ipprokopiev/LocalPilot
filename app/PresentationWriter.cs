using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using A=DocumentFormat.OpenXml.Drawing;
using P=DocumentFormat.OpenXml.Presentation;

partial class Pilot {
    static P.ShapeTree SlideTree()=>new(new P.NonVisualGroupShapeProperties(
        new P.NonVisualDrawingProperties{Id=1,Name="Canvas"},new P.NonVisualGroupShapeDrawingProperties(),new P.ApplicationNonVisualDrawingProperties()),new P.GroupShapeProperties());
    static SlideLayoutPart NewMaster(PresentationPart part){
        var master=part.AddNewPart<SlideMasterPart>();
        var layout=master.AddNewPart<SlideLayoutPart>();
        layout.AddPart(master);
        layout.SlideLayout=new P.SlideLayout(new P.CommonSlideData(SlideTree()){Name="Blank"},
            new P.ColorMapOverride(new A.MasterColorMapping())){Type=P.SlideLayoutValues.Blank,Preserve=true};
        master.SlideMaster=new P.SlideMaster(new P.CommonSlideData(SlideTree()),new P.ColorMap{
            Background1=A.ColorSchemeIndexValues.Light1,Text1=A.ColorSchemeIndexValues.Dark1,
            Background2=A.ColorSchemeIndexValues.Light2,Text2=A.ColorSchemeIndexValues.Dark2,
            Accent1=A.ColorSchemeIndexValues.Accent1,Accent2=A.ColorSchemeIndexValues.Accent2,Accent3=A.ColorSchemeIndexValues.Accent3,
            Accent4=A.ColorSchemeIndexValues.Accent4,Accent5=A.ColorSchemeIndexValues.Accent5,Accent6=A.ColorSchemeIndexValues.Accent6,
            Hyperlink=A.ColorSchemeIndexValues.Hyperlink,FollowedHyperlink=A.ColorSchemeIndexValues.FollowedHyperlink
        },new P.SlideLayoutIdList(new P.SlideLayoutId{Id=2147483649U,RelationshipId=master.GetIdOfPart(layout)}),new P.TextStyles());
        part.Presentation=new P.Presentation(
            new P.SlideMasterIdList(new P.SlideMasterId{Id=2147483648U,RelationshipId=part.GetIdOfPart(master)}),
            new P.SlideIdList(),new P.SlideSize{Cx=12192000,Cy=6858000},new P.NotesSize{Cx=6858000,Cy=9144000});
        var theme=master.AddNewPart<ThemePart>();
        const string fill="<a:solidFill><a:schemeClr val=\"phClr\"/></a:solidFill>";
        string fills=string.Concat(Enumerable.Repeat(fill,3));
        string lines=string.Concat(new[]{9525,25400,38100}.Select(w=>$"<a:ln w=\"{w}\">{fill}</a:ln>"));
        string effects=string.Concat(Enumerable.Repeat("<a:effectStyle><a:effectLst/></a:effectStyle>",3));
        const string fonts="<a:latin typeface=\"Calibri\"/><a:ea typeface=\"\"/><a:cs typeface=\"\"/>";
        string colors=string.Concat(new[]{"dk1","lt1","dk2","lt2","accent1","accent2","accent3","accent4","accent5","accent6","hlink","folHlink"}
            .Zip(new[]{"142E46","FFFFFF","29445C","F4F7FA","007970","1262A8","F2A64D","7958BC","CA5872","39AC91","005FBD","763D85"},
                (key,val)=>$"<a:{key}><a:srgbClr val=\"{val}\"/></a:{key}>"));
        string xml=$"""
        <a:theme xmlns:a="http://schemas.openxmlformats.org/drawingml/2006/main" name="LocalPilot">
        <a:themeElements><a:clrScheme name="LocalPilot">{colors}</a:clrScheme>
        <a:fontScheme name="LocalPilot"><a:majorFont>{fonts}</a:majorFont><a:minorFont>{fonts}</a:minorFont></a:fontScheme>
        <a:fmtScheme name="LocalPilot"><a:fillStyleLst>{fills}</a:fillStyleLst><a:lnStyleLst>{lines}</a:lnStyleLst><a:effectStyleLst>{effects}</a:effectStyleLst><a:bgFillStyleLst>{fills}</a:bgFillStyleLst></a:fmtScheme>
        </a:themeElements></a:theme>
        """;
        using(var stream=new MemoryStream(System.Text.Encoding.UTF8.GetBytes(xml)))theme.FeedData(stream);
        return layout;
    }
    static void WriteSlides(MemoryStream output,bool fresh,DocPlan plan){
        using var doc=fresh?PresentationDocument.Create(output,PresentationDocumentType.Presentation):PresentationDocument.Open(output,true);
        var part=fresh?doc.AddPresentationPart():doc.PresentationPart??throw BadChange("Липсва презентация.");
        var layout=fresh?NewMaster(part):part.SlideMasterParts.SelectMany(m=>m.SlideLayoutParts).OrderByDescending(l=>l.SlideLayout?.Type?.Value==P.SlideLayoutValues.Blank).FirstOrDefault();
        var ids=part.Presentation?.SlideIdList??throw BadChange("Липсва списъкът на слайдовете.");
        SlidePart Slide(P.SlideId id)=>(SlidePart)part.GetPartById(id.RelationshipId!.Value!);
        foreach(var edit in plan.changes){
            var current=ids.Elements<P.SlideId>().ToArray();
            if(edit.op=="replace"){
                int count=current.Sum(id=>Slide(id).Slide!.Descendants<A.Paragraph>().Sum(p=>ReplaceRuns(p.Descendants<A.Text>(),edit.at,edit.text)));
                CheckReplacement(count,edit);continue;
            }
            if(edit.op=="delete"){
                if(current.Length<2)throw BadChange("Не мога да премахна последния слайд.");
                var id=current[PartNumber(edit.at,current.Length)];
                var old=Slide(id);id.Remove();part.DeletePart(old);continue;
            }
            if(edit.op!="slide"||layout==null)throw BadChange("За PowerPoint използвай слайд, изтриване или замяна.");
            if(edit.text.Length>1300||edit.at.Length>160)throw BadChange("Раздели дългия текст на повече слайдове.");
            var slide=part.AddNewPart<SlidePart>();slide.AddPart(layout);
            var tree=SlideTree();
            long width=part.Presentation.SlideSize?.Cx?.Value??12192000,height=part.Presentation.SlideSize?.Cy?.Value??6858000;
            void Box(uint id,string name,double x,double y,double w,double h,string text,int points,string color,bool bold){
                if(id!=2)points=FitSlide(text,points,bold,width*w,height*h);
                var props=new P.ShapeProperties(
                    new A.Transform2D(new A.Offset{X=(long)(width*x),Y=(long)(height*y)},new A.Extents{Cx=(long)(width*w),Cy=(long)(height*h)}),
                    new A.PresetGeometry(new A.AdjustValueList()){Preset=A.ShapeTypeValues.Rectangle},new A.NoFill());
                var body=new P.TextBody(new A.BodyProperties(new A.NormalAutoFit()){Anchor=A.TextAnchoringTypeValues.Top},new A.ListStyle());
                foreach(var line in text.ReplaceLineEndings("\n").Split('\n')){
                    var style=new A.RunProperties(new A.SolidFill(new A.RgbColorModelHex{Val=color}),new A.LatinFont{Typeface="Calibri"}){Language="bg-BG",FontSize=points*100,Bold=bold};
                    body.Append(new A.Paragraph(new A.ParagraphProperties(new A.SpaceAfter(new A.SpacingPoints{Val=800})),new A.Run(style,new A.Text(line))));
                }
                tree.Append(new P.Shape(new P.NonVisualShapeProperties(new P.NonVisualDrawingProperties{Id=id,Name=name},
                    new P.NonVisualShapeDrawingProperties{TextBox=true},new P.ApplicationNonVisualDrawingProperties()),props,body));
            }
            bool cover=current.Length==0;
            Box(2,"LocalPilot Slide Number",.063,.055,.87,.09,$"{current.Length+1:00}",15,"007970",true);
            Box(3,"Заглавие",.06,.16,.88,.22,edit.at==""?plan.title:edit.at,cover?38:32,"142E46",true);
            Box(4,"Съдържание",.062,.4,.87,.55,edit.text,edit.text.Length>500?16:21,"29445C",false);
            slide.Slide=new P.Slide(new P.CommonSlideData(new P.Background(new P.BackgroundProperties(new A.SolidFill(new A.RgbColorModelHex{Val="F7FAFC"}))),tree),
                new P.ColorMapOverride(new A.MasterColorMapping()));
            ids.Append(new P.SlideId{Id=current.Select(i=>i.Id!.Value).DefaultIfEmpty(255U).Max()+1,RelationshipId=part.GetIdOfPart(slide)});
        }
        int number=0;
        foreach(var id in ids.Elements<P.SlideId>()){
            number++;
            var marker=Slide(id).Slide!.Descendants<P.Shape>().FirstOrDefault(s=>s.NonVisualShapeProperties?.NonVisualDrawingProperties?.Name?.Value=="LocalPilot Slide Number");
            if(marker?.Descendants<A.Text>().FirstOrDefault() is {} label)label.Text=number.ToString("00");
        }
        part.Presentation.Save();
    }
}
