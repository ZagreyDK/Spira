using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Security.Principal;
using static Spira.Palette;
using Path=System.IO.Path;

namespace Spira;

internal partial class Shell {
    static string foldsFile=>Path.Combine(Paths.Profile,"collapsed.txt");
    readonly HashSet<string> folded=File.Exists(foldsFile)?File.ReadAllLines(foldsFile).ToHashSet():new();
    Image? emblem;
    TextBlock? chatCount;
    ChatLab? lab;
    ChatClient? primary,secondary;
    ChatWindow? mainChat,staffChat;
    string? chatError;
    bool domainMode=>Paths.Installed&&File.Exists(DomainChat.Config);
    string chatRoot {
        get {
#if QA
            return Path.Combine(Paths.Root,"ChatWindows");
#else
            return Path.Combine(Paths.Local,"Chats");
#endif
        }
    }
    void Beat(){
        if(!IsVisible||emblem?.RenderTransform is not ScaleTransform zoom)return;
        var motion=new DoubleAnimationUsingKeyFrames();
        foreach(var (time,value) in new[]{(0,1.0),(140,1.075),(255,1.0),(375,1.045),(610,1.0)})
            motion.KeyFrames.Add(new SplineDoubleKeyFrame(value,KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(time))));
        zoom.BeginAnimation(ScaleTransform.ScaleXProperty,motion);
        zoom.BeginAnimation(ScaleTransform.ScaleYProperty,motion);
    }
    void InitChat() {
        try {
            if(!domainMode)return;
            var config=DomainChat.Load();
            using var user=WindowsIdentity.GetCurrent();
            var id=user.User?.Value??throw new InvalidOperationException("Не удалось определить учётную запись Windows.");
            primary=Watch(new(id,Path.Combine(chatRoot,"Domain",config.Host,id),config.Open));
        }catch(Exception e){chatError=e.Message;}
    }
    ChatClient Watch(ChatClient client){
        client.Changed+=from=>Dispatcher.InvokeAsync(()=>{
            if(closed)return;
            var window=client==primary?mainChat:staffChat;
            window?.Refresh(from);
            if(from!=null && tray!=null && (window==null||!window.Reading(from))){
                var person=client.People.FirstOrDefault(p=>p.Id==from);
                if(person!=null)tray?.Notify((lab!=null?"Песочница · ":"")+person.Name);
            }
            UpdateUnread();
        });
        client.Progress+=(id,p)=>Dispatcher.InvokeAsync(()=>{
            if(!closed)(client==primary?mainChat:staffChat)?.Progress(id,p);
        });
        client.Start();return client;
    }
    void UpdateUnread(){
        int Count(ChatClient? client) {
            if(client==null)return 0;
            try{
                var allowed=client.People.Select(p=>p.Id).ToHashSet();
                return client.Log.Summary().Where(s=>allowed.Contains(s.Peer)).Sum(x=>x.Unread);
            }catch(Microsoft.Data.Sqlite.SqliteException){return 0;}
        }
        int n=Count(primary)+Count(secondary);
        if(chatCount!=null)chatCount.Text=n>0?(n>99?"99+":n.ToString()):"";
        tray?.Messages(n);
    }
    void PrepareLab(){
        if(primary!=null||domainMode)return;
        lab=new();
        ChatClient Make(string id)=>Watch(new(id,Path.Combine(chatRoot,"Lab",id),ct=>lab.Open(id,ct)));
        primary=Make(ChatLab.Admin);
        secondary=Make(ChatLab.Staff);
    }
    void OpenChat(bool employee=false,bool pair=false) {
        try {
            if(chatError!=null)throw new InvalidOperationException(chatError);
            PrepareLab();
            if(employee&&secondary==null)return;
            if(!employee&&staffChat==null&&secondary!=null&&secondary.Log.Summary().Any(x=>x.Unread>0)&&!pair)
                employee=true;
            ChatClient person=(employee?secondary:primary)??throw new InvalidOperationException("Перезапустите Spira для загрузки настроек.");
            var dialog=employee?staffChat:mainChat;
            if(dialog==null){
                dialog=new ChatWindow(this,person,employee,lab!=null,pair);
                if(employee)staffChat=dialog;else mainChat=dialog;
                dialog.Closed+=(_,_)=>{if(employee)staffChat=null;else mainChat=null;};
            }
            if(pair){
                var work=SystemParameters.WorkArea;
                dialog.WindowStartupLocation=WindowStartupLocation.Manual;
                dialog.Width=Math.Min(525,Math.Max(430,(work.Width-32)/2));
                dialog.Left=employee?Math.Min(work.Right-dialog.Width,work.Left+work.Width/2+5):Math.Max(work.Left,work.Left+work.Width/2-5-dialog.Width);
                dialog.Top=work.Top+Math.Max(0,(work.Height-dialog.Height)/2);
            }
            dialog.Show();dialog.WindowState=WindowState.Normal;dialog.Activate();
        }catch(Exception e){MessageBox.Show("Не удалось открыть сообщения. "+e.Message,"Spira");}
    }
    internal void StartChatMode(bool pair) {
        if(pair){
            if(domainMode){MessageBox.Show("Для песочницы запустите переносную копию Spira.","Spira");return;}
            OpenChat(false,true);OpenChat(true,true);
        }
        if(tray!=null&&(!pair||mainChat!=null))Hide();
    }
    void CloseChat() {
        primary?.Dispose();secondary?.Dispose();lab?.Dispose();
        mainChat?.Close();staffChat?.Close();
    }
    void RefreshChatTheme(){mainChat?.Theme();staffChat?.Theme();}
    FrameworkElement ChatSettings(){
        var section=Col(Divider(),Split(H("Личные сообщения"),Button("Открыть",()=>OpenChat(),true,true)),
            Gap(Info(chatError??(lab!=null||!domainMode?"Песочница · два локальных профиля и 150 вымышленных сотрудников. Связи с доменом нет.":"Внутренний сервер · "+primary?.Status)),0,8),
            Gap(Info("Переписка хранится в профиле Windows до ручной очистки. В отчёты и резервную копию мониторинга она не входит."),0,6));
        if(!domainMode)section.Children.Add(Gap(Button("Открыть оба окна песочницы",()=>StartChatMode(true),true),0,10));
        if(Paths.Installed){
            const string sub=@"Software\Microsoft\Windows\CurrentVersion\Run";
            using var key=Registry.CurrentUser.OpenSubKey(sub);
            var startup=new CheckBox{Content="Запускать Spira в трее при входе в Windows",Foreground=Palette.Text,
                IsChecked=key?.GetValue("Spira")!=null,FontSize=14};
            startup.Click+=(_,_)=>{
                try{
                    using var run=Registry.CurrentUser.CreateSubKey(sub);
                    if(startup.IsChecked==true)run.SetValue("Spira","\""+Environment.ProcessPath+"\" --tray");
                    else run.DeleteValue("Spira",false);
                }catch(Exception e){startup.IsChecked=startup.IsChecked!=true;MessageBox.Show(this,e.Message,"Spira");}
            };
            section.Children.Add(Gap(startup,0,14));
        }
        return Gap(section,0,7);
    }
    string SupportReport(PointData? sample) {
        var sb=new StringBuilder("Spira 0.3.1   ·   "+Environment.MachineName+Environment.NewLine);
        sb.AppendLine(Report(store,sample));
        foreach(string key in new[]{"anomaly","events"}){
            try{
                var sheet=CollectSection(key,sample);
                sb.AppendLine().AppendLine(sheet.Name);
                int cols=key=="events"?4:sheet.Headers.Length;
                sb.AppendLine(string.Join("   ·   ",sheet.Headers.Take(cols)));
                foreach(var row in sheet.Rows.Take(8))sb.AppendLine(string.Join("   ·   ",row.Take(cols)));
                if(sheet.Rows.Count==0)sb.AppendLine("Нет записей.");
            }catch{sb.AppendLine("Раздел недоступен.");}
        }
        return sb.ToString();
    }
}
