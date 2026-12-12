#if QA
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;

namespace Spira;

internal partial class Shell {
    static void Picture(FrameworkElement view,string name,int zoom){
        view.UpdateLayout();
        var bitmap=new RenderTargetBitmap((int)Math.Ceiling(view.ActualWidth*zoom),
            (int)Math.Ceiling(view.ActualHeight*zoom),96*zoom,96*zoom,PixelFormats.Pbgra32);
        bitmap.Render(view);var png=new PngBitmapEncoder();png.Frames.Add(BitmapFrame.Create(bitmap));
        using var stream=File.Create(name);png.Save(stream);
    }
    void TestLogo(Action<int> pump) {
        var brand=(Canvas)conversationButton!.Content;
        var emblem=(Grid)brand.Children[0];
        var hint=(Grid)brand.Children[3];
        var zoom=(ScaleTransform)emblem.RenderTransform;
        var shimmer=(TranslateTransform)((Rectangle)emblem.Children[1]).Fill.RelativeTransform;
        bool motion=SystemParameters.ClientAreaAnimation&&!SystemParameters.HighContrast;
        SelfTest.Check(zoom.HasAnimatedProperties==motion&&shimmer.HasAnimatedProperties==motion,
            "Emblem motion and Windows animation setting");
        primary!.Log.Read(ChatLab.Staff);secondary!.Log.Read(ChatLab.Admin);UpdateUnread();
        SelfTest.Check(unreadTile!.Visibility==Visibility.Collapsed,"No badge at zero");
        for(int i=1;i<=3;i++){
            primary.Log.Append(new("message","it2",Guid.NewGuid(),"QA"),false,null);
            UpdateUnread();
            SelfTest.Check(unreadTile.IsVisible&&unreadText!.Text==i.ToString(),"Unread badge "+i);
        }
        SelfTest.Check(Canvas.GetTop(unreadTile)<Canvas.GetTop(emblem)&&Canvas.GetLeft(unreadTile)<Canvas.GetLeft(emblem),
            "Badge at top left");
        var clock=Stopwatch.StartNew();
        double min=10,max=0,lightMin=2,lightMax=-2;
        bool bubbleSeen=false;
        while(motion&&clock.Elapsed.TotalSeconds<13.5&&(!bubbleSeen||clock.Elapsed.TotalSeconds<2.25)) {
            pump(45);
            min=Math.Min(min,zoom.ScaleX);max=Math.Max(max,zoom.ScaleX);
            lightMin=Math.Min(lightMin,shimmer.X);lightMax=Math.Max(lightMax,shimmer.X);
            if(!bubbleSeen&&hint.Opacity>.99){
                bubbleSeen=true;
                pump(170);
                Picture(brand,"Chat-Logo.png",3);
            }
        }
        if(!motion)Picture(brand,"Chat-Logo.png",3);
        SelfTest.Check(!motion||(min<.93&&max>1.07&&min>.91&&max<1.09&&PulseSeconds==2),
            "Two-second heartbeat reaches both 8 percent limits");
        SelfTest.Check(!motion||(lightMin<-.8&&lightMax>.8),"Light crosses emblem");
        SelfTest.Check(!motion||(bubbleSeen&&Canvas.GetLeft(hint)>Canvas.GetLeft(emblem)&&HintSeconds==10),
            "Animated chat hint to right within cycle");
        primary.Log.Read("it2");UpdateUnread();
        SelfTest.Check(!unreadTile.IsVisible,"Read clears badge");
        primary.Log.Clear("it2");
    }
    internal sealed partial class ChatWindow {
        internal void ReactForTest(int index,string symbol)=>ChooseReaction(client.Log.History(selected!)[index],symbol);
        internal void TestPicker(Action<int> pump){
            var row=client.Log.History(selected!)[1];
            var bar=(StackPanel)ReactionBar(row);
            var picker=ReactionChoices(row);
            picker.Measure(new Size(400,100));picker.Arrange(new Rect(picker.DesiredSize));picker.UpdateLayout();
            Picture(picker,"Chat-Reactions.png",2);
            var buttons=((StackPanel)((Border)picker).Child).Children.OfType<Button>().ToList();
            SelfTest.Check(buttons.Count==8&&buttons.Select(AutomationProperties.GetName).Distinct().Count()==8&&
                picker.ActualWidth<=360&&bar.Children.Count==1,"Eight distinct and accessible reaction buttons");
            static IEnumerable<Button> Buttons(DependencyObject view){
                if(view is Button b)yield return b;
                for(int i=0;i<VisualTreeHelper.GetChildrenCount(view);i++)
                    foreach(var nested in Buttons(VisualTreeHelper.GetChild(view,i)))yield return nested;
            }
            var actual=Buttons(messages).Single(b=>AutomationProperties.GetAutomationId(b)=="reactions-"+row.Id.ToString("N"));
            actual.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
            var popup=reactions!;
            var left=actual.TranslatePoint(new Point(),this).X+popup.HorizontalOffset;
            SelfTest.Check(popup.IsOpen&&left>=10&&left+picker.DesiredSize.Width<=((FrameworkElement)Content).ActualWidth-10,
                "Right-hand message opens a picker within the chat width");
            popup.IsOpen=false;
            void ClickChoice(int index) {
                var panel=(Border)ReactionChoices(client.Log.History(selected!)[1]);
                var key=(Button)((StackPanel)panel.Child).Children[index];
                key.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
                pump(140);
            }
            ClickChoice(0);
            SelfTest.Check(client.Log.History(selected!)[1].OwnReaction=="👍","Picker sets reaction");
            ClickChoice(1);
            SelfTest.Check(client.Log.History(selected!)[1].OwnReaction=="❤️","Picker replaces reaction");
            ClickChoice(1);
            SelfTest.Check(client.Log.History(selected!)[1].OwnReaction=="","Picker removes reaction");
            var matched=(StackPanel)ReactionBar(row with{OwnReaction="🔥",PeerReaction="🔥"});
            var separate=(StackPanel)ReactionBar(row with{OwnReaction="🔥",PeerReaction="👍"});
            SelfTest.Check(matched.Children.Count==2&&separate.Children.Count==3,"Equal reactions merged, distinct ones shown separately");
        }
    }
}
#endif
