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
            Thread.Sleep(5200);
            var point=db.Last()!;
            Check(point.Top.Count==5,"Processes");
            Check(point.TopTime<=point.Time,"Top time at or before sample");
            Check(point.Time>=now+5,"Scheduled sampling");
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
        var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};
        var win=new Shell(true);win.TestUI();
        app.Shutdown();
        File.AppendAllText("results.txt","PASS\n");
        return 0;
    }
}
internal partial class Shell{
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
        Width=900;Height=620;
        for(int i=0;i<8;i++){metric=i;span=i%3;Overview();Pump(100);}
        Close();
    }
}
#endif
