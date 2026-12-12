using System.Runtime.InteropServices;
using System.Net.NetworkInformation;
using System.Diagnostics.Eventing.Reader;
using System.Globalization;
using System.Security;

namespace Spira;

internal sealed class Probe:IDisposable {
    [StructLayout(LayoutKind.Sequential)] struct Mem{public uint Size,Load;public ulong Total,Avail,Page,PageAvail,Virtual,Vavail,Ext;}
    [DllImport("kernel32.dll")]static extern bool GlobalMemoryStatusEx(ref Mem mem);
    [DllImport("kernel32.dll")]static extern bool GetSystemTimes(out long idle,out long kernel,out long user);
    [DllImport("pdh.dll",CharSet=CharSet.Unicode)]static extern uint PdhOpenQuery(string? file,nint user,out nint query);
    [DllImport("pdh.dll",CharSet=CharSet.Unicode)]static extern uint PdhAddEnglishCounter(nint query,string path,nint user,out nint counter);
    [DllImport("pdh.dll")]static extern uint PdhCollectQueryData(nint query);
    [DllImport("pdh.dll")]static extern uint PdhCloseQuery(nint query);
    [StructLayout(LayoutKind.Sequential)]struct Rate{public uint Status;public double Value;}
    [DllImport("pdh.dll")]static extern uint PdhGetFormattedCounterValue(nint counter,uint fmt,nint type,out Rate val);
    [StructLayout(LayoutKind.Sequential)]struct GpuUse{public uint Gpu,Mem;}
    [StructLayout(LayoutKind.Sequential)]struct GpuMem{public ulong Total,Free,Used;}
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("nvml.dll")]static extern int nvmlInit_v2();
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("nvml.dll")]static extern int nvmlDeviceGetHandleByIndex_v2(uint i,out nint device);
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("nvml.dll")]static extern int nvmlDeviceGetUtilizationRates(nint device,out GpuUse use);
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("nvml.dll")]static extern int nvmlDeviceGetTemperature(nint device,uint sensor,out uint temp);
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("nvml.dll")]static extern int nvmlDeviceGetMemoryInfo(nint device,out GpuMem mem);
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("nvml.dll")]static extern int nvmlShutdown();
    [DllImport("pdh.dll",CharSet=CharSet.Unicode)]static extern uint PdhGetFormattedCounterArray(nint counter,uint fmt,ref uint bytes,ref uint count,nint data);
    [StructLayout(LayoutKind.Sequential)]struct EngineItem{public nint Name;public Rate Rate;}
    nint query,counter,gpu,engine;bool nv;
    double? EngineLoad(){
        if(engine==0)return null;
        uint bytes=0,count=0;
        PdhGetFormattedCounterArray(engine,0x200,ref bytes,ref count,0);
        if(bytes==0||bytes>8000000)return null;
        var buffer=Marshal.AllocHGlobal((int)bytes);
        try{
            if(PdhGetFormattedCounterArray(engine,0x200,ref bytes,ref count,buffer)!=0)return null;
            var totals=new Dictionary<string,double>();int size=Marshal.SizeOf<EngineItem>();
            for(int i=0;i<count && (i+1)*size<=bytes;i++){
                var entry=Marshal.PtrToStructure<EngineItem>(buffer+i*size);
                if(entry.Rate.Status>1||!double.IsFinite(entry.Rate.Value))continue;
                string? name=Marshal.PtrToStringUni(entry.Name);
                int j=name?.IndexOf("luid_",StringComparison.Ordinal)??-1;if(j<0)continue;
                string key=name![j..];totals[key]=totals.GetValueOrDefault(key)+entry.Rate.Value;
            }
            return totals.Count==0?null:Math.Clamp(totals.Values.Max(),0,100);
        }finally{Marshal.FreeHGlobal(buffer);}
    }
    long idleLast,totalLast;
    Dictionary<string,(long Rx,long Tx)> previous=new();
    Dictionary<(int,string),double> ticks=new();
    long lastTime;
    public Probe(){
        try{
            if(PdhOpenQuery(null,0,out query)==0){
                PdhAddEnglishCounter(query,@"\PhysicalDisk(_Total)\% Idle Time",0,out counter);
                PdhAddEnglishCounter(query,@"\GPU Engine(*)\Utilization Percentage",0,out engine);
            }
        }catch{}
        try{
            nv=nvmlInit_v2()==0;
            if(nv&&nvmlDeviceGetHandleByIndex_v2(0,out gpu)!=0)gpu=0;
        }catch{}
    }
    public static (double available,double total) Ram(){
        var m=new Mem{Size=(uint)Marshal.SizeOf<Mem>()};
        if(!GlobalMemoryStatusEx(ref m))throw new IOException("Нет данных ОЗУ");
        return(m.Avail/1073741824d,m.Total/1073741824d);
    }
    public PointData Take(int sec){
        double? cpu=null,disk=null,load=null,temp=null,vram=null,rx=null,tx=null;
        long time=Stopwatch.GetTimestamp();
        double elapsed=lastTime==0?0:Stopwatch.GetElapsedTime(lastTime,time).TotalSeconds;
        lastTime=time;
        if(GetSystemTimes(out long idle,out long kernel,out long user)){
            long total=kernel+user;
            if(totalLast>0 && total>totalLast)cpu=Math.Clamp(100d-100d*(idle-idleLast)/(total-totalLast),0,100);
            totalLast=total;idleLast=idle;
        }
        var ram=Ram();
        var success=query!=0&&PdhCollectQueryData(query)==0;
        if(counter!=0&&success&&PdhGetFormattedCounterValue(counter,0x200,0,out var val)==0&&val.Status<2&&double.IsFinite(val.Value))
            disk=Math.Clamp(100-val.Value,0,100);
        if(gpu!=0)try{
            if(nvmlDeviceGetUtilizationRates(gpu,out var u)==0&&u.Gpu<=100)load=u.Gpu;
            if(nvmlDeviceGetTemperature(gpu,0,out uint h)==0&&h is >0 and <150)temp=h;
            if(nvmlDeviceGetMemoryInfo(gpu,out var m)==0&&m.Used<=m.Total)vram=m.Used/1048576d;
        }catch{}
        if(success)load=EngineLoad()??load;
        var next=new Dictionary<string,(long Rx,long Tx)>();
        try{
            foreach(var nic in NetworkInterface.GetAllNetworkInterfaces()){
                if(nic.OperationalStatus!=OperationalStatus.Up||nic.NetworkInterfaceType==NetworkInterfaceType.Loopback)continue;
                try{
                    var st=nic.GetIPStatistics();
                    next[nic.Id]=(st.BytesReceived,st.BytesSent);
                    if(elapsed>0 && previous.TryGetValue(nic.Id,out var prior)){
                        rx=(rx??0)+Math.Max(0,st.BytesReceived-prior.Rx)*8d/1000000/elapsed;
                        tx=(tx??0)+Math.Max(0,st.BytesSent-prior.Tx)*8d/1000000/elapsed;
                    }
                }catch(NetworkInformationException){}
            }
        }catch(NetworkInformationException){}
        previous=next;
        var curr=new Dictionary<(int,string),double>();
        var processes=new List<Proc>();
        foreach(var p in Process.GetProcesses()){
            using(p)try{
                if(p.Id==0)continue;
                var key=(p.Id,p.ProcessName);var score=p.TotalProcessorTime.TotalSeconds;
                curr[key]=score;
                double? usage=elapsed>0&&ticks.TryGetValue(key,out var old)&&score>=old?Math.Clamp((score-old)*100/elapsed/Environment.ProcessorCount,0,100):null;
                processes.Add(new Proc(key.ProcessName,usage==null?null:Math.Round(usage.Value,2),p.WorkingSet64>>20));
            }catch(Exception e)when(e is InvalidOperationException or System.ComponentModel.Win32Exception or NotSupportedException){}
        }
        ticks=curr;
        return new PointData(Paths.Now,cpu,100*(1-ram.available/ram.total),load,disk,temp,vram,rx,tx,
            processes.OrderByDescending(x=>x.Cpu).ThenByDescending(x=>x.Ram).Take(5).ToList(),sec);
    }
    public void Dispose(){if(query!=0)PdhCloseQuery(query);if(nv)nvmlShutdown();}
}
internal sealed record Snapshot(long Time,double Free,double Memory,long Uptime,string[] Software,string[] Startup) {
    public static Snapshot Get(){
        var d=Inspect.SystemDrive;
        return new(Paths.Now,d.AvailableFreeSpace/1073741824d,Probe.Ram().available,Environment.TickCount64/60000,Inspect.Software().ToArray(),Inspect.Startup().ToArray());
    }
    public string Diff(Snapshot other){
        var b=new StringBuilder();
        b.AppendLine($"{Paths.At(Time):dd.MM.yyyy HH:mm}    →    {Paths.At(other.Time):dd.MM.yyyy HH:mm}");
        b.AppendLine($"Свободный диск    {Free:N2} → {other.Free:N2} ГиБ     ({other.Free-Free:+0.00;-0.00;0})");
        b.AppendLine($"Доступно ОЗУ    {Memory:N2} → {other.Memory:N2} ГиБ");
        b.AppendLine($"Время после запуска ОС    {Uptime/60} ч {Uptime%60} мин → {other.Uptime/60} ч {other.Uptime%60} мин");
        void Delta(string title,string[] a,string[] x){
            b.AppendLine();b.AppendLine(title);
            var changes=x.Except(a).Select(s=>"+   "+s).Concat(a.Except(x).Select(s=>"−   "+s)).ToList();
            b.AppendLine(changes.Count>0?string.Join(Environment.NewLine,changes):"Без изменений");
        }
        Delta("Установленное ПО компьютера",Software,other.Software);
        Delta("Автозагрузка",Startup,other.Startup);
        return b.ToString();
    }
}
internal static class Inspect{
    public static DriveInfo SystemDrive=>new(Path.GetPathRoot(Environment.SystemDirectory)!);
    public static IEnumerable<string> Software(){
        var apps=new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach(var view in new[]{RegistryView.Registry64, RegistryView.Registry32}){
            using var hive=RegistryKey.OpenBaseKey(RegistryHive.LocalMachine,view);
            using var root=hive.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall");
            if(root==null)continue;
            foreach(string k in root.GetSubKeyNames())try{
                using var item=root.OpenSubKey(k);
                if(item?.GetValue("DisplayName") is string name&&!string.IsNullOrWhiteSpace(name)&&item.GetValue("SystemComponent") is not 1)
                    apps.Add((name+" "+item.GetValue("DisplayVersion")).Trim());
            }catch(Exception ex)when(ex is SecurityException or IOException or UnauthorizedAccessException){}
        }
        return apps;
    }
    public static IEnumerable<string> Startup(){
        var result=new SortedSet<string>();
        foreach(var h in new[]{RegistryHive.LocalMachine,RegistryHive.CurrentUser})
            foreach(var v in new[]{RegistryView.Registry32,RegistryView.Registry64}){
                if(h==RegistryHive.CurrentUser&&v==RegistryView.Registry32)continue;
                using var hive=RegistryKey.OpenBaseKey(h,v);
                using var key=hive.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run");
                if(key!=null)foreach(var k in key.GetValueNames())result.Add($"{h} {v}   {k}");
            }
        foreach(var sp in new[]{Environment.SpecialFolder.Startup,Environment.SpecialFolder.CommonStartup}){
            var dir=Environment.GetFolderPath(sp);
            if(Directory.Exists(dir))foreach(var f in Directory.GetFiles(dir))if(!f.EndsWith("desktop.ini",StringComparison.OrdinalIgnoreCase))result.Add(sp+"   "+Path.GetFileName(f));
        }
        return result;
    }
    public static List<string> Errors(){
        var results=new List<string>();
        foreach(var channel in new[]{"System","Application"}){
            try{
                var query=new EventLogQuery(channel,PathType.LogName,"*[System[(Level=1 or Level=2) and TimeCreated[timediff(@SystemTime) <= 604800000]]]"){ReverseDirection=true};
                using var r=new EventLogReader(query);
                for(int x=0;x<50;x++){
                    using var rec=r.ReadEvent();if(rec==null)break;
                    results.Add($"{rec.TimeCreated:dd.MM HH:mm:ss}   {channel}   ·   {rec.ProviderName}   ·   ID {rec.Id}");
                }
            }catch(Exception e){results.Add(channel+"   ·   "+e.Message);}
        }
        return results;
    }
    public static (long Size,int Skipped,int Files) Size(string dir,CancellationToken cancel){
        long bytes=0;int skipped=0,files=0;
        var stack=new Stack<DirectoryInfo>();stack.Push(new DirectoryInfo(dir));
        while(stack.Count>0){
            cancel.ThrowIfCancellationRequested();
            var d=stack.Pop();
            try{
                if((d.Attributes&(FileAttributes.ReparsePoint|FileAttributes.Offline))!=0){skipped++;continue;}
                foreach(var f in d.EnumerateFileSystemInfos()){
                    cancel.ThrowIfCancellationRequested();
                    if((f.Attributes&(FileAttributes.ReparsePoint|FileAttributes.Offline))!=0){skipped++;continue;}
                    if(f is DirectoryInfo sub)stack.Push(sub);
                    else if(f is FileInfo file){bytes+=file.Length;files++;}
                }
            }catch(Exception e)when(e is IOException or UnauthorizedAccessException or SecurityException){skipped++;}
        }
        return(bytes,skipped,files);
    }
}
