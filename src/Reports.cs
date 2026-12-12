using System.IO.Compression;
using System.Xml.Linq;
using PdfSharp.Drawing;
using PdfSharp.Pdf;

namespace Spira;

internal static class Reports {
    public static void Write(string file,Sheet[] sheets){
        if(sheets.Length<1)throw new InvalidDataException("Выберите разделы для выгрузки.");
        string tmp=file+"."+Guid.NewGuid().ToString("N")+".tmp";
        try{
            switch(Path.GetExtension(file).ToLowerInvariant()){
                case ".json":
                    var report=new{schema="spira.local/1",version="0.3.2",created=DateTimeOffset.Now,
                        sections=sheets.Select(s=>new{title=s.Name,note=s.Note,columns=s.Headers,rows=s.Rows})};
                    File.WriteAllText(tmp,JsonSerializer.Serialize(report,new JsonSerializerOptions{WriteIndented=true,Encoder=System.Text.Encodings.Web.JavaScriptEncoder.Create(System.Text.Unicode.UnicodeRanges.All)}),new UTF8Encoding(false));break;
                case ".xlsx":Excel(tmp,sheets);break;
                case ".pdf":Pdf(tmp,sheets);break;
                default:throw new InvalidDataException("Выберите PDF, XLSX или JSON.");
            }
            File.Move(tmp,file,true);
        }finally{if(File.Exists(tmp))File.Delete(tmp);}
    }
    static void Excel(string file,Sheet[] sheets){
        using var zip=ZipFile.Open(file,ZipArchiveMode.Create);
        void Add(string name,XElement doc){
            using var stream=zip.CreateEntry(name).Open();doc.Save(stream,SaveOptions.DisableFormatting);
        }
        XNamespace main="http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        XNamespace pkg="http://schemas.openxmlformats.org/package/2006/relationships";
        XNamespace rel="http://schemas.openxmlformats.org/officeDocument/2006/relationships";
        XNamespace ct="http://schemas.openxmlformats.org/package/2006/content-types";
        XElement R(int i,string type,string target)=>new(pkg+"Relationship",new XAttribute("Id","rId"+i),new XAttribute("Type",rel.NamespaceName+"/"+type),new XAttribute("Target",target));
        XElement Type(string path,string media)=>new(ct+"Override",new XAttribute("PartName","/xl/"+path),new XAttribute("ContentType","application/vnd.openxmlformats-officedocument.spreadsheetml."+media+"+xml"));
        var types=new XElement(ct+"Types",
            new XElement(ct+"Default",new XAttribute("Extension","rels"),new XAttribute("ContentType","application/vnd.openxmlformats-package.relationships+xml")),
            new XElement(ct+"Default",new XAttribute("Extension","xml"),new XAttribute("ContentType","application/xml")),
            Type("workbook.xml","sheet.main"),Type("styles.xml","styles"));
        Add("_rels/.rels",new XElement(pkg+"Relationships",R(1,"officeDocument","xl/workbook.xml")));
        var relations=new XElement(pkg+"Relationships",R(sheets.Length+1,"styles","styles.xml"));
        var tabs=new XElement(main+"sheets");
        for(int i=1;i<=sheets.Length;i++){
            var s=sheets[i-1];string path=$"worksheets/sheet{i}.xml";
            types.Add(Type(path,"worksheet"));relations.Add(R(i,"worksheet",path));
            tabs.Add(new XElement(main+"sheet",new XAttribute("name",s.Name),new XAttribute("sheetId",i),new XAttribute(rel+"id","rId"+i)));
            var columns=new XElement(main+"cols");
            for(int j=1;j<=s.Headers.Length;j++){
                int width=Math.Clamp(s.Rows.Select(row=>row[j-1].Length).Append(s.Headers[j-1].Length).Max()+5,17,68);
                columns.Add(new XElement(main+"col",new XAttribute("min",j),new XAttribute("max",j),new XAttribute("width",width),new XAttribute("customWidth",1)));
            }
            var data=new XElement(main+"sheetData");int index=0;
            foreach(string[] row in s.Rows.Prepend(s.Headers)){
                index++;
                var line=new XElement(main+"row",new XAttribute("r",index));
                for(int j=0;j<row.Length;j++){
                    var value=new string(row[j].Where(System.Xml.XmlConvert.IsXmlChar).Take(32767).ToArray());
                    // Write literals, including values starting with =, +, - or @.
                    line.Add(new XElement(main+"c",new XAttribute("r",$"{(char)('A'+j)}{index}"),new XAttribute("t","inlineStr"),new XAttribute("s",index==1?1:0),
                        new XElement(main+"is",new XElement(main+"t",new XAttribute(XNamespace.Xml+"space","preserve"),value))));
                }
                data.Add(line);
            }
            var view=new XElement(main+"sheetViews",new XElement(main+"sheetView",new XAttribute("workbookViewId",0),
                new XElement(main+"pane",new XAttribute("ySplit",1),new XAttribute("topLeftCell","A2"),new XAttribute("activePane","bottomLeft"),new XAttribute("state","frozen"))));
            Add("xl/"+path,new XElement(main+"worksheet",view,columns,data,new XElement(main+"autoFilter",new XAttribute("ref",$"A1:{(char)('A'+s.Headers.Length-1)}{index}"))));
        }
        Add("xl/styles.xml",XElement.Parse("""
            <styleSheet xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main">
             <fonts count="2"><font><sz val="11"/><name val="Segoe UI"/></font><font><b/><color rgb="FFFFFFFF"/><sz val="11"/><name val="Segoe UI"/></font></fonts>
             <fills count="3"><fill><patternFill patternType="none"/></fill><fill><patternFill patternType="gray125"/></fill><fill><patternFill patternType="solid"><fgColor rgb="FF312B70"/><bgColor indexed="64"/></patternFill></fill></fills>
             <borders count="1"><border><left/><right/><top/><bottom/><diagonal/></border></borders>
             <cellStyleXfs count="1"><xf numFmtId="0" fontId="0" fillId="0" borderId="0"/></cellStyleXfs>
             <cellXfs count="2"><xf numFmtId="0" fontId="0" fillId="0" borderId="0" xfId="0"><alignment vertical="center" wrapText="1"/></xf><xf numFmtId="0" fontId="1" fillId="2" borderId="0" xfId="0" applyFont="1" applyFill="1"/></cellXfs>
             <cellStyles count="1"><cellStyle name="Normal" xfId="0" builtinId="0"/></cellStyles>
            </styleSheet>
            """));
        Add("xl/_rels/workbook.xml.rels",relations);
        Add("xl/workbook.xml",new XElement(main+"workbook",new XAttribute(XNamespace.Xmlns+"r",rel),tabs));
        Add("[Content_Types].xml",types);
    }
    static void Pdf(string file,Sheet[] sheets){
        using var pdf=new PdfDocument();
        pdf.Info.Title="Spira · Диагностика";pdf.Info.Author="Spira";
        var body=new XFont("Segoe UI",9,XFontStyleEx.Regular,new XPdfFontOptions(PdfFontEncoding.Unicode));
        var strong=new XFont("Segoe UI",9,XFontStyleEx.Bold,new XPdfFontOptions(PdfFontEncoding.Unicode));
        var title=new XFont("Segoe UI",18,XFontStyleEx.Bold,new XPdfFontOptions(PdfFontEncoding.Unicode));
        var ink=new XSolidBrush(XColor.FromArgb(25,36,64));
        var lilac=new XSolidBrush(XColor.FromArgb(240,240,253));
        var accent=new XSolidBrush(XColor.FromArgb(74,61,175));
        var time=DateTime.Now.ToString("dd.MM.yyyy   HH:mm");
        XGraphics? g=null;
        foreach(var sheet in sheets){
            double y=0;
            double[] weights=sheet.Headers.Length switch{2=>[30,70],3=>[39,37,24],4=>[38,23,19,20],5 when sheet.Headers[0].StartsWith("Источник")=>[24,16,6,12,42],5=>[29,16,22,18,15],_=>[26,13,16,19,11,15]};
            double[] widths=weights.Select(v=>v*7.82).ToArray();
            List<string> Wrap(string value,double max){
                var lines=new List<string>();
                string rest=value.Replace('\r',' ').Replace('\n',' ').Trim();
                while(rest.Length>0){
                    int len=Math.Min(rest.Length,200);
                    if(g!.MeasureString(rest[..len],body).Width>max){
                        int lo=1,hi=len;
                        while(lo+1<hi){
                            int mid=(lo+hi)/2;
                            if(g.MeasureString(rest[..mid],body).Width>max)hi=mid;else lo=mid;
                        }
                        len=lo;
                        int cut=rest.LastIndexOf(' ',len-1,len);
                        if(cut>len/2)len=cut;
                    }
                    if(len>1&&char.IsHighSurrogate(rest[len-1]))len--;
                    lines.Add(rest[..len]);rest=rest[len..].TrimStart();
                }
                if(lines.Count==0)lines.Add("—");
                return lines;
            }
            void Page(){
                g?.Dispose();
                var p=pdf.AddPage();p.Size=PdfSharp.PageSize.A4;p.Orientation=PdfSharp.PageOrientation.Landscape;
                g=XGraphics.FromPdfPage(p);
                g.DrawString("SPIRA     /     0.3.2",strong,accent,30,30);
                g.DrawString(time,body,ink,706,30);
                g.DrawString(sheet.Name,title,ink,30,61);
                y=81;
                foreach(var line in Wrap(sheet.Note,774)){g.DrawString(line,body,ink,30,y);y+=12;}
                y+=6;g.DrawRectangle(accent,30,y,782,24);
                double x=37;
                for(int k=0;k<sheet.Headers.Length;k++){g.DrawString(sheet.Headers[k],strong,XBrushes.White,x,y+15);x+=widths[k];}
                y+=24;
                g.DrawString($"Локальный отчёт    /    {sheet.Rows.Count} записей",body,ink,30,572);
                g.DrawString("Стр. "+pdf.PageCount,strong,accent,760,572);
            }
            Page();
            int rowNumber=0;
            foreach(var row in sheet.Rows){
                var lines=row.Select((s,i)=>Wrap(s,widths[i]-14)).ToArray();
                int total=lines.Max(l=>l.Count);int first=0;
                while(first<total){
                    if(y+Math.Min(total-first,32)*12+10>550)Page();
                    int take=Math.Min(total-first,Math.Max(1,(int)((550-y-10)/12)));
                    double height=take*12+10;
                    if(rowNumber%2==0)g!.DrawRectangle(lilac,30,y,782,height);
                    double x=37;
                    for(int i=0;i<lines.Length;i++){
                        for(int j=first;j<Math.Min(lines[i].Count,first+take);j++)g!.DrawString(lines[i][j],body,ink,x,y+14+(j-first)*12);
                        x+=widths[i];
                    }
                    first+=take;y+=height;
                }
                rowNumber++;
            }
            if(sheet.Rows.Count==0)g!.DrawString("Нет записей.",body,ink,37,y+18);
        }
        g?.Dispose();pdf.Save(file);
    }
}
