using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using static Spira.Palette;
using V=System.Windows.VerticalAlignment;
using A=System.Windows.HorizontalAlignment;

namespace Spira;

internal partial class Shell{
    // Stable diagnostic page IDs for a future centrally managed visibility policy.
    // Chat membership is never used to determine access to local diagnostics.
    internal static readonly string[] SectionKeys={"overview","diagnostics","snapshots","disks","settings","hardware","apps","network","battery","startup","events","anomalies","export"};
    internal static bool VisibleSection(int index)=>index>=0&&index<SectionKeys.Length;
    TrayHost? tray;
    bool exiting,tipShown;
    string closeFile=>System.IO.Path.Combine(Paths.Profile,"close-to-tray.txt");
    bool minimizeOnClose=true;
    bool maximized;
    readonly TextBlock badge=new(){FontWeight=FontWeights.Bold,FontSize=12,VerticalAlignment=V.Center};
    void SetupTray(){
        minimizeOnClose=!File.Exists(closeFile)||File.ReadAllText(closeFile)!="off";
        try{tray=new TrayHost(Restore,()=>{Restore();Go(4);},ExitWindow,()=>OpenChat(),Beat);}
        catch(Exception e){Paths.Fault(Paths.Profile,e);}
        StateChanged+=(_,_)=>{
            if(WindowState!=WindowState.Minimized)maximized=WindowState==WindowState.Maximized;
            else if(tray!=null)Hide();
        };
        Closing+=(_,e)=>{
            if(exiting||!minimizeOnClose||tray==null||Application.Current.Dispatcher.HasShutdownStarted)return;
            e.Cancel=true;Hide();
            if(!tipShown){tipShown=true;tray.Hint();}
        };
        Application.Current.SessionEnding+=(_,_)=>exiting=true;
    }
    void ExitWindow(){exiting=true;Close();}
    internal void Restore(){
        if(closed)return;
        Show();WindowState=maximized?WindowState.Maximized:WindowState.Normal;Activate();
        if(page==0)Overview();else if(page==11)Anomalies();
        _=RefreshData();
    }
    FrameworkElement TraySettings(){
        var choice=new CheckBox{IsChecked=minimizeOnClose,Foreground=Palette.Text,FontSize=14,
            Content="Крестик сворачивает окно в трей",VerticalContentAlignment=V.Center,IsEnabled=tray!=null};
        choice.Click+=(_,_)=>{minimizeOnClose=choice.IsChecked==true;Paths.Write(closeFile,minimizeOnClose?"on":"off");};
        return Box(Col(Split(H("Значок рядом с часами"),Button("Выйти из Spira",ExitWindow)),Gap(choice,0,9),
            Gap(Info(tray==null?"Значок недоступен. При закрытии окна приложение завершит работу.":
                "Нажмите значок для общения. Правая кнопка открывает меню диагностики. "+(Paths.Installed?"При выходе служба продолжит сбор.":"При выходе из переносной версии сбор остановится.")),0,10),ChatSettings()));
    }
    FrameworkElement Navigation(){
        var panel=new DockPanel{Background=Paper,Width=187,LastChildFill=true};
        emblem=new Image{Source=logo,Width=37,Height=37,RenderTransformOrigin=new Point(.5,.5),RenderTransform=new ScaleTransform()};
        chatCount=Text("",12,Main,true);
        var brand=Gap(Click(Row(emblem,Gap(Text("SPIRA",21,null,true),10),Gap(Text("0.3.1",12,Sub,true),8,5),Gap(chatCount,7)),()=>OpenChat(),"Открыть личные сообщения"),17,18,0,9);
        UpdateUnread();
        DockPanel.SetDock(brand,Dock.Top);panel.Children.Add(brand);
        var mode=Click(Row(Glyph(Dark?"\uE706":"\uE708"),Gap(Text(Dark?"Светлая тема":"Тёмная тема",13,Sub,true),10)),()=>{
            Dark=!Dark;Paths.Write(themeFile,Dark?"cosmos":"light");LayoutShell();RefreshChatTheme();
        },"Сменить тему");
        var footer=Gap(Col(Divider(),mode,Gap(status,0,14)),19,0,17,18);
        DockPanel.SetDock(footer,Dock.Bottom);panel.Children.Add(footer);
        if(badge.Parent is Panel old)old.Children.Remove(badge);
        var nav=Col();
        string[] icons={"\uE80F","\uE9D9","\uE81C","\uEDA2","\uE713","\uE770","\uE71D","\uE774","\uE83F","\uE768","\uE9F9","\uE9D2","\uE896"};
        void Group(string header,params int[] indices){
            indices=indices.Where(VisibleSection).ToArray();
            if(indices.Length==0)return;
            var items=Col();
            var arrow=Glyph("",Sub,11);
            void Fold(){
                bool hidden=folded.Contains(header);
                items.Visibility=hidden?Visibility.Collapsed:Visibility.Visible;
                arrow.Text=hidden?"\uE76C":"\uE70D";
            }
            var toggle=Click(Box(Split(Text(header,11,Sub,true),arrow),0,Paper,4),()=>{
                if(!folded.Add(header))folded.Remove(header);
                Fold();Paths.Write(foldsFile,string.Join(Environment.NewLine,folded));
            },header);
            ((Border)toggle.Content).Padding=Insets(12,11,10,7);
            nav.Children.Add(toggle);nav.Children.Add(items);Fold();
            foreach(int i in indices){
                var color=page==i?Main:Sub;
                var icon=Glyph(icons[i],color,16);icon.Width=21;
                var line=Row(icon,Gap(Text(tabs[i],14,page==i?Main:Palette.Text,page==i),7));
                FrameworkElement label=i==11?Split(line,badge):line;
                var pill=Box(label,0,page==i?Soft:Paper,10);pill.Padding=Insets(11,8,7,9);
                items.Children.Add(Gap(Click(pill,()=>Go(i),tabs[i]),0,0,0,1));
            }
        }
        Group("МОНИТОРИНГ",0,11,10);
        Group("КОМПЬЮТЕР",5,6,3,7,8,9);
        Group("ИНСТРУМЕНТЫ",1,2,12,4);
        nav.Children.Add(Gap(Click(Box(Row(Glyph("\uE8F2"),Gap(Text("Сообщения",14,Main,true),9)),10,Soft,10),()=>OpenChat(),"Личные сообщения"),0,12));
        panel.Children.Add(new ScrollViewer{Content=Gap(nav,8,0,8,8),VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,Focusable=false});
        return panel;
    }
    long nextAnalysis;
    Finding[] findings=Array.Empty<Finding>();
    bool analyzing;
    string analysisProblem="";
    async Task AnalyzeNow(){
        if(analyzing||closed)return;
        analyzing=true;nextAnalysis=Paths.Now+60;
        try{
            findings=await Task.Run(()=>store.Analyze(Paths.Now));analysisProblem="";
            int n=findings.Count(f=>f.High);
            if(!closed)tray?.Alerts(n);
            badge.Foreground=Hot;badge.Text=n>0?"● "+n:"";
            badge.ToolTip=n>0?"Устойчивые отклонения":null;
        }catch(Exception e){if(!closed)tray?.Alerts(0);analysisProblem=e.Message;findings=Array.Empty<Finding>();badge.Text="";}
        finally{analyzing=false;if(!closed&&IsVisible&&page==11)Anomalies();}
    }
    void Anomalies(){
        if(nextAnalysis==0&&!analyzing)_=AnalyzeNow();
        var body=Col(Heading("Аномалии","За последние 15 минут"));
        var summary=Col();
        int high=findings.Count(f=>f.High),ready=findings.Count(f=>f.Ready);
        string title=analysisProblem!=""?"История недоступна":analyzing?"Сравниваю замеры…":high>0?$"Отклонений от обычной нагрузки   ·   {high}":
            ready>0?"Устойчивых отклонений не обнаружено":"Знакомимся с обычной нагрузкой";
        summary.Children.Add(Split(Text(title,18,high>0?Hot:Main,true,true),Button("Обновить",()=>_=AnalyzeNow(),true,true)));
        summary.Children.Add(Gap(Info(analysisProblem!=""?analysisProblem:
            "Для сравнения нужно около 2 часов 15 минут измерений. Детектор проверяет три последних отрезка по 5 минут и отбрасывает одиночные всплески."),0,10));
        body.Children.Add(Box(summary,19,Paper));
        var grid=new System.Windows.Controls.Primitives.UniformGrid{Columns=2};
        foreach(var f in findings){
            string state=f.High?"Выше нормы":f.Ready?"В пределах нормы":f.Recent==null?"Мало свежих данных":"Идёт накопление";
            Brush tint=f.High?Hot:f.Ready?Good:Sub;
            var block=Col(Split(H(f.Name),Text(state,12,tint,true)),Divider());
            var values=new System.Windows.Controls.Primitives.UniformGrid{Columns=2};
            values.Children.Add(Col(Info("Последние 15 мин"),Text(Value(f.Recent,"%"),23,null,true)));
            values.Children.Add(Col(Info("Обычно"),Text(Value(f.Count>=24?f.Normal:null,"%"),23,Sub,true)));
            block.Children.Add(values);
            string hint=f.High?f.Advice:f.Ready?f.Threshold<=100?$"Порог отклонения   {Value(f.Threshold,"%")}":"Обычная нагрузка сильно меняется.":f.Count<24?$"Для сравнения собрано {f.Count} из 24 интервалов.":"Нужны три свежих интервала без длинных пауз.";
            block.Children.Add(Gap(Info(hint),0,12));
            block.Children.Add(Gap(Button("График   ›",()=>{metric=f.Index;span=0;Go(0);},true,true),0,11));
            grid.Children.Add(Gap(Box(block,18),0,14,12,0));
        }
        body.Children.Add(grid);
        body.Children.Add(Gap(Info("Сравнение с медианой за предыдущие 7 дней с учётом обычного разброса. Минимальный рост для памяти — 12 процентных пунктов, для остальных показателей — 20. Отклонение само по себе не означает неисправность."),0,17));
        ShowBody(body);
    }
}
