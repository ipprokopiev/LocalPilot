using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using W=DocumentFormat.OpenXml.Wordprocessing;
using S=DocumentFormat.OpenXml.Spreadsheet;
using System.Globalization;
using System.Text.RegularExpressions;

partial class Pilot {
    sealed record DocChange(string op,string at,string text);
    sealed record DocPlan(string title,List<DocChange> changes);
    static InvalidDataException BadChange(string message)=>new(message);
    static int PartNumber(string where,int count){
        if(!int.TryParse(where,out int number)||number<1||number>count)throw BadChange("Липсва елемент с номер "+where+".");
        return number-1;
    }
    // Preserve runs outside the match, including text split across differently formatted runs.
    static int ReplaceRuns<T>(IEnumerable<T> runs,string find,string replacement) where T:OpenXmlLeafTextElement{
        if(find.Length==0)throw BadChange("Липсва текст за търсене.");
        var nodes=runs.ToArray();
        var original=string.Concat(nodes.Select(n=>n.Text));
        int pos=0,changed=0;
        var edits=new List<int>();
        while((pos=original.IndexOf(find,pos,StringComparison.Ordinal))>=0){
            edits.Add(pos);pos+=find.Length;
            if(edits.Count>3000)throw BadChange("Твърде много съвпадения.");
        }
        foreach(int start in edits.AsEnumerable().Reverse()){
            int offset=0;
            foreach(var n in nodes){
                int end=offset+n.Text.Length;
                if(offset<start+find.Length&&end>start){
                    string head=offset<=start?n.Text[..(start-offset)]+replacement:"";
                    string tail=end>start+find.Length?n.Text[(start+find.Length-offset)..]:"";
                    n.Text=head+tail;
                    if(n is W.Text word)word.Space=SpaceProcessingModeValues.Preserve;
                }
                offset=end;if(offset>=start+find.Length)break;
            }
            changed++;
        }
        return changed;
    }
    static void CheckReplacement(int hits,DocChange edit){
        if(hits==0)throw BadChange("Не намерих точния текст „"+Clip(edit.at,90)+"“. Файлът не е променен.");
        if(edit.at==edit.text)throw BadChange("Предложението не променя текста.");
    }
    static W.Paragraph WordLine(string line,bool heading=false,bool title=false){
        var style=new W.RunProperties(new W.RunFonts{Ascii="Calibri",HighAnsi="Calibri"});
        if(heading||title)style.Append(new W.Bold());
        style.Append(new W.Color{Val=title?"153657":heading?"007970":"23384B"},new W.FontSize{Val=title?"52":heading?"32":"24"});
        var p=new W.ParagraphProperties();
        if(heading||title)p.Append(new W.KeepNext());
        p.Append(new W.SpacingBetweenLines{Before=heading?"220":"0",After=title?"320":"160",Line="310",LineRule=W.LineSpacingRuleValues.Auto});
        if(heading||title)p.Append(new W.OutlineLevel{Val=title?0:1});
        return new W.Paragraph(p,new W.Run(style,new W.Text(line){Space=SpaceProcessingModeValues.Preserve}));
    }
    static void WriteWord(MemoryStream output,bool fresh,DocPlan plan){
        using var doc=fresh?WordprocessingDocument.Create(output,WordprocessingDocumentType.Document):WordprocessingDocument.Open(output,true);
        if(fresh){
            var content=new W.Body();
            if(!string.IsNullOrWhiteSpace(plan.title))content.Append(WordLine(plan.title,title:true));
            doc.AddMainDocumentPart().Document=new W.Document(content);
        }
        var body=doc.MainDocumentPart?.Document?.Body??throw BadChange("Липсва основният текст.");
        var paragraphs=body.Descendants<W.Paragraph>().ToArray();
        foreach(var edit in plan.changes){
            if(edit.op=="table"){InsertWordTable(body,paragraphs,edit);continue;}
            if(edit.op=="replace"){
                CheckReplacement(paragraphs.Where(p=>p.Parent!=null).Sum(p=>ReplaceRuns(p.Descendants<W.Text>(),edit.at,edit.text)),edit);
            }else if(!fresh&&edit.op=="paragraph"&&edit.at!=""){
                var p=paragraphs[PartNumber(edit.at,paragraphs.Length)];
                if(p.Parent==null)throw BadChange("Две промени засягат един и същ абзац.");
                var runs=p.Descendants<W.Text>().ToList();
                if(runs.Count==0)p.Append(new W.Run(new W.Text(edit.text)));
                else{runs[0].Text=edit.text;foreach(var n in runs.Skip(1))n.Text="";}
            }else if(edit.op is "paragraph" or "heading"){
                foreach(string line in edit.text.ReplaceLineEndings("\n").Split('\n'))
                    body.InsertBefore(WordLine(line,edit.op=="heading"),body.Elements<W.SectionProperties>().LastOrDefault());
            }else throw BadChange("За Word използвай абзац, заглавие или замяна.");
        }
        if(fresh)body.Append(new W.SectionProperties(new W.PageSize{Width=11906,Height=16838},
            new W.PageMargin{Top=1200,Bottom=1200,Left=1300,Right=1300,Header=600,Footer=600,Gutter=0}));
        doc.MainDocumentPart!.Document.Save();
    }
    static int ColumnNumber(string value){
        int n=0;
        foreach(char c in value.TakeWhile(char.IsAsciiLetter))n=checked(n*26+char.ToUpperInvariant(c)-'A'+1);
        return n;
    }
    static string ColumnName(int n){
        string name="";
        while(n>0){n--;name=(char)('A'+n%26)+name;n/=26;}
        return name;
    }
    static S.Stylesheet TableStyles(){
        var fonts=new S.Fonts(new S.Font(new S.FontSize{Val=11},new S.FontName{Val="Calibri"}),
            new S.Font(new S.Bold(),new S.FontSize{Val=11},new S.Color{Rgb="FFFFFFFF"},new S.FontName{Val="Calibri"})){Count=2};
        var fills=new S.Fills(new S.Fill(new S.PatternFill{PatternType=S.PatternValues.None}),
            new S.Fill(new S.PatternFill{PatternType=S.PatternValues.Gray125}),
            new S.Fill(new S.PatternFill(new S.ForegroundColor{Rgb="FF10655F"},new S.BackgroundColor{Indexed=64}){PatternType=S.PatternValues.Solid})){Count=3};
        var styles=new S.CellFormats(new S.CellFormat{FontId=0,FillId=0,BorderId=0,FormatId=0},
            new S.CellFormat{FontId=1,FillId=2,BorderId=0,FormatId=0,ApplyFont=true,ApplyFill=true}){Count=2};
        return new S.Stylesheet(fonts,fills,new S.Borders(new S.Border()){Count=1},
            new S.CellStyleFormats(new S.CellFormat{FontId=0,FillId=0,BorderId=0}){Count=1},styles,
            new S.CellStyles(new S.CellStyle{Name="Normal",FormatId=0,BuiltinId=0}){Count=1});
    }
    static void WriteExcel(MemoryStream output,bool fresh,DocPlan plan){
        using var doc=fresh?SpreadsheetDocument.Create(output,SpreadsheetDocumentType.Workbook):SpreadsheetDocument.Open(output,true);
        if(fresh){
            var wb=doc.AddWorkbookPart();wb.Workbook=new S.Workbook(new S.Sheets());
            wb.AddNewPart<WorkbookStylesPart>().Stylesheet=TableStyles();
        }
        var book=doc.WorkbookPart??throw BadChange("Липсва работна книга.");
        var sheets=book.Workbook?.Sheets??throw BadChange("Липсват листове.");
        bool report=plan.changes is [{op:"report"}];
        if(report){
            if(!fresh)throw BadChange("Създай нов отчет, за да запазиш старите данни.");
            plan=IncomeReport(plan.changes[0].text);
            var formats=book.WorkbookStylesPart!.Stylesheet!.CellFormats!;
            foreach(uint font in new uint[]{0,1})foreach(uint number in new uint[]{0,4,10})
                formats.Append(new S.CellFormat{FontId=font,FillId=font==1?2u:0u,BorderId=0,FormatId=0,NumberFormatId=number,ApplyNumberFormat=true,ApplyFont=true,ApplyFill=true});
            formats.Count=(uint)formats.ChildElements.Count;
        }
        var changed=new HashSet<S.Cell>();
        var charts=new List<(WorksheetPart part,string name,string range,string spec)>();
        int writes=0;
        foreach(var change in plan.changes){
            if(change.op is not ("row" or "cell" or "formula" or "chart"))throw BadChange("Посочи ред или клетка в Excel.");
            var segments=change.at.Split('!');
            string? name=segments.Length==2?segments[0].Trim('\''):null;
            var sheet=sheets.Elements<S.Sheet>().FirstOrDefault(s=>name==null||string.Equals(s.Name?.Value,name,StringComparison.OrdinalIgnoreCase));
            WorksheetPart part;
            if(sheet==null){
                if(!fresh)throw BadChange("Не намирам листа „"+name+"“.");
                name??=report?"Отчет":"Данни";
                if(name.Length is 0 or >31||name.IndexOfAny("[]:*?/\\".ToCharArray())>=0||sheets.ChildElements.Count>=20)throw BadChange("Невалидно име или прекалено много листове.");
                part=book.AddNewPart<WorksheetPart>();
                part.Worksheet=new S.Worksheet(new S.SheetViews(new S.SheetView(new S.Pane{VerticalSplit=1,TopLeftCell="A2",ActivePane=S.PaneValues.BottomLeft,State=S.PaneStateValues.Frozen}){WorkbookViewId=0}),
                    new S.Columns(new S.Column{Min=1,Max=64,Width=23,CustomWidth=true}),new S.SheetData());
                sheets.Append(new S.Sheet{Id=book.GetIdOfPart(part),SheetId=(uint)sheets.ChildElements.Count+1,Name=name});
            }else{
                if(sheet.State!=null&&sheet.State.Value!=S.SheetStateValues.Visible)throw BadChange("Листът е скрит.");
                part=(WorksheetPart)book.GetPartById(sheet.Id!.Value!);
            }
            var ws=part.Worksheet??throw BadChange("Липсва лист.");
            if(ws.Elements<S.SheetProtection>().Any())throw BadChange("Листът е защитен.");
            var data=ws.GetFirstChild<S.SheetData>()??throw BadChange("Липсва таблица.");
            string address=segments[^1].Trim().ToUpperInvariant();
            if(change.op=="chart"){
                if(charts.Count>=10||segments.Length>2)throw BadChange("Провери адреса и използвай до 10 графики.");
                charts.Add((part,sheet?.Name?.Value??name!,address,change.text));continue;
            }
            if(address==""&&change.op=="row")address="A"+((data.Elements<S.Row>().LastOrDefault()?.RowIndex?.Value??0)+1);
            var match=Regex.Match(address,@"^([A-Z]{1,3})([1-9]\d{0,6})$");
            if(!match.Success||segments.Length>2)throw BadChange("Невалидна клетка • "+address);
            uint rowId=uint.Parse(match.Groups[2].Value);
            int col=ColumnNumber(address);
            if(rowId>1048576||col>16384)throw BadChange("Клетката е извън листа.");
            var row=data.Elements<S.Row>().FirstOrDefault(r=>r.RowIndex?.Value==rowId);
            if(row==null){
                row=new S.Row{RowIndex=rowId};
                if(fresh&&rowId==1){row.Height=24;row.CustomHeight=true;}
                data.InsertBefore(row,data.Elements<S.Row>().FirstOrDefault(r=>r.RowIndex?.Value>rowId));
            }
            string[] values=change.op=="row"?change.text.Split('|'):[change.text];
            foreach(string raw in values){
                if(++writes>20000||col>16384)throw BadChange("Твърде много клетки за една заявка.");
                string key=ColumnName(col)+rowId;
                var cell=row.Elements<S.Cell>().FirstOrDefault(c=>c.CellReference?.Value==key);
                if(cell==null){
                    cell=new S.Cell{CellReference=key};
                    row.InsertBefore(cell,row.Elements<S.Cell>().FirstOrDefault(c=>ColumnNumber(c.CellReference?.Value??"")>col));
                }
                if(cell.CellFormula?.FormulaType!=null)throw BadChange("Клетката е част от споделена или масивна формула.");
                cell.RemoveAllChildren();cell.DataType=null;
                if(fresh&&rowId==1)cell.StyleIndex=1;
                string value=change.op=="row"?raw.Trim():raw;
                if(change.op=="formula"){
                    cell.CellFormula=new S.CellFormula(value);changed.Add(cell);
                }else if(Regex.IsMatch(value,@"^-?(0|[1-9][0-9]{0,13})([.,][0-9]+)?$")&&value.Length<=15){
                    cell.DataType=S.CellValues.Number;cell.CellValue=new S.CellValue(value.Replace(',','.'));
                }else{
                    cell.DataType=S.CellValues.InlineString;cell.InlineString=new S.InlineString(new S.Text(value){Space=SpaceProcessingModeValues.Preserve});
                }
                col++;
            }
            ws.SheetDimension?.Remove();
        }
        foreach(var sheetPart in book.WorksheetParts){
            var ws=sheetPart.Worksheet!;
            RefreshNumbers(ws,changed);
            if(fresh)FitSheet(ws);
            if(report){
                var rows=ws.Descendants<S.Row>().ToArray();
                foreach(var row in rows.Skip(1))foreach(var cell in row.Elements<S.Cell>()){
                    int col=ColumnNumber(cell.CellReference!.Value!);
                    cell.StyleIndex=(uint)((row==rows[^1]?5:2)+(col==1?0:col==5?2:1));
                }
            }
        }
        foreach(var chart in charts)ExcelChart(chart.part,chart.name,chart.range,chart.spec);
        if(book.CalculationChainPart!=null)book.DeletePart(book.CalculationChainPart);
        book.Workbook.CalculationProperties??=new S.CalculationProperties();
        book.Workbook.CalculationProperties.FullCalculationOnLoad=true;
        book.Workbook.CalculationProperties.ForceFullCalculation=true;
        book.Workbook.Save();
    }
}
