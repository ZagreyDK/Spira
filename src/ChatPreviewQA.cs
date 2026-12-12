#if QA
using System.Windows;
using System.Windows.Controls;
using System.Windows.Automation;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Spira;

internal partial class Shell {
    internal void ChatPreview(Action<int> pump) {
        PrepareLab();
        for(int i=0;i<60&&primary?.People.Any(p=>p.Online)!=true;i++)pump(100);
        SelfTest.Check(primary!.Connected&&secondary!.Connected,"Both test profiles connected in desktop app");
        var user=secondary!;
        ChatWindow OpenTest(bool employee) {
            var w=new ChatWindow(this,employee?user:primary,employee,true,true) {
                WindowStartupLocation=WindowStartupLocation.Manual,Left=-2600,Top=15,ShowInTaskbar=false,ShowActivated=false
            };
            w.Show();return w;
        }
        mainChat=OpenTest(false);staffChat=OpenTest(true);
        var report=SupportReport(last);
        SelfTest.Check(report.Contains(Environment.MachineName)&&report.Contains("Аномалии")&&report.Contains("События Windows")&&!report.Contains("TestApp"),"Diagnostic preview, no process list");
        user.Queue(ChatLab.Admin,"Добрый день! В 1С не открывается отчёт за ноябрь.");
        pump(360);
        mainChat.Type("Добрый день! Пришлите, пожалуйста, диагностику по кнопке под сообщением.");
        pump(300);
        staffChat.Type("Готово, прикрепила.",new("Spira-Report-demo.txt",Encoding.UTF8.GetBytes("Пример диагностической сводки")));
        pump(420);
        SelfTest.Check(primary.Log.History(ChatLab.Staff).Count==3&&user.Log.History(ChatLab.Admin).Count==3,"Send and receive from both chat windows");
        mainChat.TestPicker(pump);
        staffChat.ReactForTest(1,"👍");
        for(int i=0;i<80&&primary.Log.History(ChatLab.Staff)[1].PeerReaction!="👍";i++)pump(50);
        SelfTest.Check(primary.Log.History(ChatLab.Staff)[1].PeerReaction=="👍","WPF reaction reaches the other desktop window");
        mainChat.ReactForTest(2,"❤️");
        for(int i=0;i<80&&user.Log.History(ChatLab.Admin)[2].PeerReaction!="❤️";i++)pump(50);
        SelfTest.Check(user.Log.History(ChatLab.Admin)[2].PeerReaction=="❤️","Reaction received on attachment");
        TestLogo(pump);
        mainChat.CheckActions(pump,"light",true);
        mainChat.Capture("Chat-Light.png",pump);
        mainChat.ShowDirectoryTest(pump);
        Palette.Dark=true;staffChat.Theme();staffChat.CheckActions(pump,"dark",false);
        staffChat.Capture("Chat-Dark.png",pump);
        Palette.Dark=false;mainChat.Width=425;mainChat.Height=536;mainChat.CheckActions(pump,"compact",false);
        mainChat.Capture("Chat-Compact.png",pump);
        var pixels=new byte[2300*1800*3];
        new Random(7).NextBytes(pixels);
        var bitmap=BitmapSource.Create(2300,1800,96,96,PixelFormats.Bgr24,null,pixels,2300*3);
        bitmap.Freeze();
        var orig=new BmpBitmapEncoder();orig.Frames.Add(BitmapFrame.Create(bitmap));
        using(var stream=File.Create("big.bmp"))orig.Save(stream);
        var size=new FileInfo("big.bmp").Length;
        var image=ChatAttachment.Load("big.bmp");
        SelfTest.Check(image.Compressed&&image.Bytes.Length<=ChatFrame.Limit&&image.Preview!=null&&size>ChatFrame.Limit&&size==new FileInfo("big.bmp").Length,"Image compression and thumbnail without original change");
        SelfTest.Check(ChatAttachment.Encode(image.Preview!,"screen.png").Preview!=null,"Clipboard image path");
        var nav=(DockPanel)((DockPanel)Content).Children[0];
        var panel=(StackPanel)((ScrollViewer)nav.Children[2]).Content;
        var group=(Button)panel.Children[2];
        group.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
        SelfTest.Check(panel.Children[3].Visibility==Visibility.Collapsed&&File.ReadAllText(foldsFile).Contains("КОМПЬЮТЕР")&&panel.Children[1].Visibility==Visibility.Visible,"Independent collapsible groups and persisted state");
        group.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
        SelfTest.Check(panel.Children[3].Visibility==Visibility.Visible&&tabs.Length==13,"All diagnostic sections restored");
        SelfTest.Check(SectionKeys.Distinct().Count()==tabs.Length&&Enumerable.Range(0,tabs.Length).All(VisibleSection)&&!VisibleSection(tabs.Length),"13 stable section IDs unconditionally accessible to all roles");
        closed=true;CloseChat();closed=false;
    }
    internal sealed partial class ChatWindow {
        internal void CheckActions(Action<int> pump,string test,bool sampleMotion) {
            pump(120);
            static IEnumerable<Button> Find(DependencyObject root) {
                if(root is Button b)yield return b;
                for(int i=0;i<VisualTreeHelper.GetChildrenCount(root);i++)
                    foreach(var item in Find(VisualTreeHelper.GetChild(root,i)))yield return item;
            }
            Button ActionByName(string name)=>Find(this).Single(b=>AutomationProperties.GetName(b)==name);
            var diag=ActionByName("Прикрепить диагностику");
            var task=ActionByName("Создать задачу");
            var left=diag.TranslatePoint(new Point(),this);
            var right=task.TranslatePoint(new Point(),this);
            var bounds=((FrameworkElement)Content).ActualWidth;
            SelfTest.Check(diag.IsVisible&&task.IsVisible&&Math.Abs(left.Y-right.Y)<1&&
                right.X>=left.X+diag.ActualWidth&&right.X+task.ActualWidth<=bounds&&
                diag.ActualWidth>=170&&task.ActualWidth>=112,"Action row geometry "+test);
            var tip=(ToolTip)task.ToolTip;
            SelfTest.Check(((TextBlock)tip.Content).Text.Contains("пока не готова")&&
                AutomationProperties.GetHelpText(task)==TaskHelp&&AutomationProperties.GetHelpText(diag)==DiagnosticHelp,
                "Explanatory Helpdesk and diagnostics tooltips "+test);
            var before=client.Log.History(selected!).Count;
            draft.Text="Неотправленный текст";
            var keep=new ChatAttachment("demo.txt",new byte[]{1,2});
            file=keep;
            task.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
            SelfTest.Check(tip.IsOpen&&draft.Text=="Неотправленный текст"&&file==keep&&client.Log.History(selected!).Count==before,
                "Helpdesk action only explains status and preserves editor "+test);
            tip.IsOpen=false;file=null;draft.Clear();
            static TranslateTransform Shift(Button b)=>(TranslateTransform)((LinearGradientBrush)((Border)b.Content).Background).RelativeTransform;
            bool enabled=SystemParameters.ClientAreaAnimation&&!SystemParameters.HighContrast;
            var first=Shift(diag);var second=Shift(task);
            SelfTest.Check(first.HasAnimatedProperties==enabled&&second.HasAnimatedProperties==enabled,"Both animations respect Windows settings "+test);
            if(sampleMotion&&enabled) {
                var previous=(first.X,second.X);
                bool a=false,b=false;
                for(int i=0;i<48&&!(a&&b);i++){
                    pump(100);
                    a|=Math.Abs(first.X-previous.Item1)>.05;
                    b|=Math.Abs(second.X-previous.Item2)>.05;
                }
                SelfTest.Check(a&&b,"Both live highlights move without moving labels");
            }
        }
        internal void Type(string text,ChatAttachment? attachment=null) {draft.Text=text;file=attachment;Send();}
        internal void ShowDirectoryTest(Action<int> pump){
            DirectoryView();pump(130);
            Capture("Chat-Directory.png",pump);
            search.Text="Белова";
            SelfTest.Check(Filtered().Length==1&&Filtered().First().Id==ChatLab.Staff,"Search UI");
            SelectPeer(ChatLab.Staff);
        }
        internal void Capture(string name,Action<int> pump){
            pump(190);
            var view=(FrameworkElement)Content;view.UpdateLayout();
            var render=new RenderTargetBitmap((int)view.ActualWidth,(int)view.ActualHeight,96,96,PixelFormats.Pbgra32);
            render.Render(view);var png=new PngBitmapEncoder();png.Frames.Add(BitmapFrame.Create(render));
            using var stream=File.Create(name);png.Save(stream);
        }
    }
}
#endif
