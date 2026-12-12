using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using static Spira.Palette;
using A=System.Windows.HorizontalAlignment;

namespace Spira;

internal partial class Shell{
    string startupTab="startup";
    void CatalogView(){
        string key=page switch{5=>"hardware",6=>"apps",7=>"network",8=>"power",9=>startupTab,10=>"events",_=>throw new InvalidOperationException()};
        string sub=page switch{5=>"Оборудование и Windows",6=>"Приложения на этом ПК",7=>"Подключение и история",8=>"Данные контроллера питания",9=>"Только просмотр",10=>"Последние 7 дней",_=>""};
        var view=Col(Heading(tabs[page],sub));
        if(page==9){
            var menu=Row();
            foreach(var pair in new[]{("startup","Программы"),("services","Службы"),("tasks","Планировщик")}){
                menu.Children.Add(Gap(Button(pair.Item2,()=>{startupTab=pair.Item1;center.Content=null;DrawPage();},key==pair.Item1),0,0,9));
            }
            view.Children.Add(Gap(Box(menu,10),0,0,0,14));
        }
        var content=Col();
        view.Children.Add(content);ShowBody(view);FillSheet(content,key,epoch);
    }
    async void FillSheet(StackPanel panel,string key,int serial){
        panel.Children.Clear();
        panel.Children.Add(Box(Info("Читаю данные Windows…")));
        try{
            var data=await Task.Run(()=>Catalog.Load(key));
            if(serial!=epoch||closed)return;
            panel.Children.Clear();
            if(key=="network"){
                var readings=await Task.Run(()=>store.Links(Paths.Now-7*86400));
                if(serial!=epoch||closed)return;
                panel.Children.Add(Gap(LinkPanel(readings),0,0,0,15));
            }
            if(key=="power"&&data.Rows.Count>0){
                var r=data.Rows.First();
                var band=new System.Windows.Controls.Primitives.UniformGrid{Columns=3};
                for(int i=0;i<3;i++){
                    int k=new[]{1,3,4}[i];
                    var cell=Col(Info(new[]{"Текущий заряд","Полная ёмкость","Оценка износа"}[i]),Gap(Text(r[k],22,Tint(i),true),0,7));
                    band.Children.Add(Gap(Box(cell,17),0,0,10));
                }
                panel.Children.Add(Gap(band,0,0,0,13));
            }
            panel.Children.Add(Table(data,key,()=>FillSheet(panel,key,serial)));
        }catch(Exception e){
            panel.Children.Clear();panel.Children.Add(Box(Col(Info("Не удалось получить данные. "+e.Message),Gap(Button("Повторить",()=>FillSheet(panel,key,serial)),0,12))));
        }
    }
    static List<(long start,long end,int code)> Groups(List<LinkReading> data){
        var periods=new List<(long start,long end,int code)>();
        foreach(var item in data){
            if(periods.Count>0&&periods[^1].code==item.Code&&periods[^1].start-item.Time<=95){
                periods[^1]=(item.Time,periods[^1].end,item.Code);
            }else periods.Add((item.Time,item.Time,item.Code));
        }
        return periods;
    }
    FrameworkElement LinkPanel(List<LinkReading> history){
        var now=Paths.Now;
        var lastLink=history.FirstOrDefault();
        bool recent=lastLink!=null&&now-lastLink.Time<=95;
        var root=Col(Split(H("Доступность сети"),Text(recent?LinkReading.Describe(lastLink!.Code):"Ожидание замера",14,recent&&lastLink!.Code==2?Good:Sub,true)));
        var timeline=new System.Windows.Controls.Primitives.UniformGrid{Rows=1,Columns=48};
        var buckets=history.Where(x=>x.Time<=now&&x.Time>now-86400).GroupBy(x=>(int)((now-x.Time)/1800)).ToDictionary(x=>x.Key,x=>x.ToList());
        for(int i=47;i>=0;i--){
            var bucket=buckets.GetValueOrDefault(i);
            int k=bucket?.Min(x=>x.Code)??4;
            Brush color=k switch{0=>Hot,1=>Main,2=>Good,3=>Tint(2),_=>Edge};
            var tile=Box(new Border(),0,color,3);tile.Height=23;
            tile.ToolTip=$"{Paths.At(now-(i+1)*1800):dd.MM HH:mm} – {Paths.At(now-i*1800):HH:mm}\n"+(bucket==null?"Нет данных":string.Join("\n",bucket.GroupBy(x=>x.Code).Select(x=>LinkReading.Describe(x.Key)+"  ·  "+x.Count())));
            timeline.Children.Add(Gap(tile,0,0,3));
        }
        root.Children.Add(Gap(timeline,0,14,0,6));
        root.Children.Add(Split(Info("24 часа назад"),Info("Сейчас")));
        var legend=new WrapPanel();
        foreach(var item in new[]{("Интернет",Good),("Только локальная сеть",Main),("Нет связи",Hot),("Адаптер активен",Tint(2)),("Нет данных",Edge)}){
            legend.Children.Add(Gap(Row(Text("●",13,item.Item2),Gap(Info(item.Item1),5)),0,0,14));
        }
        root.Children.Add(Gap(legend,0,10));
        root.Children.Add(Gap(Info("По данным Windows раз в минуту. Цвет столбца учитывает худшее состояние за полчаса. Наведите мышь для подробностей."),0,9));
        var changes=Groups(history);
        if(changes.Count>0){
            root.Children.Add(Divider());
            foreach(var g in changes.Take(4)){
                root.Children.Add(Gap(Split(Info($"{Paths.At(g.start):dd.MM HH:mm}   —   {Paths.At(g.end):dd.MM HH:mm}"),Text(LinkReading.Describe(g.code),13,g.code==0?Hot:Sub,true)),0,3));
            }
        }
        return Box(root);
    }
    FrameworkElement Table(Sheet sheet,string kind,Action reload){
        var body=Col(Split(H(sheet.Name),Button("Обновить",reload,true,true)),Gap(Info(sheet.Note),0,7));
        var filters=new List<(string name,Func<string[],bool> match)>{("Все",r=>true)};
        if(kind=="apps"){filters.Add(("Весь ПК",r=>r[4]=="Весь ПК"));filters.Add(("Профиль",r=>r[4]=="Профиль"));filters.Add(("С датой",r=>r[3]!="—"));}
        if(kind=="services"){filters.Add(("Автозапуск",r=>r[3]=="Автоматически"));filters.Add(("Работают",r=>r[2]=="Работает"));filters.Add(("Остановлены",r=>r[2]=="Остановлена"));}
        if(kind=="tasks"){filters.Add(("Активные",r=>r[2]=="Выполняется"));filters.Add(("Отключены",r=>r[2]=="Отключено"));}
        if(kind=="events"){filters.Add(("Повторяются",r=>r[2]!="1"));filters.Add(("Критические",r=>r[1].Contains("критическое")));}
        if(kind=="network")filters.Add(("Подключены",r=>r[1]=="Подключён"));
        var search=new TextBox{FontSize=14,Foreground=Palette.Text,CaretBrush=Main,Background=Bg,BorderThickness=new Thickness(0),
            VerticalContentAlignment=VerticalAlignment.Center,Padding=Insets(4,4,4,4),MinWidth=120,Height=30,ToolTip="Поиск по всем столбцам"};
        System.Windows.Automation.AutomationProperties.SetName(search,"Поиск по таблице");
        var filterRow=Row();var list=Col();
        var box=Box(Split(search,Button("Сбросить",()=>search.Clear(),false,true)),3,Bg,9);
        bool hasSearch=kind is not ("power" or "disk");
        if(hasSearch)body.Children.Add(Gap(Split(Gap(Split(box,Gap(Text("Поиск",13,Sub,true),9,0,8)),0,0,6),filterRow),0,15));
        if(filters.Count<2&&hasSearch){
            // The search field expands with the card.
            box.MinWidth=260;
        }
        int filter=0,offset=0;
        const int length=12;
        double[] weights=kind switch{
            "apps"=>[30,17,23,17,13],"hardware"=>[30,70],"tasks"=>[42,39,19],"network"=>[25,18,21,17,19],
            "power"=>[23,11,18,23,12,13],"disk"=>[26,16,15,12,12,19],"events"=>[25,18,7,15,35],
            "services"=>[35,23,19,23],_=>[45,22,33]};
        FrameworkElement Line(string[] row,bool head,int index){
            var grid=new Grid();
            for(int j=0;j<row.Length;j++){
                grid.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(weights[j],GridUnitType.Star)});
                var c=Text(row[j],head?12:13,head?Sub:j==0?Palette.Text:Sub,head||j==0,true);
                c.MaxHeight=head?42:kind=="hardware"?110:68;
                if(!head)c.ToolTip=row[j];
                Grid.SetColumn(c,j);grid.Children.Add(Gap(c,4,0,7));
            }
            var line=Box(grid,head?9:10,head?Soft:index%2==0?Paper:Bg,8);
            if(head)return line;
            return Click(line,()=>{
                var details=string.Join("\n\n",sheet.Headers.Select((h,i)=>h+"    "+row[i]));
                MessageBox.Show(this,details,sheet.Name,MessageBoxButton.OK,MessageBoxImage.Information);
            },"Показать строку полностью");
        }
        void Render(){
            list.Children.Clear();filterRow.Children.Clear();
            if(filters.Count>1)for(int i=0;i<filters.Count;i++){
                int pos=i;
                filterRow.Children.Add(Gap(Button(filters[i].name,()=>{filter=pos;offset=0;Render();},i==filter,true),4));
            }
            string text=search.Text.Trim();
            var data=sheet.Rows.Where(r=>filters[filter].match(r)&&(text==""||r.Any(x=>x.Contains(text,StringComparison.CurrentCultureIgnoreCase)))).ToArray();
            if(data.Length==0){list.Children.Add(Gap(Info(sheet.Rows.Count==0?"Нет доступных записей.":"Ничего не найдено. Измените запрос или фильтр."),0,13));return;}
            var controls=Row();
            if(offset>0)controls.Children.Add(Button("‹  Назад",()=>{offset-=length;Render();},false,true));
            if(offset+length<data.Length)controls.Children.Add(Gap(Button("Дальше  ›",()=>{offset+=length;Render();},true,true),6));
            string counter=data.Length<=length?"Записей   "+data.Length:$"{offset+1}–{Math.Min(data.Length,offset+length)} из {data.Length}";
            list.Children.Add(Gap(Split(Info(counter+"     ·     Нажмите строку для подробностей"),controls),0,14,0,10));
            list.Children.Add(Line(sheet.Headers,true,0));
            for(int j=offset;j<Math.Min(data.Length,offset+length);j++)list.Children.Add(Line(data[j],false,j));
        }
        search.TextChanged+=(_,_)=>{offset=0;Render();};
        body.Children.Add(list);Render();
        if(kind=="disk"){
            body.Children.Add(Divider());
            body.Children.Add(Split(Info("Для дополнительных счётчиков Windows может запросить права администратора."),Button("Проверить с правами администратора",()=>{
                try{Process.Start(new ProcessStartInfo(Environment.ProcessPath!){UseShellExecute=true,Verb="runas",Arguments="--disk-health"});}
                catch(System.ComponentModel.Win32Exception){MessageBox.Show(this,"Проверка с повышенными правами не выполнена.","Spira");}
            },true,true)));
        }
        return Box(body,18);
    }
}
