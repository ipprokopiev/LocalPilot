using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using System.Text.RegularExpressions;
using A=DocumentFormat.OpenXml.Drawing;
using D=DocumentFormat.OpenXml.Drawing.Spreadsheet;
using C=DocumentFormat.OpenXml.Drawing.Charts;
using S=DocumentFormat.OpenXml.Spreadsheet;

partial class Pilot {
    static void ExcelChart(WorksheetPart part,string name,string range,string spec){
        var m=Regex.Match(range,@"^([A-Z]{1,3})([1-9]\d{0,6}):([A-Z]{1,3})([1-9]\d{0,6})$");
        if(!m.Success)throw BadChange("За графика посочи диапазон със заглавия, например A1:C12.");
        int left=ColumnNumber(m.Groups[1].Value),right=ColumnNumber(m.Groups[3].Value);
        int start=int.Parse(m.Groups[2].Value),end=int.Parse(m.Groups[4].Value);
        var options=spec.Split('|',2,StringSplitOptions.TrimEntries);
        string kind=options[0].ToLowerInvariant();
        if(kind is not ("line" or "column" or "pie")||right<=left||right>16374||right-left>10||start>=end||end>1048576||end-start>10000||kind=="pie"&&right-left!=1)
            throw BadChange("Избери line, column или pie, до 10 серии и 10 000 реда. Кръговата диаграма приема една серия.");
        var ws=part.Worksheet!;
        var cells=ws.Descendants<S.Cell>().Where(c=>c.CellReference!=null).ToDictionary(c=>c.CellReference!.Value!);
        for(int col=left;col<=right;col++){
            var h=ColumnName(col);
            if(!cells.TryGetValue(h+start,out var header)||string.IsNullOrWhiteSpace(header.InnerText))throw BadChange("Липсва заглавие в "+h+start);
            bool found=false;
            for(int i=start+1;i<=end;i++){
                if(!cells.TryGetValue(h+i,out var cell))continue;
                if(col==left?!string.IsNullOrWhiteSpace(cell.InnerText):cell.CellValue!=null&&(cell.DataType==null||cell.DataType.Value==S.CellValues.Number)){found=true;break;}
            }
            if(!found)throw BadChange("Липсват данни за графиката в колона "+h);
        }
        var drawing=part.DrawingsPart;
        if(drawing==null){
            drawing=part.AddNewPart<DrawingsPart>();
            drawing.WorksheetDrawing=new D.WorksheetDrawing();
            ws.AddChild(new S.Drawing{Id=part.GetIdOfPart(drawing)});
        }
        var root=drawing.WorksheetDrawing!;
        if(root.ChildElements.Count>=50)throw BadChange("Твърде много обекти в листа.");
        uint id=root.Descendants<D.NonVisualDrawingProperties>().Select(p=>p.Id!.Value).DefaultIfEmpty(0u).Max()+1;
        var cp=drawing.AddNewPart<ChartPart>();
        var plot=new C.PlotArea(new C.Layout());
        var chart=new C.Chart();
        string title=options.Length>1?options[1]:"";
        if(title.Length>0)chart.Append(new C.Title(new C.ChartText(new C.RichText(new A.BodyProperties(),new A.ListStyle(),new A.Paragraph(new A.Run(new A.Text(title)))))));
        OpenXmlCompositeElement group=kind switch{
            "column"=>new C.BarChart(new C.BarDirection{Val=C.BarDirectionValues.Column},new C.BarGrouping{Val=C.BarGroupingValues.Clustered}),
            "line"=>new C.LineChart(new C.Grouping{Val=C.GroupingValues.Standard}),
            _=>new C.PieChart(new C.VaryColors{Val=true})};
        string Ref(int c,bool head=false){
            var col="$"+ColumnName(c)+"$";
            return "'"+name.Replace("'","''")+"'!"+(head?col+start:col+(start+1)+":"+col+end);
        }
        for(int col=left+1;col<=right;col++){
            OpenXmlCompositeElement series=kind switch{"column"=>new C.BarChartSeries(),"line"=>new C.LineChartSeries(),_=>new C.PieChartSeries()};
            uint index=(uint)(col-left-1);
            series.Append(new C.Index{Val=index},new C.Order{Val=index},
                new C.SeriesText(new C.StringReference(new C.Formula(Ref(col,true)))),
                new C.CategoryAxisData(new C.StringReference(new C.Formula(Ref(left)))),
                new C.Values(new C.NumberReference(new C.Formula(Ref(col)))));
            group.Append(series);
        }
        plot.Append(group);
        if(kind!="pie"){
            group.Append(new C.AxisId{Val=1},new C.AxisId{Val=2});
            plot.Append(new C.CategoryAxis(new C.AxisId{Val=1},new C.Scaling(new C.Orientation{Val=C.OrientationValues.MinMax}),new C.AxisPosition{Val=C.AxisPositionValues.Bottom},new C.CrossingAxis{Val=2}),
                new C.ValueAxis(new C.AxisId{Val=2},new C.Scaling(new C.Orientation{Val=C.OrientationValues.MinMax}),new C.AxisPosition{Val=C.AxisPositionValues.Left},new C.MajorGridlines(),new C.CrossingAxis{Val=1}));
        }
        chart.Append(plot,new C.Legend(new C.LegendPosition{Val=C.LegendPositionValues.Bottom}),new C.PlotVisibleOnly{Val=true});
        cp.ChartSpace=new C.ChartSpace(chart);
        int top=root.ChildElements.Count*19;
        int x=Math.Max(right,ws.Descendants<S.Cell>().Select(c=>ColumnNumber(c.CellReference?.Value??"")).DefaultIfEmpty().Max())+1;
        if(x>16375)throw BadChange("Няма достатъчно място за графика вдясно от данните.");
        root.Append(new D.TwoCellAnchor(
            new D.FromMarker(new D.ColumnId(x.ToString()),new D.ColumnOffset("0"),new D.RowId(top.ToString()),new D.RowOffset("0")),
            new D.ToMarker(new D.ColumnId((x+4).ToString()),new D.ColumnOffset("0"),new D.RowId((top+17).ToString()),new D.RowOffset("0")),
            new D.GraphicFrame(new D.NonVisualGraphicFrameProperties(new D.NonVisualDrawingProperties{Id=id,Name="Chart "+id},new D.NonVisualGraphicFrameDrawingProperties()),
                new D.Transform(new A.Offset{X=0,Y=0},new A.Extents{Cx=0,Cy=0}),
                new A.Graphic(new A.GraphicData(new C.ChartReference{Id=drawing.GetIdOfPart(cp)}){Uri="http://schemas.openxmlformats.org/drawingml/2006/chart"})),
            new D.ClientData()));
    }
}
