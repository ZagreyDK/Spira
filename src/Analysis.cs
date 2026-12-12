using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
namespace Spira;

public sealed record LinkReading(long Time,int Code){
    public static int State(){
        // Network List Manager uses the state already known to Windows. No active probes.
        object? nlm=null;
        try{
            nlm=Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("DCB00C01-570F-4A9B-8D69-199FDBA5723B"),true)!)!;
            dynamic manager=nlm;
            return manager.IsConnectedToInternet?2:manager.IsConnected?1:0;
        }catch{
            try{return NetworkInterface.GetIsNetworkAvailable()?3:0;}catch{return 4;}
        }finally{if(nlm!=null&&Marshal.IsComObject(nlm))Marshal.ReleaseComObject(nlm);}
    }
    public static string Describe(int code)=>code switch{
        0=>"Нет подключения",1=>"Локальная сеть",2=>"Доступ в интернет",3=>"Адаптер активен",_=>"Нет данных"};
}
public sealed record Finding(int Index,string Name,bool Ready,bool High,double? Normal,double? Recent,double? Threshold,int Count,string Advice);
public sealed partial class Store{
    public void RecordLink(long t,int state){
        using var db=Open(true);using var c=db.CreateCommand();
        c.CommandText="INSERT OR REPLACE INTO links VALUES($t,$s)";Add(c,"$t",t);Add(c,"$s",state);c.ExecuteNonQuery();
    }
    public List<LinkReading> Links(long since){
        var rows=new List<LinkReading>();
        if(!File.Exists(FileName))return rows;
        using var db=Open(false);using var c=db.CreateCommand();
        c.CommandText="SELECT count(*) FROM sqlite_master WHERE type='table' AND name='links'";
        if(Convert.ToInt32(c.ExecuteScalar())==0)return rows;
        c.CommandText="SELECT t,state FROM links WHERE t>=$a ORDER BY t DESC";Add(c,"$a",since);
        using var r=c.ExecuteReader();
        while(r.Read())rows.Add(new(r.GetInt64(0),r.GetInt32(1)));
        return rows;
    }
    static double Median(double[] x){
        Array.Sort(x);return (x[x.Length/2]+x[(x.Length-1)/2])/2;
    }
    public Finding[] Analyze(long now){
        // Use one vote per five minutes. Ignore incomplete intervals and pauses in monitoring.
        string[] labels={"Процессор","Память","Видеокарта","Диск"};
        string[] advice={"Посмотрите процессы с высокой загрузкой ЦП в «Обзоре».","Сравните запущенные программы и потребление памяти.","Проверьте, работает ли приложение с аппаратным ускорением.","Проверьте занятость диска и оставшееся место."};
        var bins=labels.Select(_=>new Dictionary<int,double>()).ToArray();
        if(File.Exists(FileName)){
            using var db=Open(false);using var cmd=db.CreateCommand();
            cmd.CommandText="""
              SELECT CAST(($now-t)/300 AS INTEGER), AVG(cpu), AVG(ram), AVG(gpu), AVG(disk),
                 SUM(IIF(cpu IS NULL,0,period)), SUM(IIF(ram IS NULL,0,period)),
                 SUM(IIF(gpu IS NULL,0,period)), SUM(IIF(disk IS NULL,0,period)),max(t)-min(t)
              FROM samples WHERE t BETWEEN $now-604799 AND $now GROUP BY 1
              """;
            Add(cmd,"$now",now);
            using var r=cmd.ExecuteReader();
            while(r.Read()){
                if(r.GetInt64(9)<150)continue;
                int id=r.GetInt32(0);
                for(int i=0;i<4;i++)if(!r.IsDBNull(i+1)&&r.GetInt64(i+5)>=180)bins[i][id]=r.GetDouble(i+1);
            }
        }
        return labels.Select((label,i)=>{
            var history=bins[i].Where(x=>x.Key>=3).Select(x=>x.Value).ToArray();
            var recent=bins[i].Where(x=>x.Key<3).Select(x=>x.Value).ToArray();
            bool ready=history.Length>=24&&recent.Length==3;
            double? baseline=history.Length==0?null:Median(history);
            double? change=baseline==null?null:Math.Max(i==1?12:20,4.45*Median(history.Select(x=>Math.Abs(x-baseline.Value)).ToArray()));
            double? threshold=baseline+change;
            return new Finding(i,label,ready,ready&&recent.All(v=>v>=threshold),baseline,recent.Length==3?recent.Average():null,threshold,history.Length,advice[i]);
        }).ToArray();
    }
}
