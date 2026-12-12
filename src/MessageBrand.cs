using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using static Spira.Palette;

namespace Spira;

internal partial class Shell {
    const double PulseSize=.08, PulseSeconds=2, HintSeconds=10;
    readonly Stopwatch hintClock=Stopwatch.StartNew();
    Border? unreadTile;
    TextBlock? unreadText;
    Button? conversationButton;

    void ShowUnread(int count) {
        if(unreadTile==null||unreadText==null||conversationButton==null)return;
        unreadText.Text=count>0?count.ToString():"";
        unreadTile.Visibility=count>0?Visibility.Visible:Visibility.Collapsed;
        var hint=count==0?"Открыть личные сообщения":"Открыть личные сообщения · Непрочитанных "+count;
        conversationButton.ToolTip=hint;
        AutomationProperties.SetName(conversationButton,hint);
    }
    Button MessageBrand() {
        var header=new Canvas{Background=Paper,Height=70,Width=185};
        void Place(FrameworkElement element,double x,double y){
            Canvas.SetLeft(element,x);Canvas.SetTop(element,y);header.Children.Add(element);
        }
        var scale=new ScaleTransform();
        var emblem=new Grid{Width=42,Height=42,RenderTransformOrigin=new Point(.5,.5),RenderTransform=scale,Name="ChatLogo"};
        emblem.Children.Add(new Image{Source=logo});
        var glide=new TranslateTransform(-1,0);
        var glint=new LinearGradientBrush{StartPoint=new Point(0,.1),EndPoint=new Point(1,.9),RelativeTransform=glide};
        glint.GradientStops.Add(new(Color.FromArgb(0,125,179,255),.20));
        glint.GradientStops.Add(new(Color.FromArgb(86,111,153,255),.42));
        glint.GradientStops.Add(new(Color.FromArgb(153,221,240,255),.5));
        glint.GradientStops.Add(new(Color.FromArgb(86,138,117,255),.58));
        glint.GradientStops.Add(new(Color.FromArgb(0,151,121,255),.8));
        emblem.Children.Add(new Rectangle{Fill=glint,OpacityMask=new ImageBrush(logo),IsHitTestVisible=false});
        Place(emblem,19,15);
        Place(Text("SPIRA",21,null,true),72,10);
        Place(Text("0.3.2",12,Sub,true),105,40);

        // A decorative prompt only. It never indicates activity by a particular user.
        var pop=new ScaleTransform(1,1);
        var bubble=new Grid{Width=36,Height=25,Opacity=0,RenderTransform=pop,Name="ChatHint",
            RenderTransformOrigin=new Point(0,.6),IsHitTestVisible=false};
        var blue=Pair("#5948DC","#90ACFF");
        bubble.Children.Add(new Polygon{Points=new PointCollection{new(0,23),new(9,12),new(16,18)},Fill=blue});
        var dots=Row();
        dots.HorizontalAlignment=HorizontalAlignment.Center;dots.VerticalAlignment=VerticalAlignment.Center;
        var offsets=new TranslateTransform[3];
        for(int i=0;i<offsets.Length;i++){
            offsets[i]=new TranslateTransform();
            dots.Children.Add(new Ellipse{Width=4.5,Height=4.5,Fill=Paper,Margin=new Thickness(1.7,0,1.7,0),RenderTransform=offsets[i]});
        }
        var balloon=Box(dots,0,blue,10);balloon.Margin=new Thickness(2,0,0,4);bubble.Children.Add(balloon);
        Place(bubble,60,39);

        unreadText=Text("",11,Brushes.White,true);
        unreadText.TextAlignment=TextAlignment.Center;
        unreadTile=Box(unreadText,0,Hex("#D6294D"),6);
        unreadTile.MinWidth=21;unreadTile.Height=21;unreadTile.Padding=new Thickness(3,0,3,1);
        unreadTile.BorderThickness=new Thickness(1.5);unreadTile.BorderBrush=Paper;
        unreadTile.Visibility=Visibility.Collapsed;
        Place(unreadTile,7,5);

        void Animate() {
            if(!header.IsVisible||!SystemParameters.ClientAreaAnimation||SystemParameters.HighContrast){
                scale.BeginAnimation(ScaleTransform.ScaleXProperty,null);
                scale.BeginAnimation(ScaleTransform.ScaleYProperty,null);
                glide.BeginAnimation(TranslateTransform.XProperty,null);
                bubble.BeginAnimation(OpacityProperty,null);
                pop.BeginAnimation(ScaleTransform.ScaleXProperty,null);
                pop.BeginAnimation(ScaleTransform.ScaleYProperty,null);
                foreach(var dot in offsets)dot.BeginAnimation(TranslateTransform.YProperty,null);
                return;
            }
            var pulse=new DoubleAnimation(1-PulseSize,1+PulseSize,TimeSpan.FromSeconds(PulseSeconds/2)){
                AutoReverse=true,RepeatBehavior=RepeatBehavior.Forever,
                EasingFunction=new SineEase{EasingMode=EasingMode.EaseInOut}
            };
            scale.BeginAnimation(ScaleTransform.ScaleXProperty,pulse);
            scale.BeginAnimation(ScaleTransform.ScaleYProperty,pulse);
            glide.BeginAnimation(TranslateTransform.XProperty,new DoubleAnimation(-1,1,TimeSpan.FromSeconds(PulseSeconds)){
                RepeatBehavior=RepeatBehavior.Forever
            });
            // Keep the cadence when navigation rebuilds this control.
            double start=HintSeconds-hintClock.Elapsed.TotalSeconds%HintSeconds;
            DoubleAnimationUsingKeyFrames Loop(params (double second,double value)[] points) {
                var curve=new DoubleAnimationUsingKeyFrames{BeginTime=TimeSpan.FromSeconds(start),
                    Duration=TimeSpan.FromSeconds(HintSeconds),RepeatBehavior=RepeatBehavior.Forever};
                foreach(var (second,value) in points)
                    curve.KeyFrames.Add(new LinearDoubleKeyFrame(value,KeyTime.FromTimeSpan(TimeSpan.FromSeconds(second))));
                return curve;
            }
            bubble.BeginAnimation(OpacityProperty,Loop((0,0),(.21,1),(2.55,1),(2.9,0)));
            var bounce=Loop((0,.6),(.22,1.07),(.34,1),(2.55,1),(2.9,.78));
            pop.BeginAnimation(ScaleTransform.ScaleXProperty,bounce);
            pop.BeginAnimation(ScaleTransform.ScaleYProperty,bounce);
            for(int i=0;i<offsets.Length;i++){
                double t=.24+.13*i;
                offsets[i].BeginAnimation(TranslateTransform.YProperty,Loop(
                    (t,0),(t+.15,-2.8),(t+.30,0),(t+.75,0),(t+.90,-2.8),(t+1.05,0),
                    (t+1.50,0),(t+1.65,-2.8),(t+1.80,0)));
            }
        }
        header.IsVisibleChanged+=(_,_)=>Animate();
        conversationButton=Click(header,()=>OpenChat(),"Открыть личные сообщения");
        return conversationButton;
    }
}
