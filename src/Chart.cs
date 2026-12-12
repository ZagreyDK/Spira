using System.Windows;
using System.Windows.Media;
using System.Windows.Input;
using System.Globalization;
namespace Spira;

internal static class Palette {
    public static bool Dark;
    public static SolidColorBrush Hex(string color){
        var b=new SolidColorBrush((Color)ColorConverter.ConvertFromString(color));b.Freeze();return b;
    }
    public static SolidColorBrush Pair(string day,string night)=>Hex(Dark?night:day);
    public static Brush Paper=>Pair("#FFFFFF","#101E3A");
    public static Brush Bg=>Pair("#F2F3F9","#070F22");
    public static Brush Text=>Pair("#22283D","#F1F5FF");
    public static Brush Sub=>Pair("#626A80","#ABBEDC");
    public static Brush Edge=>Pair("#E5E8F2","#243554");
    public static Brush Main=>Pair("#5948DC","#9BBAFF");
    public static Brush Soft=>Pair("#F0EFFF","#1D3560");
    public static Brush Hot=>Pair("#DD7219","#FFAD5C");
    public static Brush Good=>Pair("#08856D","#58DABB");
    public static Brush Tint(int id)=>Hex((Dark?new[]{"#86ADFF","#55D7BE","#B59AFF","#FFB975"}:new[]{"#6452DF","#128979","#4287DB","#CA721F"})[id%4]);
}
internal sealed class HistoryChart : FrameworkElement {
    readonly int metric; readonly List<Peak> data; readonly long from,until;
    readonly Action<long> clicked;
    readonly string unit;
    int hover=-1;
    public HistoryChart(List<Peak> samples,int k,long a,long b,string unit,Action<long> onClick){
        Height=160;metric=k;from=a;until=b;clicked=onClick;this.unit=unit;
        data=samples.Where(p=>p.Value.HasValue).ToList();
        MouseLeave+=(_,_)=>{hover=-1;InvalidateVisual();};
        MouseMove+=(_,e)=>{
            double target=e.GetPosition(this).X;
            int idx=data.FindIndex(p=>Math.Abs(X(p.Time)-target)<Math.Max(5,WidthBar/2));
            if(idx==hover)return;hover=idx;Cursor=idx>=0?Cursors.Hand:Cursors.Arrow;InvalidateVisual();
        };
        MouseLeftButtonUp+=(_,_)=>{if(hover>=0)clicked(data[hover].Time);};
    }
    double Axis(long t)=>52+(ActualWidth-65)*(t-from)/(until-from);
    double X(long t){
        long step=(until-from+64)/64;
        return Axis(Math.Min(until,from+((t-from)/step)*step+step/2));
    }
    double WidthBar=>Math.Max(2,Math.Min(12,(ActualWidth-65)/64*.73));
    protected override void OnRender(DrawingContext d){
        base.OnRender(d);
        if(ActualWidth<140)return;
        d.DrawRectangle(Brushes.Transparent,null,new Rect(RenderSize));
        var dpi=VisualTreeHelper.GetDpi(this).PixelsPerDip;
        void Label(string s,double x,double y,Brush b,bool strong=false,int align=0){
            var txt=new FormattedText(s,CultureInfo.CurrentCulture,FlowDirection.LeftToRight,
                new Typeface(strong?"Segoe UI Semibold":"Segoe UI"),12,b,dpi);
            double off=align==1?txt.Width/2:align==2?txt.Width:0;
            d.DrawText(txt,new Point(x-off,y));
        }
        var high=data.Max(p=>p.Value)??0;
        double max=metric<5?100:Math.Max(1,Math.Ceiling(high*1.1));
        string suffix=metric<=3?"%":"";
        for(int i=0;i<3;i++){
            double y=22+55*i;
            Label((max*(2-i)/2).ToString("0.#")+suffix,0,y-9,Palette.Sub);
            d.DrawLine(new Pen(Palette.Edge,1),new Point(47,y),new Point(ActualWidth-6,y));
        }
        int marks=ActualWidth>470?4:2;
        for(int i=0;i<=marks;i++){
            long time=from+(until-from)*i/marks;
            Label(Paths.At(time).ToString(until-from>86400?"dd MMM":"HH:mm"),Axis(time),141,Palette.Sub,false,i==0?0:i==marks?2:1);
        }
        if(data.Count==0){
            Label("Нет замеров за этот период",ActualWidth/2+15,86,Palette.Sub,false,1);return;
        }
        int active=hover>=0?hover:data.FindLastIndex(p=>p.Value==high);
        for(int i=0;i<data.Count;i++){
            var p=data[i];
            double h=Math.Clamp((p.Value??0)/max*110,2,110);
            var activeBar=active==i;
            var brush=activeBar?Palette.Hot:Palette.Tint(metric);
            d.PushOpacity(activeBar?1:.72);
            d.DrawRoundedRectangle(brush,null,new Rect(X(p.Time)-WidthBar/2,132-h,WidthBar,h),2.5,2.5);
            d.Pop();
        }
        var s=data[active];
        var text=$"{Paths.At(s.Time):dd.MM HH:mm}    ·    {s.Value:N1} {unit}";
        double width=unit.Length>2?191:166;
        double start=Math.Max(0,Math.Min(ActualWidth-width,X(s.Time)-width/2));
        d.DrawRoundedRectangle(Palette.Pair("#282254","#CADCFF"),null,new Rect(start,0,width,23),6,6);
        Label(text,start+width/2,3,Palette.Pair("#FFFFFF","#091737"),true,1);
    }
}
