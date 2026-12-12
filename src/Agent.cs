global using System;
global using System.IO;
global using System.Collections.Generic;
global using System.Linq;
global using System.Diagnostics;
global using System.Text;
global using System.Text.Json;
global using System.Threading;
global using System.Threading.Tasks;
global using Microsoft.Win32;
using Microsoft.Data.Sqlite;
using System.ServiceProcess;

namespace Spira;

internal static class Paths {
    internal const string Service="SpiraAgent";
    public static bool Installed=>File.Exists(Path.Combine(AppContext.BaseDirectory,"service.mode"));
    public static string Local=>Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Spira");
#if QA
    public static string Root => Environment.GetEnvironmentVariable("SPIRA_TEST_DIR")??throw new InvalidOperationException();
#else
    public static string Root => Installed ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),"Spira") : Path.Combine(AppContext.BaseDirectory,"Data");
#endif
    public static string Profile => Installed?Local:Root;
    public static long Now=>DateTimeOffset.UtcNow.ToUnixTimeSeconds();
    public static DateTime At(long t)=>DateTimeOffset.FromUnixTimeSeconds(t).LocalDateTime;
    public static void Write(string file,string body){
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        string tmp=file+"."+Guid.NewGuid().ToString("N")+".tmp";
        File.WriteAllText(tmp,body,new UTF8Encoding(false));
        File.Move(tmp,file,true);
    }
    public static void Fault(string dir,Exception err){
        try{
            string file=Path.Combine(dir,"last-error.log");Directory.CreateDirectory(dir);
            File.WriteAllText(file,DateTime.Now.ToString("s")+" "+err.GetType().Name+" "+err.Message);
        }catch{}
    }
}
public sealed record Policy(int Seconds=15,int Days=7){
    public bool Valid=>Seconds is 5 or 15 or 30 or 60 && Days is >=1 and <=30;
    public static Policy Load(string dir){
        string path=Path.Combine(dir,"settings.json");
        if(!File.Exists(path))return new();
        var p=JsonSerializer.Deserialize<Policy>(File.ReadAllText(path));
        return p?.Valid==true?p:throw new InvalidDataException("Проверьте settings.json");
    }
    public void Save(string dir){
        if(!Valid)throw new ArgumentOutOfRangeException();
        Paths.Write(Path.Combine(dir,"settings.json"),JsonSerializer.Serialize(this));
    }
}
public sealed record Proc(string Name,double? Cpu,long Ram);
public sealed record PointData(long Time, double? Cpu,double Ram,double? Gpu,double? Disk,double? Temp,double? Vram,double? Rx,double? Tx,List<Proc> Top, int Period,long? TopTime=null){
    public double? Metric(int id)=>id switch{0=>Cpu,1=>Ram,2=>Gpu,3=>Disk,4=>Temp,5=>Vram,6=>Rx,7=>Tx,_=>null};
}
public sealed record Peak(long Time,double? Value);
public sealed partial class Store(string dir){
    public string FileName=>Path.Combine(dir,"telemetry.db");
    public void Backup(string folder){
        if(!File.Exists(FileName))throw new FileNotFoundException("Ещё нет исходной базы.");
        Directory.CreateDirectory(folder);
        string dest=Path.Combine(folder,"telemetry.db");
        using(var unique=new FileStream(dest,FileMode.CreateNew,FileAccess.Write)){}
        using var source=Open(false);
        using var target=new SqliteConnection(new SqliteConnectionStringBuilder{DataSource=dest,Mode=SqliteOpenMode.ReadWrite,Pooling=false}.ToString());
        target.Open();
        source.BackupDatabase(target);
        using var check=target.CreateCommand();
        check.CommandText="PRAGMA quick_check";
        if(!Equals(check.ExecuteScalar(),"ok"))throw new InvalidDataException("Проверка резервной копии не пройдена.");
        Policy.Load(dir).Save(folder);
    }
    SqliteConnection Open(bool write){
        var db=new SqliteConnection(new SqliteConnectionStringBuilder{
            DataSource=FileName,Mode=write?SqliteOpenMode.ReadWriteCreate:SqliteOpenMode.ReadOnly,
            Pooling=false,DefaultTimeout=4}.ToString());
        try{db.Open();return db;}catch{db.Dispose();throw;}
    }
    public void Init(){
        Directory.CreateDirectory(dir);
        using var db=Open(true); using var c=db.CreateCommand();
        c.CommandText="""
            PRAGMA journal_mode=DELETE;
            PRAGMA auto_vacuum=INCREMENTAL;
            CREATE TABLE IF NOT EXISTS samples(t INTEGER PRIMARY KEY,cpu REAL,ram REAL,gpu REAL,disk REAL,temp REAL,vram REAL,rx REAL,tx REAL,period INTEGER NOT NULL);
            CREATE TABLE IF NOT EXISTS tasks(t INTEGER PRIMARY KEY,body TEXT NOT NULL);
            CREATE TABLE IF NOT EXISTS updates(t INTEGER PRIMARY KEY,body TEXT NOT NULL);
            CREATE TABLE IF NOT EXISTS links(t INTEGER PRIMARY KEY,state INTEGER NOT NULL);
            PRAGMA user_version=1;
            """;
        c.ExecuteNonQuery();
    }
    static void Add(SqliteCommand c,string key,object? v)=>c.Parameters.AddWithValue(key,v??DBNull.Value);
    public void Record(PointData s,bool top){
        using var db=Open(true);
        using var tx=db.BeginTransaction();
        using var c=db.CreateCommand();c.Transaction=tx;
        c.CommandText="INSERT OR REPLACE INTO samples VALUES($t,$c,$r,$g,$d,$h,$v,$rx,$tx,$p)";
        Add(c,"$t",s.Time);Add(c,"$c",s.Cpu);Add(c,"$r",s.Ram);Add(c,"$g",s.Gpu);Add(c,"$d",s.Disk);
        Add(c,"$h",s.Temp);Add(c,"$v",s.Vram);Add(c,"$rx",s.Rx);Add(c,"$tx",s.Tx);Add(c,"$p",s.Period);
        c.ExecuteNonQuery();
        if(top){
            c.CommandText="INSERT OR REPLACE INTO tasks VALUES($t,$json)";
            Add(c,"$json",JsonSerializer.Serialize(s.Top));
            c.ExecuteNonQuery();
        }
        tx.Commit();
    }
    public void Prune(long cutoff){
        using var db=Open(true);
        using var c=db.CreateCommand();
        c.CommandText="DELETE FROM samples WHERE t<$t; DELETE FROM tasks WHERE t<$t; DELETE FROM updates WHERE t<$t; DELETE FROM links WHERE t<$t; PRAGMA incremental_vacuum(128);";
        Add(c,"$t",cutoff);c.ExecuteNonQuery();
    }
    public void Inventory(long when){
        using var db=Open(true);using var c=db.CreateCommand();
        c.CommandText="SELECT t,body FROM updates ORDER BY t DESC LIMIT 1";
        string? prev=null;
        using(var rd=c.ExecuteReader()){if(rd.Read())prev=rd.GetString(1);}
        var list=Inspect.Software().ToArray();
        if(list.Length==0)return;
        var body=JsonSerializer.Serialize(list);
        if(prev==body)return;
        c.CommandText="INSERT OR REPLACE INTO updates VALUES($t,$body)";
        Add(c,"$t",when);Add(c,"$body",body);c.ExecuteNonQuery();
    }
    public List<string> Changes(){
        var lines=new List<string>();if(!File.Exists(FileName))return lines;
        using var db=Open(false);using var c=db.CreateCommand();
        c.CommandText="SELECT t,body FROM updates ORDER BY t DESC LIMIT 2";
        using var rd=c.ExecuteReader();
        if(!rd.Read())return lines;
        var t=Paths.At(rd.GetInt64(0));var cur=JsonSerializer.Deserialize<string[]>(rd.GetString(1))!;
        if(!rd.Read())return lines;
        var prev=JsonSerializer.Deserialize<string[]>(rd.GetString(1))!;
        lines.AddRange(cur.Except(prev).Select(n=>$"{t:dd.MM HH:mm}    +   {n}"));
        lines.AddRange(prev.Except(cur).Select(n=>$"{t:dd.MM HH:mm}    −   {n}"));return lines;
    }
    static double? Num(SqliteDataReader r,int i)=>r.IsDBNull(i)?null:r.GetDouble(i);
    public PointData? Last(long at=long.MaxValue){
        if(!File.Exists(FileName))return null;
        using var db=Open(false);using var c=db.CreateCommand();
        c.CommandText="SELECT s.*,p.body,p.t FROM samples s LEFT JOIN tasks p ON p.t=(SELECT MAX(t) FROM tasks WHERE t<=s.t AND t>=s.t-65) WHERE s.t<=$until ORDER BY s.t DESC LIMIT 1";
        Add(c,"$until",at);
        using var r=c.ExecuteReader();
        if(!r.Read())return null;
        return new PointData(r.GetInt64(0),Num(r,1),r.GetDouble(2),Num(r,3),Num(r,4),Num(r,5),Num(r,6),Num(r,7),Num(r,8),
            r.IsDBNull(10)?new():JsonSerializer.Deserialize<List<Proc>>(r.GetString(10))??new(),r.GetInt32(9),r.IsDBNull(11)?null:r.GetInt64(11));
    }
    public List<Peak> Series(int k,long start,long end,int buckets){
        List<Peak> points=new();
        if(!File.Exists(FileName))return points;
        string col=new[]{"cpu","ram","gpu","disk","temp","vram","rx","tx"}[k];
        using var db=Open(false);using var c=db.CreateCommand();
        // SQLite returns t from the row that supplied the single MAX aggregate.
        c.CommandText=$"SELECT t, MAX({col}) FROM samples WHERE t BETWEEN $a AND $b GROUP BY (t-$a)/$step ORDER BY t";
        Add(c,"$a",start);Add(c,"$b",end);Add(c,"$step",Math.Max(1L,(end-start+1+buckets-1)/buckets));
        using var r=c.ExecuteReader();
        while(r.Read())points.Add(new Peak(r.GetInt64(0),Num(r,1)));
        return points;
    }
}
internal sealed class Collector(string path) : IDisposable {
    readonly CancellationTokenSource stop=new();
    Task? loop;
    public volatile PointData? Current;
    public volatile string? Error;
    public void Start()=>loop=Task.Run(Run);
    async Task Run(){
        var token=stop.Token;
        try{
            var store=new Store(path);store.Init();
            using var probe=new Probe();
            long tasks=0,clean=0,scan=0,link=0;
            Policy? last=null;
            while(!token.IsCancellationRequested){
                int delay=15;
                try{
                    var cfg=Policy.Load(path);delay=cfg.Seconds;
                    var now=Paths.Now;
                    if(now>=clean||last!=cfg){store.Prune(now-cfg.Days*86400L);clean=now+300;last=cfg;}
                    var data=probe.Take(cfg.Seconds);
                    store.Record(data,now>=tasks);
                    Current=data with{TopTime=data.Time};Error=null;
                    if(now>=tasks)tasks=now+(data.Cpu==null?1:60);
                    if(now>=link){link=now+60;store.RecordLink(now,LinkReading.State());}
                    if(now>=scan){scan=now+3600;store.Inventory(now);}
                    if(data.Cpu==null)delay=1;
                }catch(Exception e){Error=e.Message;Paths.Fault(path,e);}
                await Task.Delay(TimeSpan.FromSeconds(delay),token);
            }
        }catch(OperationCanceledException) when(token.IsCancellationRequested){}catch(Exception e){Error=e.Message;Paths.Fault(path,e);throw;}
    }
    public Task End=>loop!;
    public void Dispose(){stop.Cancel();try{loop?.Wait(5000);}catch{}}
}
internal sealed class Agent : ServiceBase{
    Collector? collector;
    public Agent(){ServiceName=Paths.Service;CanStop=true;CanShutdown=true;AutoLog=false;}
    protected override void OnStart(string[] args){
        if(!Paths.Installed)throw new InvalidOperationException();
        collector=new Collector(Paths.Root);collector.Start();
        _=collector.End.ContinueWith(t=>{if(t.IsFaulted){ExitCode=1;Stop();}});
    }
    protected override void OnShutdown()=>OnStop();
    protected override void OnStop()=>collector?.Dispose();
}


