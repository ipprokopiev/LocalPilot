using System.Text.RegularExpressions;
using W=DocumentFormat.OpenXml.Wordprocessing;
using DocumentFormat.OpenXml;

partial class Pilot {
    static W.Table WordTable(string raw){
        if(!raw.Contains('\n')&&raw.Contains('|'))raw=raw.Replace("\\n","\n");
        var lines=raw.ReplaceLineEndings("\n").Split('\n',StringSplitOptions.RemoveEmptyEntries)
            .Select(s=>s.Trim(' ')).Where(s=>s.Length>0&&!s.StartsWith("~~~")&&!s.StartsWith("```")).ToArray();
        if(lines.Length<2)throw BadChange("Таблицата изисква заглавен ред и поне един ред с данни. Раздели редовете с нов ред.");
        var rows=new List<string[]>();
        bool framed=lines[0].StartsWith('|')&&lines[0].EndsWith('|')&&lines[0].Length>1;
        foreach(var line in lines){
            string value=line;
            if(value.Length>1&&value.StartsWith('|')&&value.EndsWith('|')&&(framed||
                rows.Count>0&&value.Count(c=>c=='|')==rows[0].Length+1))value=value[1..^1];
            char delimiter=value.Contains('|')?'|':value.Contains('\t')?'\t':';';
            var cells=value.Split(delimiter,StringSplitOptions.TrimEntries);
            if(cells.All(cell=>Regex.IsMatch(cell,@"^:?-{2,}:?$")))continue;
            if(rows.Count==0&&cells.Length is <2 or >12)throw BadChange("Заглавният ред трябва да съдържа от 2 до 12 колони, разделени с |.");
            if(rows.Count>0&&cells.Length!=rows[0].Length){
                int width=rows[0].Length;
                if(width>2&&cells.Length==2&&Regex.IsMatch(cells[0],@"(?i)^(общо|крайна сума|сума|total|subtotal|ддс)\b")){
                    cells=[cells[0],..Enumerable.Repeat("",width-2),cells[1]];
                }else throw BadChange($"Ред {rows.Count+1} на таблицата има {cells.Length} клетки вместо {width}. Използвай {width-1} разделителя |. Отдели поясненията в абзац.");
            }
            rows.Add(cells);
        }
        if(rows.Count is <2 or >500)throw BadChange("Таблицата изисква заглавие и между 1 и 499 реда с данни.");
        var props=new W.TableProperties(new W.TableWidth{Type=W.TableWidthUnitValues.Pct,Width="5000"},
            new W.TableCellMarginDefault(new W.TopMargin{Width="90",Type=W.TableWidthUnitValues.Dxa},
                new W.TableCellLeftMargin{Width=140,Type=W.TableWidthValues.Dxa},
                new W.BottomMargin{Width="90",Type=W.TableWidthUnitValues.Dxa},
                new W.TableCellRightMargin{Width=140,Type=W.TableWidthValues.Dxa}));
        int cols=rows[0].Length;
        var widths=WordWidths(rows);
        var grid=new W.TableGrid();
        for(int i=0;i<cols;i++)grid.Append(new W.GridColumn{Width=widths[i].ToString()});
        var table=new W.Table(props,grid);
        for(int i=0;i<rows.Count;i++){
            var row=new W.TableRow();
            if(i==0)row.Append(new W.TableRowProperties(new W.TableHeader()));
            for(int j=0;j<cols;j++){
                var cellStyle=new W.TableCellProperties(
                    new W.TableCellWidth{Type=W.TableWidthUnitValues.Pct,Width=(widths[j]*5000/9200).ToString()},
                    new W.Shading{Val=W.ShadingPatternValues.Clear,Fill=i==0?"10655F":i%2==1?"EAF3F5":"F6F9FB"});
                var font=new W.RunProperties();
                if(i==0||j==0)font.Append(new W.Bold());
                font.Append(new W.Color{Val=i==0?"FFFFFF":"19334A"},new W.FontSize{Val="22"});
                var para=new W.ParagraphProperties(new W.SpacingBetweenLines{Before="0",After="0"},
                    new W.Justification{Val=j==0?W.JustificationValues.Left:W.JustificationValues.Right});
                row.Append(new W.TableCell(cellStyle,new W.Paragraph(para,new W.Run(font,new W.Text(rows[i][j]){Space=SpaceProcessingModeValues.Preserve}))));
            }
            table.Append(row);
        }
        return table;
    }
    static void InsertWordTable(W.Body body,W.Paragraph[] original,DocChange edit){
        var table=WordTable(edit.text);
        if(string.IsNullOrWhiteSpace(edit.at)){
            body.InsertBefore(table,body.Elements<W.SectionProperties>().LastOrDefault());return;
        }
        var range=Regex.Match(edit.at,@"^\s*(\d+)(?:\s*[-–:]\s*(\d+))?\s*$");
        if(!range.Success)throw BadChange("Невалиден диапазон от абзаци за таблицата.");
        int start=PartNumber(range.Groups[1].Value,original.Length);
        int end=range.Groups[2].Success?PartNumber(range.Groups[2].Value,original.Length):start;
        if(start>end)throw BadChange("Разменени граници на таблицата.");
        var block=original[start..(end+1)];
        for(int i=0;i<block.Length;i++){
            var p=block[i];
            if(p.Parent!=body||i>0&&block[i-1].NextSibling()!=p||
               p.ChildElements.Any(c=>c is not (W.Run or W.ParagraphProperties))||
               p.Descendants<W.SectionProperties>().Any()||
               p.Elements<W.Run>().Any(r=>r.ChildElements.Any(c=>c is not (W.RunProperties or W.Text or W.TabChar))))
                throw BadChange("Не мога безопасно да заменя този участък с таблица. Избери последователни текстови абзаци.");
        }
        body.InsertBefore(table,block[0]);
        foreach(var p in block)p.Remove();
    }
}
