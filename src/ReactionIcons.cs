using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Spira;

// Small, scalable local glyphs keep the same colors on Windows 10 and Windows 11.
// The wire and SQLite use the standard Unicode symbols, never these drawings.
internal static class ReactionIcons {
    static readonly Dictionary<string,DrawingImage> graphics=new();
    public static Image Icon(string symbol,int side) {
        if(!graphics.TryGetValue(symbol,out var source)){
            var shape=new DrawingGroup();
            using(var dc=shape.Open())Draw(dc,symbol);
            source=new DrawingImage(shape);source.Freeze();graphics.Add(symbol,source);
        }
        return new Image{Source=source,Width=side,Height=side,Stretch=Stretch.Uniform};
    }
    static void Draw(DrawingContext dc,string symbol){
        var ink=Palette.Hex("#45291F");
        var blue=Palette.Hex("#42B3FF");
        var golden=new LinearGradientBrush(Palette.Hex("#FFE979").Color,Palette.Hex("#FFB41F").Color,90);
        void Fill(Brush fill,string path)=>dc.DrawGeometry(fill,null,Geometry.Parse(path));
        void Stroke(string path,double width=2.1)=>dc.DrawGeometry(null,new Pen(ink,width){
            StartLineCap=PenLineCap.Round,EndLineCap=PenLineCap.Round,LineJoin=PenLineJoin.Round
        },Geometry.Parse(path));
        void Oval(Brush b,double x,double y,double w,double h)=>dc.DrawEllipse(b,null,new Point(x,y),w,h);
        dc.DrawRectangle(Brushes.Transparent,null,new Rect(0,0,32,32));
        switch(symbol){
            case "❤️":
                Fill(new LinearGradientBrush(Palette.Hex("#FF6281").Color,Palette.Hex("#E62142").Color,90),
                    "M16,29 C10,24 1,18 1,10 C1,1 12,0 16,7 C20,0 31,1 31,10 C31,18 22,24 16,29 Z");
                Fill(Palette.Hex("#FFABBA"),"M5,12 Q4,5 11,6 Q7,7 5,12 Z");
                return;
            case "👍":case "👎":
                if(symbol=="👎")dc.PushTransform(new RotateTransform(180,16,16));
                Fill(Palette.Hex("#458BF1"),"M2,13 Q2,12 3,12 L8,12 L8,29 L3,29 Q2,29 2,28 Z");
                Fill(golden,"M10,13 Q16,8 16,3 Q16,0 19,2 Q23,4 20,12 L27,12 C32,12 31,17 29,18 Q31,21 28,23 Q29,26 26,27 Q26,30 22,30 L15,30 Q11,30 10,28 Z");
                Oval(Brushes.White,5,26,1,1);
                if(symbol=="👎")dc.Pop();
                return;
            case "🔥":
                Fill(new LinearGradientBrush(Palette.Hex("#FF5129").Color,Palette.Hex("#FF971B").Color,90),
                    "M16,31 C3,31 0,17 8,9 C8,14 10,14 11,15 Q16,9 14,1 Q24,5 23,15 Q26,13 26,10 C35,25 24,31 16,31 Z");
                Fill(Palette.Hex("#FFE656"),"M16,31 C8,30 10,22 14,18 Q13,22 16,22 Q19,20 18,14 C25,23 23,30 16,31 Z");
                return;
        }
        Oval(symbol=="😡"?new LinearGradientBrush(Palette.Hex("#FF584A").Color,Palette.Hex("#FFB339").Color,90):golden,16,16,14.7,14.7);
        if(symbol=="😂"){
            Stroke("M6,14 Q9,9 12,14 M20,14 Q23,9 26,14");
            Fill(ink,"M6,17 Q16,19 26,17 C24,30 8,30 6,17 Z");
            Fill(Brushes.White,"M8,17.4 Q16,18.6 24,17.4 L23,20 L9,20 Z");
            Fill(Palette.Hex("#F97378"),"M11,25 Q16,21 21,25 Q16,29 11,25 Z");
            Fill(blue,"M6,14 Q-3,17 1,21 Q5,24 6,14 Z M26,14 Q35,17 31,21 Q27,24 26,14 Z");
            return;
        }
        Oval(ink,10.6,14,1.8,2.4);Oval(ink,21.4,14,1.8,2.4);
        if(symbol=="😮"){
            Stroke("M7,9 Q10,6 13,8 M19,8 Q22,6 25,9",1.65);
            Oval(ink,16,22,3.8,4.7);return;
        }
        Stroke("M10,24 Q16,18 22,24");
        if(symbol=="😢"){
            Stroke("M6,10 Q10,10 12,7 M20,7 Q22,10 26,10",1.7);
            Fill(blue,"M6,15 C4,18 0,23 6,24 C12,23 8,18 6,15 Z");
        }else Stroke("M6,9 L13,13 M19,13 L26,9",2.5);
    }
}
