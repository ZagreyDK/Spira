using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;
using System.Windows.Shapes;
using System.ServiceProcess;
using static Spira.Palette;
using F=System.IO.File;
using P=System.IO.Path;
using A=System.Windows.HorizontalAlignment;
using V=System.Windows.VerticalAlignment;
namespace Spira;

internal partial class Shell:Window {
    readonly Store store=new(Paths.Root);
    readonly DispatcherTimer timer=new(){Interval=TimeSpan.FromSeconds(3)};
    Collector? local;
    readonly string themeFile=P.Combine(Paths.Profile,"appearance.txt");
    int page,metric,span,epoch;
    readonly string[] tabs={"Обзор","Диагностика","Снимки","Диски","Настройки"};
    readonly string[] names={"Процессор","Память","Видеокарта","Диск","Температура видеокарты","Видеопамять","Приём данных","Передача данных"};
    readonly string[] units={"%","%","%","%","°C","МиБ","Мбит/с","Мбит/с"};
    readonly int[] spans={3600,86400,604800};
    readonly ContentControl center=new();
    readonly TextBlock status=new(){FontSize=13,FontWeight=FontWeights.SemiBold,VerticalAlignment=V.Center};
    PointData? last;
    string notice="";
    bool running,busy,closed;
    CancellationTokenSource? scan;
    readonly BitmapImage logo=new(new Uri("pack://application:,,,/Logo.png"));
    static Thickness Insets(double l=0,double t=0,double r=0,double b=0)=>new(l,t,r,b);
    static TextBlock Text(string text,double size=14,Brush? color=null,bool bold=false,bool wrap=false)=>new(){
        Text=text,FontSize=size,Foreground=color??Palette.Text,FontWeight=bold?FontWeights.SemiBold:FontWeights.Normal,
        VerticalAlignment=V.Center,TextWrapping=wrap?TextWrapping.Wrap:TextWrapping.NoWrap,
        TextTrimming=TextTrimming.CharacterEllipsis};
    static StackPanel Stack(bool horizontal,params FrameworkElement[] parts){
        var s=new StackPanel{Orientation=horizontal?Orientation.Horizontal:Orientation.Vertical};
        foreach(var part in parts)s.Children.Add(part);return s;
    }
    static StackPanel Row(params FrameworkElement[] parts)=>Stack(true,parts);
    static StackPanel Col(params FrameworkElement[] parts)=>Stack(false,parts);
    static T Gap<T>(T el,double l=0,double t=0,double r=0,double b=0)where T:FrameworkElement{el.Margin=Insets(l,t,r,b);return el;}
    static Grid Split(FrameworkElement left,FrameworkElement right,double rightWidth=0){
        var g=new Grid();g.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(1,GridUnitType.Star)});
        g.ColumnDefinitions.Add(new ColumnDefinition{Width=rightWidth>0?new GridLength(rightWidth):GridLength.Auto});
        Grid.SetColumn(right,1);g.Children.Add(left);g.Children.Add(right);return g;
    }
    static Border Box(FrameworkElement child,int pad=20,Brush? color=null,int radius=16)=>new(){
        Child=child,Padding=new Thickness(pad),CornerRadius=new CornerRadius(radius),Background=color??Paper};
    static Button Click(FrameworkElement child,Action action,string? tip=null){
        var b=new Button{Content=child,HorizontalContentAlignment=HorizontalAlignment.Stretch,VerticalContentAlignment=VerticalAlignment.Stretch,
            Background=Brushes.Transparent,BorderThickness=new Thickness(0),Cursor=Cursors.Hand,ToolTip=tip};
        var factory=new FrameworkElementFactory(typeof(ContentPresenter));
        b.Template=new ControlTemplate(typeof(Button)){VisualTree=factory};
        b.Click+=(_,_)=>action();b.MouseEnter+=(_,_)=>child.Opacity=.77;b.MouseLeave+=(_,_)=>child.Opacity=1;
        if(tip!=null)System.Windows.Automation.AutomationProperties.SetName(b,tip);
        return b;
    }
    static Button Button(string label,Action action,bool primary=false,bool small=false){
        var box=Box(Text(label,small?12:14,primary?Main:Sub,true),0,primary?Soft:Bg,9);
        box.Padding=small?new Thickness(11,7,11,7):new Thickness(15,10,15,10);
        return Click(box,action,label);
    }
    static TextBlock Glyph(string glyph,Brush? tint=null,int size=17){
        var t=Text(glyph,size,tint??Main);t.FontFamily=new FontFamily("Segoe MDL2 Assets");return t;
    }
    static TextBlock H(string s)=>Text(s,18,null,true);
    static TextBlock Info(string s)=>Text(s,13,Sub,false,true);
    static Border Divider()=>new(){Height=1,Background=Edge,Margin=Insets(0,12,0,12)};
    public Shell(bool test=false){
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher));
        Title="Spira";Width=1110;Height=808;MinWidth=880;MinHeight=610;WindowStartupLocation=WindowStartupLocation.CenterScreen;
        FontFamily=new FontFamily("Segoe UI");UseLayoutRounding=true;Icon=BitmapFrame.Create(new Uri("pack://application:,,,/Spira.ico"));
        TextOptions.SetTextFormattingMode(this,TextFormattingMode.Display);
        Dark=!test&&F.Exists(themeFile)&&F.ReadAllText(themeFile)=="cosmos";
        if(!test&&!Paths.Installed)StartPortable();
        if(test)return;
        LayoutShell();
        Loaded+=async (_,_)=>{await RefreshData();timer.Start();};
        timer.Tick+=async (_,_)=>await RefreshData();
        Closed+=(_,_)=>{closed=true;timer.Stop();scan?.Cancel();local?.Dispose();};
    }
    void StartPortable(){local=new Collector(Paths.Root);local.Start();}
    void LayoutShell(){
        Background=Bg;Foreground=Palette.Text;
        if(Content is DockPanel previous)previous.Children.Clear();
        if(status.Parent is Panel old)old.Children.Remove(status);
        var left=Row(new Image{Source=logo,Width=39,Height=39},Gap(Text("SPIRA",21,null,true),11));
        var nav=Row();
        for(int i=0;i<tabs.Length;i++){
            int idx=i;
            var label=Text(tabs[i],14,page==i?Main:Sub,true);
            var border=new Border{Child=label,BorderThickness=Insets(0,0,0,3),Padding=Insets(1,3,1),BorderBrush=page==i?Main:Brushes.Transparent};
            nav.Children.Add(Gap(Click(border,()=>Go(idx),tabs[i]),0,0,Width<980?12:21));
        }
        var mode=Box(Glyph(Dark?"\uE706":"\uE708"),10,Bg,10);
        var right=Row(Click(mode,()=>{Dark=!Dark;Paths.Write(themeFile,Dark?"cosmos":"light");LayoutShell();},
            Dark?"Светлая тема":"Тёмно-синяя тема"),Gap(status,14));
        right.VerticalAlignment=V.Center;
        var head=Split(Row(Gap(left,0,0,Width<980?28:46),nav),right);
        var top=Box(head,0,Paper,0);top.Padding=Insets(22,0,22);top.Height=72;
        var dock=new DockPanel{Background=Bg};DockPanel.SetDock(top,Dock.Top);dock.Children.Add(top);dock.Children.Add(center);Content=dock;
        UpdateState();DrawPage();
    }
    void Go(int selected){
        if(page!=selected){scan?.Cancel();center.Content=null;page=selected;LayoutShell();}
    }
    void UpdateState(){
        bool recent=last!=null && Paths.Now-last.Time<=last.Period*2+10;
        status.Text=running?(Paths.Installed?"●  Spira Agent":"●  Локально"):"●  Остановлен";
        status.Foreground=running&&recent&&notice==""?Good:Hot;
        status.ToolTip=notice!=""?notice:last==null?"Ожидание первого замера":$"Последний замер   {Paths.At(last.Time):dd.MM HH:mm:ss}";
    }
    async Task RefreshData(){
        if(busy||closed)return;
        busy=true;
        try{
            var input=local;
            var read=await Task.Run(()=>{
                bool active=input?.End.IsCompleted==false;
                if(Paths.Installed){using var service=new ServiceController(Paths.Service);active=service.Status==ServiceControllerStatus.Running;}
                return (sample:input?.Current??store.Last(),active,problem:input?.Error??"");
            });
            var prior=last?.Time;var prevNotice=notice;
            if(closed)return;
            running=read.active;last=read.sample;notice=read.problem;
            if(running&&last!=null&&Paths.Now-last.Time>last.Period*2+10)notice="Замеры не обновляются. Проверьте Spira Agent и журнал last-error.log.";
            UpdateState();
            if(page==0&&(prior!=last?.Time||prevNotice!=notice||last==null))Overview();
        }catch(Exception e){notice=e.Message;running=false;UpdateState();if(page==0)Overview();}
        finally{busy=false;}
    }
    void DrawPage(){
        scan?.Cancel();epoch++;
        switch(page){case 0:Overview();break;case 1:Diagnosis();break;case 2:Snapshots();break;case 3:Disks();break;case 4:Settings();break;}
    }
    void ShowBody(FrameworkElement content){
        var previous=center.Content as ScrollViewer;double offset=previous?.VerticalOffset??0;
        var scroll=new ScrollViewer{VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,
            Content=Gap(content,26,23,26,24),Focusable=false};
        center.Content=scroll;
        if(offset>0)scroll.ScrollToVerticalOffset(offset);
    }
    static FrameworkElement Heading(string title,string sub)=>Gap(Split(Text(title,27,null,true),Info(sub)),0,0,0,19);
    static string Value(double? v,string unit)=>v is null?"—":v.Value.ToString(unit=="%"?"N0":"N1")+" "+unit;
    static string MB(long bytes)=>bytes>=1073741824?$"{bytes/1073741824d:N2} ГиБ":$"{bytes/1048576d:N1} МиБ";
    static FrameworkElement Ring(int id,double? percent){
        var g=new Grid{Width=42,Height=42};
        g.Children.Add(new Ellipse{Stroke=Edge,StrokeThickness=4});
        if(percent is >0){
            double angle=2*Math.PI*Math.Min(percent.Value,99.99)/100;
            var figure=new PathFigure{StartPoint=new Point(21,2)};
            figure.Segments.Add(new ArcSegment(new Point(21+19*Math.Sin(angle),21-19*Math.Cos(angle)),new Size(19,19),0,angle>Math.PI,SweepDirection.Clockwise,true));
            g.Children.Add(new System.Windows.Shapes.Path{Data=new PathGeometry(new[]{figure}),Stroke=Tint(id),StrokeThickness=4,StrokeEndLineCap=PenLineCap.Round});
        }
        var icon=Glyph(new[]{"\uE950","\uE964","\uE7F4","\uEDA2"}[id],Tint(id));icon.HorizontalAlignment=A.Center;g.Children.Add(icon);
        return g;
    }
    void Choose(int k){metric=k;Overview();}
    async void Overview(){
        int rev=++epoch;
        var now=Paths.Now;long from=now-spans[span];var sample=last;
        int k=metric;var unit=units[k];
        var heading=Heading("Обзор системы","Этот компьютер   /   Windows "+(Environment.OSVersion.Version.Build>=22000?"11":"10"));
        var ranges=Row();ranges.VerticalAlignment=V.Center;
        for(int i=0;i<3;i++){int j=i;ranges.Children.Add(Gap(Button(new[]{"1 ч","24 ч","7 дней"}[i],()=>{span=j;Overview();},i==span,true),4));}
        var history=Col(Split(Col(Info(names[k]),Text(Value(sample?.Metric(k),unit),31,null,true)),ranges));
        var cards=Col(Gap(H("Сейчас"),0,0,0,10));
        for(int i=0;i<4;i++){
            int idx=i;var v=sample?.Metric(i);
            var cell=Box(Row(Ring(i,v),Gap(Col(Text(names[i],14,i==k?Main:Palette.Text,true),Text(Value(v,"%"),13,Sub)),12)),11,i==k?Soft:Paper,12);
            cards.Children.Add(Click(cell,()=>Choose(idx),names[i]));
        }
        string[] shortNames={"GPU °C","VRAM","Приём","Отдача"};
        var more=new UniformGrid{Columns=4,Rows=1,Margin=Insets(0,12,0,9)};
        for(int i=4;i<8;i++){
            int z=i;
            var s=Box(Col(Text(shortNames[i-4],12,Sub),Text(Value(sample?.Metric(i),units[i]),14,k==i?Main:Palette.Text,true)),9,i==k?Soft:Bg,9);
            more.Children.Add(Gap(Click(s,()=>Choose(z),names[z]),0,0,5));
        }
        var info=Col();
        
        var caption=sample?.TopTime is long t?"Процессы   ·   "+Paths.At(t).ToString("HH:mm:ss"):"Процессы";
        var list=Col(Split(Text(caption,16,null,true),Info("ЦП    /    ОЗУ")));
        if(sample?.Top.Count>0){
            foreach(var proc in sample.Top){
                list.Children.Add(Gap(Split(Text(proc.Name,13),Text($"{Value(proc.Cpu,"%")}     /     {proc.Ram:N0} МиБ",13,Sub)),0,6));
            }
        }else list.Children.Add(Gap(Info("Ожидание замера процессов"),0,12));
        var drive=Inspect.SystemDrive;
        var capacity=Col(Text("ХРАНИЛИЩЕ",12,Hex("#D4DDFB"),true),Gap(Text(MB(drive.AvailableFreeSpace),26,Brushes.White,true),0,13),Text("свободно на диске "+drive.Name[..2],13,Hex("#D4DDFB")));
        var gauge=new Grid{Height=7,Background=Hex("#5A568E")};
        gauge.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(drive.TotalSize-drive.AvailableFreeSpace,GridUnitType.Star)});
        gauge.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(drive.AvailableFreeSpace,GridUnitType.Star)});
        gauge.Children.Add(new Border{Background=Hex("#B4ACFF")});
        capacity.Children.Add(Gap(gauge,0,16));
        var rhs=Col(Box(cards),Gap(Click(Box(capacity,22,Pair("#2B255F","#172F5B")),()=>Go(3),"Обзор дисков"),0,16));
        var body=Col(heading);
        if(notice!=""||!running)body.Children.Add(Gap(Text(notice!=""?notice:"Сбор остановлен или запускается. Доступны последние сохранённые значения.",13,Hot,false,true),0,0,0,9));
        List<Peak> data=new();
        try{data=await Task.Run(()=>store.Series(k,from,now,64));}catch(Exception e){info.Children.Add(Info(e.Message));}
        if(rev!=epoch||page!=0||closed)return;
        var chart=new HistoryChart(data,k,from,now,unit,at=>PointDetails(at));
        history.Children.Add(Gap(chart,0,9));
        history.Children.Add(Info("Максимумы по интервалам. Нажмите столбец для разбора. Пропуски означают отсутствие данных."));
        history.Children.Add(more);
        var peak=data.Where(s=>s.Value.HasValue).MaxBy(s=>s.Value);
        if(peak!=null)info.Children.Add(Split(Text($"Пик за период    {Value(peak.Value,unit)}",14,Hot,true),Button(Paths.At(peak.Time).ToString("dd.MM   HH:mm:ss")+"   ›",()=>PointDetails(peak.Time),true,true)));
        history.Children.Add(info);
        var lhs=Col(Box(history),Gap(Box(list),0,16));
        rhs.Children.Add(Gap(Box(Col(Text("Последний замер",13,Sub),Gap(Text(sample==null?"Ожидание…":Paths.At(sample.Time).ToString("dd MMM, HH:mm:ss"),16,null,true),0,7),
            Gap(Info(sample==null?"":$"Интервал   {sample.Period} с"),0,6))),0,16));
        body.Children.Add(Split(Gap(lhs,0,0,18),rhs,ActualWidth>1000?282:235));
        ShowBody(body);
    }
    async void PointDetails(long at){
        var s=await Task.Run(()=>store.Last(at));if(s==null)return;
        var b=new StringBuilder();for(int i=0;i<8;i++)b.AppendLine($"{names[i]}    {Value(s.Metric(i),units[i])}");
        b.AppendLine();
        if(s.TopTime is long ts)b.AppendLine($"Ближайший предыдущий список процессов · {Paths.At(ts):HH:mm:ss}");
        foreach(var x in s.Top)b.AppendLine($"{x.Name}    {Value(x.Cpu,"%")}    {x.Ram} МиБ");
        b.AppendLine("Список обновляется раз в минуту. Совпадение по времени не устанавливает причину пика.");
        MessageBox.Show(this,b.ToString(),Paths.At(s.Time).ToString("dd MMMM yyyy · HH:mm:ss"));
    }
}

