using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using static Spira.Palette;
using A=System.Windows.HorizontalAlignment;
using V=System.Windows.VerticalAlignment;
using Path=System.IO.Path;

namespace Spira;

internal partial class Shell {
    internal sealed partial class ChatWindow : Window {
        readonly Shell shell;
        readonly ChatClient client;
        readonly bool employee,lab;
        readonly Dictionary<string,(string body,ChatAttachment? file)> drafts=new();
        readonly Dictionary<Guid,TextBlock> pending=new();
        TextBlock connection=null!,statusLabel=null!;
        TextBox search=null!,draft=null!;
        StackPanel names=null!,messages=null!,attachment=null!;
        ScrollViewer history=null!;
        ContentControl area=null!;
        Button pause=null!;
        string? selected;
        bool listing=true,visibleOnly,disposed,loading;
        int limit=60;
        string query="";
        ChatAttachment? file;
        Contact? Person=>client.People.FirstOrDefault(p=>p.Id==selected);
        string Other=>employee?ChatLab.Admin:ChatLab.Staff;
        public bool Reading(string id)=>!listing&&IsVisible&&IsActive&&WindowState!=WindowState.Minimized&&selected==id;
        public ChatWindow(Shell owner,ChatClient backend,bool staff,bool test,bool pair) {
            shell=owner;client=backend;employee=staff;lab=test;
            if(pair){selected=Other;listing=false;}
            Title=test?"Spira 0.3.2 · Песочница · "+(staff?"Анна Белова":"Олег Крылов, ИТ"):"Spira 0.3.2 · Личные сообщения";
            Icon=owner.Icon;UseLayoutRounding=true;
            FontFamily=new FontFamily("Segoe UI");
            TextOptions.SetTextFormattingMode(this,TextFormattingMode.Display);
            Width=Math.Min(506,SystemParameters.WorkArea.Width);Height=Math.Min(779,SystemParameters.WorkArea.Height-20);
            MinHeight=Math.Min(486,Height);MinWidth=Math.Min(425,Width);
            WindowStartupLocation=WindowStartupLocation.CenterScreen;
            Closed+=(_,_)=>disposed=true;
            Activated+=(_,_)=>Mark();
            PreviewKeyDown+=(_,e)=>{
                if(e.Key==Key.Escape&&!listing){DirectoryView();e.Handled=true;}
                if(e.Key==Key.F&&Keyboard.Modifiers==ModifierKeys.Control){DirectoryView();search.Focus();e.Handled=true;}
            };
            Theme();
        }
        public void Theme() {
            SaveDraft();
            Background=Bg;Foreground=Palette.Text;
            var panel=new DockPanel{Background=Bg};
            connection=Text("",12,Good,true);
            var brand=Row(new Image{Source=shell.logo,Width=34,Height=34},
                Gap(Col(Text("Сообщения",18,null,true),connection),10));
            var top=Col(Split(brand,Button("Обзор ПК  ↗",()=>{shell.Restore();shell.Go(0);},true,true)));
            if(lab){
                var who=Text(employee?"Анна  ·  Сотрудник":"Олег  ·  ИТ",13,Main,true);
                pause=Button(client.Paused?"В сеть":"Отключиться",()=>{client.Pause(!client.Paused);Theme();},false,true);
                var actions=Row(Button(employee?"Окно ИТ":"Окно Анны",()=>shell.OpenChat(!employee,true),true,true),Gap(pause,5));
                var strip=Box(Split(Col(Text("ПЕСОЧНИЦА",11,Sub,true),who),actions),9,Soft,11);
                top.Children.Add(Gap(strip,0,13));
            }
            var head=Box(top,16,Paper,0);
            DockPanel.SetDock(head,Dock.Top);panel.Children.Add(head);
            area=new ContentControl{HorizontalContentAlignment=A.Stretch,VerticalContentAlignment=V.Stretch};
            panel.Children.Add(area);Content=panel;
            if(listing)DirectoryView();else DialogView();
            UpdateStatus();
        }
        void UpdateStatus(){
            connection.Text="●  "+client.Status;
            connection.Foreground=client.Connected&&!client.Paused?Good:Sub;
            if(!listing&&statusLabel!=null) {
                bool online=client.Connected&&Person?.Online==true;
                statusLabel.Text=!client.Connected?"Нет связи":online?"В сети":"Не в сети";
                statusLabel.Foreground=online?Good:Sub;
            }
        }
        void Mark(){
            if(selected!=null&&Reading(selected)){
                client.Log.Read(selected);shell.UpdateUnread();
            }
        }
        public void Refresh(string? sender){
            if(disposed)return;
            UpdateStatus();
            if(listing)FillDirectory();
            else if(Person==null&&client.Connected)DirectoryView();
            else if(draft==null||statusLabel==null)DialogView();
            else {Mark();FillFeed(sender==selected);}
        }
        public void Progress(Guid id,int amount){
            if(pending.TryGetValue(id,out var text))text.Text=amount>=100?"Ждём подтверждения":$"Отправка  {amount} %";
        }
        TextBox Input(string hint,int size=14){
            var field=new TextBox{FontSize=size,Background=Brushes.Transparent,BorderThickness=new Thickness(0),
                Foreground=Palette.Text,CaretBrush=Palette.Text,VerticalContentAlignment=V.Center,Padding=new Thickness(0,4,0,4),ToolTip=hint};
            System.Windows.Automation.AutomationProperties.SetName(field,hint);return field;
        }
        static Grid Placeholder(TextBox field,string hint){
            var block=Text(hint,14,Sub);block.IsHitTestVisible=false;block.Margin=new Thickness(4,0,0,0);
            void ShowHint()=>block.Visibility=field.Text.Length==0?Visibility.Visible:Visibility.Collapsed;
            field.TextChanged+=(_,_)=>ShowHint();ShowHint();
            var g=new Grid();g.Children.Add(block);g.Children.Add(field);return g;
        }
        static ScrollViewer Scroll(FrameworkElement content)=>new(){Content=content,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,Focusable=false};
        static Grid Avatar(Contact p){
            var g=new Grid{Width=39,Height=39,VerticalAlignment=V.Center};
            g.Children.Add(new Ellipse{Fill=Soft});
            var label=Text(string.Concat(p.Name.Split(' ',StringSplitOptions.RemoveEmptyEntries).Take(2).Select(v=>v[0])).ToUpperInvariant(),13,Main,true);
            label.HorizontalAlignment=A.Center;g.Children.Add(label);
            g.Children.Add(new Ellipse{Fill=p.Online?Good:Sub,Stroke=Paper,StrokeThickness=2,Width=13,Height=13,VerticalAlignment=V.Bottom,HorizontalAlignment=A.Right});
            return g;
        }
        static Grid Identity(Contact p){
            var g=new Grid();
            var image=Avatar(p);image.HorizontalAlignment=A.Left;g.Children.Add(image);
            g.Children.Add(Gap(Col(Text(p.Name,15,null,true),Gap(Text(p.Department+"  ·  @"+p.Login,12,Sub),0,2)),50));
            return g;
        }
        void DirectoryView(){
            SaveDraft();listing=true;draft=null!;statusLabel=null!;
            var panel=new DockPanel();
            var title=selected==null?Text("Сотрудники   А–Я",18,null,true):
                (FrameworkElement)Click(Row(Glyph("\uE70D"),Gap(Text("Сотрудники   А–Я",17,null,true),9)),()=>SelectPeer(selected),"Вернуться к диалогу");
            var toggle=Button(visibleOnly?"✓  В сети":"Только в сети",()=>{visibleOnly=!visibleOnly;DirectoryView();},visibleOnly,true);
            search=Input("Фамилия, логин или отдел");search.Text=query;
            search.TextChanged+=(_,_)=>{query=search.Text;FillDirectory();};
            search.KeyDown+=(_,e)=>{
                if(e.Key==Key.Enter){
                    var first=Filtered().FirstOrDefault();if(first!=null)SelectPeer(first.Id);e.Handled=true;
                }
            };
            var field=Placeholder(search,"Фамилия, логин или отдел");
            var icon=Glyph("\uE721",Sub,16);icon.HorizontalAlignment=A.Left;
            var slot=new Grid();slot.Children.Add(icon);slot.Children.Add(Gap(field,24));
            var top=Gap(Col(Split(title,toggle),Gap(Box(slot,8,Paper,11),0,10)),16,12,16,10);
            DockPanel.SetDock(top,Dock.Top);panel.Children.Add(top);
            names=Col();
            panel.Children.Add(Scroll(Gap(names,16,0,15,12)));
            area.Content=panel;
            FillDirectory();
            Dispatcher.InvokeAsync(()=>{if(listing&&IsActive)search.Focus();});
        }
        Contact[] Filtered()=>client.People.Where(c=>(!visibleOnly||c.Online)&&c.Matches(query)).ToArray();
        void FillDirectory(){
            names.Children.Clear();
            var all=Filtered();
            var totals=client.Log.Summary();
            var byId=totals.ToDictionary(x=>x.Peer);
            var recent=totals.Select(x=>all.FirstOrDefault(c=>c.Id==x.Peer)).OfType<Contact>().Take(3).ToList();
            void Label(string text)=>names.Children.Add(Gap(Text(text,12,Sub,true),4,7,0,8));
            void Add(Contact p){
                var status=Text(p.Online?"В сети":"Не в сети",12,p.Online?Good:Sub);
                var right=Row(status);
                if(byId.TryGetValue(p.Id,out var stats)) {
                    if(stats.Unread>0)right.Children.Add(Gap(Box(Text(stats.Unread.ToString(),12,Main,true),5,Soft,10),7));
                    else if(stats.Pending>0)right.Children.Add(Gap(Glyph("\uE823",Sub,13),6));
                }
                var item=Box(Split(Identity(p),right),10,Paper,12);
                names.Children.Add(Gap(Click(item,()=>SelectPeer(p.Id),p.Name+"  ·  "+p.Department+"  ·  @"+p.Login),0,0,0,5));
            }
            if(query.Trim()==""&&recent.Count>0){
                Label("НЕДАВНИЕ ДИАЛОГИ");foreach(var contact in recent)Add(contact);
            }
            Label((employee?"СПЕЦИАЛИСТЫ ИТ":"СОТРУДНИКИ")+"   ·   "+all.Length);
            if(all.Length==0)names.Children.Add(Box(Info(client.Connected?"Совпадений нет. Измените поиск или фильтр.":"Ожидаем подключения к серверу…")));
            foreach(var p in all)Add(p);
        }
        void SaveDraft(){
            if(!listing&&selected!=null&&draft!=null)drafts[selected]=(draft.Text,file);
        }
        internal void SelectPeer(string id){
            SaveDraft();selected=id;listing=false;query="";limit=60;
            DialogView();
        }
        void DialogView(){
            var person=Person;
            if(person==null){area.Content=Gap(Info("Подключаемся…"),20);draft=null!;return;}
            var panel=new DockPanel();
            var identity=Identity(person);
            statusLabel=Text("",12,Good);
            var arrow=Glyph("\uE70D",Main,14);
            var pick=Click(Box(Split(identity,Row(statusLabel,Gap(arrow,11))),12,Paper,12),DirectoryView,"Выбрать сотрудника  ·  Ctrl+F");
            var header=Gap(Col(Split(Click(Row(Glyph("\uE72B",Main,15),Gap(Text("Сотрудники   А–Я",14,Main,true),9)),DirectoryView,"Список сотрудников"),
                Button("Очистить",Clear,false,true)),Gap(pick,0,7)),16,8,16,6);
            DockPanel.SetDock(header,Dock.Top);panel.Children.Add(header);
            var compose=Compose(person);
            DockPanel.SetDock(compose,Dock.Bottom);panel.Children.Add(compose);
            messages=Col();history=Scroll(Gap(messages,16,6,16,12));panel.Children.Add(history);area.Content=panel;
            UpdateStatus();FillFeed(true);Mark();
            Dispatcher.InvokeAsync(()=>{if(!listing&&IsActive)draft?.Focus();});
        }
        void Clear(){
            if(selected==null)return;
            if(MessageBox.Show(this,"Удалить эту переписку, вложения и очередь только у вас? Копия собеседника сохранится.","Очистить диалог",MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)!=MessageBoxResult.Yes)return;
            client.Clear(selected);shell.UpdateUnread();FillFeed(true);
        }
        void FillFeed(bool bottom){
            if(selected==null||messages==null)return;
            bool stick=bottom||history.ScrollableHeight-history.VerticalOffset<30;
            messages.Children.Clear();pending.Clear();
            var rows=client.Log.History(selected,limit+1);
            if(rows.Count>limit) {
                rows.RemoveAt(0);
                messages.Children.Add(Button("Показать предыдущие сообщения",()=>{
                    var prev=history.ExtentHeight;limit+=60;FillFeed(false);
                    history.UpdateLayout();history.ScrollToVerticalOffset(history.ExtentHeight-prev);
                },true,true));
            }
            if(rows.Count==0){
                var intro=Col(Glyph("\uE8F2",Main,30),Gap(Text("Начните диалог",18,null,true),0,12),Gap(Info(Person?.Online==true?
                    "Отправьте сообщение или приложите файл.":"Сообщение останется на этом ПК, пока вы оба не будете в сети."),0,6));
                intro.MaxWidth=300;
                foreach(TextBlock text in intro.Children)text.TextAlignment=TextAlignment.Center;
                intro.HorizontalAlignment=A.Center;messages.Children.Add(Gap(intro,0,49));
            }
            DateTime? day=null;
            foreach(var item in rows){
                var when=Paths.At(item.Time);
                if(when.Date!=day) {
                    var date=Text(when.Date==DateTime.Today?"Сегодня":when.ToString("dd.MM.yyyy"),12,Sub);
                    date.HorizontalAlignment=A.Center;messages.Children.Add(Gap(date,0,8,0,5));day=when.Date;
                }
                var content=Col();
                if(item.Text!=""){
                    var body=new TextBox{Text=item.Text,IsReadOnly=true,TextWrapping=TextWrapping.Wrap,FontSize=14,
                        Background=Brushes.Transparent,Foreground=Palette.Text,BorderThickness=new Thickness(0),Padding=new Thickness(0)};
                    content.Children.Add(body);
                }
                if(item.Name.Length>0)content.Children.Add(FileRow(item));
                var line=Row(Text(when.ToString("HH:mm"),11,Sub));
                if(item.Mine) {
                    var state=Text(item.Pending?"В очереди":"Доставлено",11,item.Pending?Sub:Main,true);
                    line.Children.Add(Gap(state,9));
                    if(item.Pending) {
                        pending[item.Id]=state;
                        line.Children.Add(Gap(Click(Text("Отменить",12,Main,true),()=>{client.Cancel(item.Id);FillFeed(false);},"Отменить отправку"),10));
                    }
                }
                line.HorizontalAlignment=A.Right;
                var bubble=Box(content,11,item.Mine?Soft:Paper,14);
                content.Children.Add(Gap(MessageFooter(item,line,bubble),0,3));
                bubble.CornerRadius=item.Mine?new CornerRadius(14,14,3,14):new CornerRadius(14,14,14,3);
                bubble.HorizontalAlignment=item.Mine?A.Right:A.Left;
                messages.Children.Add(Gap(bubble,item.Mine?40:0,7,item.Mine?0:40));
            }
            if(stick)history.ScrollToEnd();
        }
    }
}
