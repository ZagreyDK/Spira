#if QA
namespace Spira;

internal static class Acceptance{
    static readonly List<string> failures=new();
    static void Verify(string name,Func<bool> fn){
        try{if(fn()){SelfTest.Check(true,name);return;}}
        catch(Exception ex){File.AppendAllText("results.txt",ex.GetBaseException().Message+"\n");}
        failures.Add(name);
        File.AppendAllText("results.txt","FAIL "+name+"\n");
    }
    public static void Run(){
        // Real databases with no connection to the installed service.
        long now=1790000100;
        var db=new Store(Path.Combine(Environment.CurrentDirectory,"AnalysisQA"));
        db.Init();
        void Fill(int minutes, int raised){
            for(int i=0;i<minutes;i++)db.Record(new(now-i*60,i<raised?85:12,44,null,4,null,null,1,1,new(),60),false);
        }
        Finding CpuAt(long t)=>db.Analyze(t)[0];
        Fill(15,15);
        Verify("Short history stays in learning mode",()=>{var a=CpuAt(now);if(a==null)return false;return !a.Ready&&!a.High;});
        Fill(155,15);
        Verify("Sustained CPU increase compared to 12 percent",()=>{var a=CpuAt(now);if(a==null)return false;return a.Ready&&a.High&&a.Normal==12;});
        Verify("Old data cannot trigger a new incident",()=>{var a=CpuAt(now+1800);if(a==null)return false;return !a.Ready&&!a.High;});
        Fill(15,1);
        Verify("One spike is not an anomaly",()=>{var a=CpuAt(now);if(a==null)return false;return a.Ready&&!a.High;});
        Verify("Missing GPU is never a measured zero",()=>{
            var item=db.Analyze(now)[2];
            return !item.Ready&&!item.High&&item.Recent==null;
        });
        Verify("Link history is kept then pruned",()=>{
            db.RecordLink(now-3600,1);db.RecordLink(now,0);
            int Count()=>db.Links(now-7200).Count;
            bool both=Count()==2;db.Prune(now-600);return both&&Count()==1;
        });
        foreach(string key in new[]{"hardware","apps","network","disk","power","services","tasks","startup","events"}){
            Verify("Read local fields "+key,()=>{
                var sheet=Catalog.Load(key);
                if(sheet==null)return false;
                string[] headers=sheet.Headers;List<string[]> rows=sheet.Rows;
                File.AppendAllText("results.txt",key+" rows "+rows.Count+"\n");
                bool optional=key is "events" or "startup" or "power";
                return (rows.Count>0||optional)&&headers.Length>=2&&rows.All(r=>r.Length==headers.Length);
            });
        }
        foreach(string format in new[]{"pdf","xlsx","json"}){
            Verify("Report with Cyrillic and text values "+format,()=>{
                Sheet[] sheets={new("Проверка",["Поле","Значение"],new(){new[]{"Строка","=2+2"},new[]{"Нагрузка","Тест кириллицы"}},"Один ПК")};
                string dest=Path.GetFullPath("test."+format);
                Reports.Write(dest,sheets);
                return File.Exists(dest)&&new FileInfo(dest).Length>100;
            });
        }
        Verify("Notification area icon and restore action",()=>{
            int restored=0;
            using var tray=new TrayHost(()=>restored++,()=>{},()=>{});
            bool exists=tray.Icon.Visible;
            tray.Icon.ContextMenuStrip!.Items[0].PerformClick();
            return exists&&restored==1;
        });
        if(failures.Count>0)throw new Exception("Checks failed: "+string.Join(", ",failures));
    }
}
#endif
