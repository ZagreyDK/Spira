#if QA
using Microsoft.Data.Sqlite;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
namespace Spira;

internal static class SelfTest {
    public static void Check(bool state,string label){
        if(!state)throw new Exception(label);
        File.AppendAllText("results.txt","OK   "+label+"\n");
    }
    public static int Run(){
        File.WriteAllText("results.txt","Test · "+DateTime.Now.ToString("s")+"\n");
        Directory.CreateDirectory(Paths.Root);
        var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};
        Acceptance.Run();
        Task.Run(ChatQA.Network).GetAwaiter().GetResult();
        var db=new Store(Paths.Root);db.Init();
        var now=Paths.Now;
        Check(Policy.Load(Paths.Root)==new Policy(),"Default policy");
        new Policy(5,7).Save(Paths.Root);Check(Policy.Load(Paths.Root)==new Policy(5,7),"Settings round trip");
        Check(!new Policy(0,0).Valid,"Invalid policy");
        var sw=Stopwatch.StartNew();
        using(var writer=new Collector(Paths.Root)){
            writer.Start();
            while(sw.Elapsed.TotalSeconds<16 && (writer.Current?.Cpu==null||writer.Current?.Cpu<0)){
                if(writer.Error!=null)throw new Exception(writer.Error);
                Thread.Sleep(150);
            }
            Check(writer.Current?.Cpu is >=0 and <=100,"Real CPU");
            Check(writer.Current?.Ram is >0 and <=100,"Real memory");
            var initial=writer.Current!.Time;
            var wait=Stopwatch.StartNew();
            while(writer.Current.Time==initial&&wait.Elapsed.TotalSeconds<12)Thread.Sleep(100);
            var point=db.Last()!;
            Check(point.Top.Count==5,"Processes");
            Check(point.TopTime<=point.Time,"Top time at or before sample");
            Check(point.Time>=initial+5&&point.Time<=initial+12,"Scheduled sampling");
            string status=$"CPU={point.Cpu} RAM={point.Ram} Disk={point.Disk} GPU={point.Gpu} VRAM={point.Vram} Temp={point.Temp} Rx={point.Rx} Tx={point.Tx}";
            File.AppendAllText("results.txt",status+"\n");
            Check(writer.Error==null,"No collector errors");
        }
        Check(Snapshot.Get().Diff(Snapshot.Get()).Contains("ОЗУ"),"Compare real snapshots");
        Check(Inspect.Errors().Count<=100,"Event log");
        var folder=Inspect.Size(Paths.Root,default);
        Check(folder.Size>0&&folder.Files>=2,"Read-only folder size");
        var processes=Enumerable.Range(1,5).Select(i=>new Proc("TestApp"+i,1.9*(6-i),120*(6-i))).ToList();
        var sample=new PointData(now-8*86400,75,47,null,null,null,null,null,null,processes,15);
        db.Record(sample,true);
        Check(db.Last(sample.Time)?.Gpu is null,"Absent sensor remains null");
        db.Prune(now-7*86400);Check(db.Last(sample.Time)==null,"Retention older sample deleted");
        // Populate only the isolated test database, using the same schema.
        using(var conn=new SqliteConnection("Data Source="+db.FileName+";Pooling=False")){
            conn.Open();
            using var cmd=conn.CreateCommand();
            cmd.CommandText="DELETE FROM samples; DELETE FROM tasks; DELETE FROM updates;";
            cmd.ExecuteNonQuery();
            using(var tx=conn.BeginTransaction()){
                cmd.Transaction=tx;
                cmd.CommandText="INSERT INTO samples VALUES($t,$cpu,46.13,12.4,8.24,56,573.5,23.1,2.1,15);";
                var t=cmd.Parameters.Add("$t",SqliteType.Integer);var v=cmd.Parameters.Add("$cpu",SqliteType.Real);
                using var top=conn.CreateCommand();top.Transaction=tx;
                top.CommandText="INSERT INTO tasks VALUES($t,$b)";
                var stamp=top.Parameters.Add("$t",SqliteType.Integer);
                top.Parameters.AddWithValue("$b",JsonSerializer.Serialize(processes));
                var rand=new Random(471);
                for(int i=0;i<40320;i++){
                    long ts=now-i*15;
                    t.Value=ts;v.Value=i==120?92:Math.Clamp(22+12*Math.Sin(i/8d)+rand.NextDouble()*18,3,68);
                    cmd.ExecuteNonQuery();
                    if(i%4==0){stamp.Value=ts;top.ExecuteNonQuery();}
                }
                tx.Commit();
            }
        }
        db.Inventory(now);
        File.AppendAllText("results.txt",$"7 days · {new FileInfo(db.FileName).Length} bytes\n");
        var values=db.Series(0,now-604800,now,64);
        Check(values.Count==64 && values.MaxBy(x=>x.Value)?.Time==now-1800,"Retained peak timestamp for 40,320 samples");
        Check(db.Last(now-1800)?.Cpu==92,"Lookup by timestamp");
        var backup=Path.Combine(Environment.CurrentDirectory,"Backup");
        db.Backup(backup);
        Check(new Store(backup).Last(now-1800)?.Cpu==92&&Policy.Load(backup).Seconds==5,"Backup opens with correct data and settings");

        var win=new Shell(true);win.TestUI();
        var live=new Shell();
        live.TestTray();
        app.Shutdown();
        File.AppendAllText("results.txt","PASS\n");
        return 0;
    }
}
internal partial class Shell{
    internal void TestTray(){
        WindowStartupLocation=WindowStartupLocation.Manual;Left=-3000;Top=10;
        ShowInTaskbar=false;tipShown=true;
        Show();
        SelfTest.Check(tray!=null&&tray.Icon.Visible,"Tray icon present on live window");
        Close();
        SelfTest.Check(!IsVisible&&!closed,"Close hides window without losing agent");
        tray!.Alerts(2);
        SelfTest.Check(tray!.Icon.Text.Contains("Отклонений 2"),"Tray exposes the number of anomalies when hidden");
        tray.Alerts(0);
        SelfTest.Check(!tray.Icon.Text.Contains("Отклонений"),"Tray clears resolved anomalies");
        tray!.Icon.ContextMenuStrip!.Items[0].PerformClick();
        SelfTest.Check(IsVisible,"Menu restores hidden window");
        tray.Icon.ContextMenuStrip.Items[3].PerformClick();
        SelfTest.Check(page==4,"Tray links to settings");
        tray.Icon.ContextMenuStrip.Items[4].PerformClick();
        SelfTest.Check(closed,"Exit actually closes");
    }
    internal void TestUI(){
        static void Pump(int ms){
            var frame=new DispatcherFrame();
            var timer=new DispatcherTimer(){Interval=TimeSpan.FromMilliseconds(ms)};
            timer.Tick+=(_,_)=>{frame.Continue=false;timer.Stop();};
            timer.Start();Dispatcher.PushFrame(frame);
        }
        WindowStartupLocation=WindowStartupLocation.Manual;Left=-3000;Top=10;Height=862;
        ShowInTaskbar=false;running=true;last=store.Last();
        LayoutShell();Show();Pump(350);
        ChatPreview(Pump);
        SelfTest.Check(!Report(store,last).Contains("TestApp"),"Report excludes process names");
        for(int i=0;i<6;i++){
            Palette.Dark=i==5;page=i%5;LayoutShell();Pump(390);
            var element=(FrameworkElement)Content;
            element.UpdateLayout();
            var render=new RenderTargetBitmap((int)element.ActualWidth,(int)element.ActualHeight,96,96,PixelFormats.Pbgra32);
            render.Render(element);
            var img=new PngBitmapEncoder();img.Frames.Add(BitmapFrame.Create(render));
            using var png=File.Create("ui"+i+".png");img.Save(png);
            SelfTest.Check(center.Content!=null,"WPF screen "+i);
        }
        string[] labels={"Паспорт ПК","Программы","Сеть","Аккумулятор","Автозагрузка","События","Аномалии","Экспорт"};
        foreach(var label in labels)SelfTest.Check(tabs.Contains(label),"Navigation "+label);
        for(int i=5;i<=12;i++){
            int old=page;
            Go(i);Pump(180);
            for(int j=0;j<90&&AllText().Any(t=>t.StartsWith("Читаю")||t.StartsWith("Собираю"));j++)Pump(140);
            var texts=AllText().ToList();
            SelfTest.Check(old!=page&&texts.Count>=3&&!texts.Any(t=>t.StartsWith("Не удалось")||t.StartsWith("Читаю")),"Page content "+i);
            if(i==6){
                var input=Tree(center).OfType<System.Windows.Controls.TextBox>().First();
                input.Text="ZZZ-nonexistent-243908323658";Pump(200);
                SelfTest.Check(AllText().Any(v=>v.Contains("Ничего не найдено")),"Software search filters rows");
                input.Clear();Pump(140);
            }
            if(i==12){
                var checkboxes=Tree(center).OfType<System.Windows.Controls.CheckBox>().ToList();
                SelfTest.Check(checkboxes.Count>=8&&checkboxes.Count(t=>t.IsChecked==true)==1,"Only summary enabled by default");
            }
            var grid=(FrameworkElement)Content;
            var bmp=new RenderTargetBitmap((int)grid.ActualWidth,(int)grid.ActualHeight,96,96,PixelFormats.Pbgra32);
            bmp.Render(grid);
            var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(bmp));
            using var png=File.Create("new"+i+".png");encoder.Save(png);
        }
        static IEnumerable<DependencyObject> Tree(DependencyObject parent){
            for(int n=0;n<VisualTreeHelper.GetChildrenCount(parent);n++){
                var child=VisualTreeHelper.GetChild(parent,n);
                yield return child;
                foreach(var c in Tree(child))yield return c;
            }
        }
        IEnumerable<string> AllText()=>Tree(center).OfType<System.Windows.Controls.TextBlock>().Select(t=>t.Text);
        var safe=CollectSection("summary",last);
        SelfTest.Check(!JsonSerializer.Serialize(safe).Contains(Environment.MachineName,StringComparison.OrdinalIgnoreCase)&&!JsonSerializer.Serialize(safe).Contains("TestApp"),"Summary excludes computer and process names");
        var large=new Sheet("Пример",new[]{"Название","Версия","Дата"},Enumerable.Range(1,350).Select(i=>new[]{"Тест "+i,"Версия 0.3.1",DateTime.Today.ToShortDateString()}).ToList(),"Синтетические строки");
        foreach(var ext in new[]{"json","pdf","xlsx"}){
            var file=System.IO.Path.GetFullPath("bulk."+ext);
            var task=Task.Run(()=>Reports.Write(file,new[]{safe,large}));
            while(!task.IsCompleted)Pump(40);
            task.GetAwaiter().GetResult();
            SelfTest.Check(new FileInfo(file).Length>1000,"Multi-section export "+ext);
        }
        Go(0);Width=955;Height=620;
        for(int i=0;i<8;i++){metric=i;span=i%3;Overview();Pump(100);}
        Close();
    }
}
#endif
