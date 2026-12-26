using System.Globalization;
using System.Text.RegularExpressions;
using S=DocumentFormat.OpenXml.Spreadsheet;

partial class Pilot {
    // Only numeric expressions and local A1 references. Never hand arbitrary model output to Excel.
    sealed class NumericFormula {
        readonly string source;
        readonly string target;
        readonly Func<string,double?> read;
        int pos,depth;
        public bool EmptyResult {get;private set;}
        public NumericFormula(string value,string cell,Func<string,double?> lookup){
            source=value.Trim().ToUpperInvariant().Replace(';',',');
            if(source.StartsWith('='))source=source[1..];
            target=cell;read=lookup;
        }
        public string Text=>source;
        Exception Invalid()=>BadChange("Невалидна формула в "+target+" около знак "+(pos+1)+". Използвай локални клетки и разрешените функции.");
        void Space(){while(pos<source.Length&&source[pos]==' ')pos++;}
        bool Eat(string token){
            Space();
            if(!source.AsSpan(pos).StartsWith(token,StringComparison.Ordinal))return false;
            pos+=token.Length;return true;
        }
        public double Parse(){
            if(source.Length is 0 or >1024)throw Invalid();
            double value=Expression();Space();
            if(pos!=source.Length)throw Invalid();
            return value;
        }
        double Expression(){
            if(++depth>24)throw Invalid();
            double a=Sum();
            foreach(var sign in new[]{"<>","<=",">=","=","<",">"}){
                if(!Eat(sign))continue;
                double b=Sum();
                a=(sign switch{"<>"=>a!=b,"<="=>a<=b,">="=>a>=b,"="=>a==b,"<"=>a<b,_=>a>b})?1:0;break;
            }
            depth--;return a;
        }
        double Sum(){
            double x=Product();
            while(true){if(Eat("+"))x+=Product();else if(Eat("-"))x-=Product();else return x;}
        }
        double Product(){
            double x=Atom();
            while(true){if(Eat("*"))x*=Atom();else if(Eat("/")){double y=Atom();x=y==0?double.NaN:x/y;}else return x;}
        }
        string Token(string pattern){
            Space();var m=Regex.Match(source[pos..],"^"+pattern,RegexOptions.CultureInvariant);
            pos+=m.Length;return m.Value;
        }
        (int col,int row,string key)? Reference(){
            var key=Token(@"[$]?[A-Z]{1,3}[$]?[1-9][0-9]{0,6}").Replace("$","");
            if(key=="")return null;
            int c=ColumnNumber(key),r=int.Parse(key.TrimStart("ABCDEFGHIJKLMNOPQRSTUVWXYZ".ToCharArray()));
            if(c>16384||r>1048576||key==target)throw Invalid();
            return(c,r,key);
        }
        double Atom(){
            double sign=Eat("-")?-1:1,x;
            if(Eat("(")){x=Expression();if(!Eat(")"))throw Invalid();}
            else if(Reference() is {} cell)x=read(cell.key)??0;
            else if(Token(@"[0-9]+(?:\.[0-9]+)?") is {Length:>0} n)x=double.Parse(n,CultureInfo.InvariantCulture);
            else{
                string fn=Token("[A-Z]+");
                if(!Eat("("))throw Invalid();
                if(fn is "SUM" or "MIN" or "MAX" or "COUNT" or "AVERAGE"){
                    var a=Reference()??throw Invalid();
                    if(!Eat(":"))throw Invalid();
                    var b=Reference()??throw Invalid();
                    if(b.col<a.col||b.row<a.row||(long)(b.col-a.col+1)*(b.row-a.row+1)>100000)throw Invalid();
                    int count=0;double sum=0,min=double.PositiveInfinity,max=double.NegativeInfinity;
                    for(int i=a.col;i<=b.col;i++)for(int j=a.row;j<=b.row;j++){
                        string key=ColumnName(i)+j;
                        if(key==target)throw Invalid();
                        if(read(key) is not double v)continue;
                        count++;sum+=v;min=Math.Min(min,v);max=Math.Max(max,v);
                    }
                    x=fn switch{"COUNT"=>count,"MIN"=>count==0?0:min,"MAX"=>count==0?0:max,"AVERAGE"=>count==0?double.NaN:sum/count,_=>sum};
                }else if(fn=="ABS")x=Math.Abs(Expression());
                else if(fn=="ROUND"){
                    x=Expression();if(!Eat(","))throw Invalid();
                    if(!int.TryParse(Token("[0-9]+"),out var digits)||digits>15)throw Invalid();
                    x=Math.Round(x,digits,MidpointRounding.AwayFromZero);
                }else if(fn=="IF"){
                    double condition=Expression();if(!Eat(","))throw Invalid();
                    bool emptyYes=Eat("\"\"");
                    double yes=emptyYes?double.NaN:Expression();if(!Eat(","))throw Invalid();
                    bool emptyNo=Eat("\"\"");
                    double no=emptyNo?double.NaN:Expression();
                    if(double.IsFinite(condition)&&(condition!=0?emptyYes:emptyNo))EmptyResult=true;
                    x=!double.IsFinite(condition)?double.NaN:condition!=0?yes:no;
                }else throw Invalid();
                if(!Eat(")"))throw Invalid();
            }
            return sign*x/(Eat("%")?100:1);
        }
    }

    static void RefreshNumbers(S.Worksheet ws,HashSet<S.Cell> changed){
        var cells=ws.Descendants<S.Cell>().Where(c=>c.CellReference!=null).ToDictionary(c=>c.CellReference!.Value!);
        var visiting=new HashSet<string>();
        var done=new Dictionary<string,double?>();
        int budget=1000000;
        double? Read(string key){
            if(--budget<0)throw BadChange("Твърде много зависимости във формулите.");
            if(done.TryGetValue(key,out var result))return result;
            if(!cells.TryGetValue(key,out var c))return null;
            if(c.CellFormula==null)return (c.DataType==null||c.DataType.Value==S.CellValues.Number)&&double.TryParse(c.CellValue?.Text,NumberStyles.Float,CultureInfo.InvariantCulture,out double n)?n:null;
            if(visiting.Count>100||!visiting.Add(key))throw new InvalidOperationException("Циклична или прекалено дълга зависимост в "+key);
            try{
                var formula=new NumericFormula(c.CellFormula.Text,key,Read);
                double number=formula.Parse();
                if(changed.Contains(c)){
                    if(!double.IsFinite(number)&&!formula.EmptyResult)throw BadChange("Не мога да изчисля "+key+". Провери делението на нула и изходните стойности.");
                    c.CellFormula.Text=formula.Text;
                }
                if(double.IsFinite(number)){
                    c.CellValue=new S.CellValue(number);c.DataType=S.CellValues.Number;
                }
                return done[key]=number;
            }catch(InvalidDataException) when(!changed.Contains(c)&&budget>=0){return done[key]=double.NaN;}
            finally{visiting.Remove(key);}
        }
        foreach(var c in cells.Values.Where(c=>c.CellFormula!=null))c.CellValue=null;
        try{
            foreach(var c in cells.Values.Where(c=>c.CellFormula!=null))Read(c.CellReference!.Value!);
        }catch(InvalidOperationException e){throw BadChange(e.Message);}
    }
}
