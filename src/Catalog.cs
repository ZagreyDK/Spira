using System.Diagnostics.Eventing.Reader;
using System.Management;
using System.Globalization;
using System.Net.NetworkInformation;
using System.Net.Sockets;

namespace Spira;

internal sealed record Sheet(string Name,string[] Headers,List<string[]> Rows,string Note);
internal static class Catalog{
    const string storage=@"root\Microsoft\Windows\Storage";
    const string battery=@"root\WMI";
    const string none="—";
    static string Clean(string? v)=>string.IsNullOrWhiteSpace(v)?none:v.Trim();
    static string Pick(Dictionary<string,string> r,string field)=>r.GetValueOrDefault(field,none);
    static long? Number(string? s)=>long.TryParse(s,out long a)?a:null;
    static List<Dictionary<string,string>> Query(string source,string fields,string area=@"root\cimv2"){
        var data=new List<Dictionary<string,string>>();
        try{
            using var search=new ManagementObjectSearcher(new ManagementScope(area),
                new ObjectQuery($"SELECT {fields} FROM {source}"),new System.Management.EnumerationOptions{ReturnImmediately=true,Rewindable=false,Timeout=TimeSpan.FromSeconds(7)});
            using var results=search.Get();
            foreach(ManagementObject o in results){
                using(o){
                    var row=new Dictionary<string,string>();
                    foreach(string field in fields.Split(',')){
                        try{row[field]=Clean(o[field]?.ToString());}catch{row[field]=none;}
                    }
                    data.Add(row);
                }
            }
        }catch(Exception e)when(e is ManagementException or UnauthorizedAccessException or System.Runtime.InteropServices.COMException or System.Runtime.InteropServices.ExternalException or TimeoutException or System.Security.SecurityException){}
        return data;
    }
    public static Sheet Load(string key)=>key switch{
        "hardware"=>Hardware(),"apps"=>Apps(),"network"=>Network(),"disk"=>Disks(),"power"=>Power(),
        "services"=>Services(),"tasks"=>Tasks(),"startup"=>Startup(),"events"=>Events(),_=>throw new ArgumentException(key)};
    static Sheet Hardware(){
        var rows=new List<string[]>();
        void Add(string name,string value)=>rows.Add([name,value]);
        Add("Имя компьютера",Environment.MachineName);
        foreach(var r in Query("Win32_OperatingSystem","Caption,Version,BuildNumber"))Add("Операционная система",r["Caption"]+"   ·   "+r["Version"]+"   ·   x64");
        foreach(var r in Query("Win32_ComputerSystem","Manufacturer,Model"))Add("Производитель и модель",r["Manufacturer"]+"  "+r["Model"]);
        foreach(var r in Query("Win32_Processor","Name,NumberOfCores,NumberOfLogicalProcessors"))
            Add("Процессор",$"{r["Name"]}   ·   ядер {r["NumberOfCores"]}   ·   потоков {r["NumberOfLogicalProcessors"]}");
        foreach(var r in Query("Win32_VideoController","Name,DriverVersion"))Add("Видеокарта",r["Name"]+"   ·   драйвер "+r["DriverVersion"]);
        foreach(var r in Query("Win32_BaseBoard","Manufacturer,Product,SerialNumber")){
            Add("Системная плата",r["Manufacturer"]+"  "+r["Product"]);Add("Серийный номер платы",r["SerialNumber"]);
        }
        foreach(var r in Query("Win32_BIOS","SMBIOSBIOSVersion,ReleaseDate,SerialNumber")){
            string date=r["ReleaseDate"].Length>=8?InstallDate(r["ReleaseDate"][..8]):none;
            Add("BIOS",r["SMBIOSBIOSVersion"]+"   ·   "+date);Add("Серийный номер BIOS",r["SerialNumber"]);
        }
        var ram=Query("Win32_PhysicalMemory","Capacity,DeviceLocator,Manufacturer,PartNumber,ConfiguredClockSpeed,SerialNumber");
        long count=Query("Win32_PhysicalMemoryArray","MemoryDevices").Sum(r=>Number(r["MemoryDevices"])??0);
        Add("Память системы",$"{Probe.Ram().total:N1} ГиБ доступны ОС");
        Add("Модули / слоты ОЗУ",$"{(ram.Count==0?none:ram.Count.ToString())} / {(count>0?count.ToString():none)}");
        foreach(var r in ram)Add("ОЗУ   ·   "+r["DeviceLocator"],$"{Number(r["Capacity"])/1073741824d:N1} ГиБ   ·   {r["ConfiguredClockSpeed"]} МТ/с   ·   {r["Manufacturer"]} {r["PartNumber"]}   ·   S/N {r["SerialNumber"]}");
        foreach(var r in Query("Win32_DiskDrive","Model,SerialNumber,Size"))Add("Диск   ·   "+r["Model"],$"{Number(r["Size"])/1073741824d:N1} ГиБ   ·   S/N {r["SerialNumber"]}");
        return new("Паспорт ПК",["Компонент","Значение"],rows,"Сведения от Windows и прошивки. Серийные номера и имена устройств входят только в подробный отчёт.");
    }
    static string InstallDate(string v)=>DateTime.TryParseExact(v,"yyyyMMdd",CultureInfo.InvariantCulture,DateTimeStyles.None,out var date)?date.ToString("dd.MM.yyyy"):none;
    static Sheet Apps(){
        var result=new List<string[]>();var seen=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach(var h in new[]{RegistryHive.LocalMachine,RegistryHive.CurrentUser})
        foreach(var view in new[]{RegistryView.Registry64,RegistryView.Registry32}){
            try{
                using var hive=RegistryKey.OpenBaseKey(h,view);
                using var root=hive.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall");
                if(root==null)continue;
                foreach(var k in root.GetSubKeyNames())try{
                    using var item=root.OpenSubKey(k);
                    if(item?.GetValue("DisplayName") is not string title||string.IsNullOrWhiteSpace(title)||item.GetValue("SystemComponent") is 1)continue;
                    string Val(string field)=>Clean(item.GetValue(field)?.ToString());
                    string[] row={title.Trim(),Val("DisplayVersion"),Val("Publisher"),InstallDate(Val("InstallDate")),h==RegistryHive.LocalMachine?"Весь ПК":"Профиль"};
                    if(seen.Add(string.Join("\t",row)))result.Add(row);
                }catch(Exception ex)when(ex is IOException or UnauthorizedAccessException or System.Security.SecurityException){}
            }catch(UnauthorizedAccessException){}
        }
        return new("Программы",["Название","Версия","Издатель","Установка","Область"],result.OrderBy(r=>r[0]).ToList(),
            "Установки из реестра компьютера и текущего профиля. Дата указана установщиком и может измениться при обновлении. Часть приложений Store и переносные программы здесь не видны.");
    }
    static Sheet Network(){
        var rows=new List<string[]>();
        foreach(var n in NetworkInterface.GetAllNetworkInterfaces().Where(n=>n.NetworkInterfaceType!=NetworkInterfaceType.Loopback).OrderByDescending(n=>n.OperationalStatus==OperationalStatus.Up)){
            try{
                var a=n.GetIPProperties();
                var ip=a.UnicastAddresses.Where(x=>!x.Address.IsIPv6LinkLocal).Select(x=>x.Address+"/"+x.PrefixLength);
                var gateway=a.GatewayAddresses.Select(x=>x.Address.ToString());
                var dns=a.DnsAddresses.Select(x=>x.ToString());
                string state=n.OperationalStatus==OperationalStatus.Up?"Подключён":n.OperationalStatus==OperationalStatus.Down?"Отключён":n.OperationalStatus.ToString();
                rows.Add([n.Name+"  ·  "+n.Description,state,Clean(string.Join(", ",ip)),Clean(string.Join(", ",gateway)),Clean(string.Join(", ",dns))]);
            }catch(NetworkInformationException){rows.Add([n.Name,none,none,none,none]);}
        }
        return new("Сетевые адаптеры",["Адаптер","Состояние","Адрес","Шлюз","DNS"],rows,
            "Локальные настройки, включая виртуальные адаптеры. Состояние интернета определяет Windows. Spira не отправляет проверочные запросы.");
    }
    static string WithUnit(long? v,string unit)=>v.HasValue?$"{v:N0} {unit}":none;
    static Sheet Power(){
        var cells=Query("Win32_Battery","Name,EstimatedChargeRemaining,DesignCapacity,FullChargeCapacity,BatteryStatus");
        var design=Query("BatteryStaticData","InstanceName,DesignedCapacity",battery);
        var full=Query("BatteryFullChargedCapacity","InstanceName,FullChargedCapacity",battery);
        var cycles=Query("BatteryCycleCount","InstanceName,CycleCount",battery);
        var status=Query("BatteryStatus","InstanceName,RemainingCapacity",battery);
        var ids=design.Concat(full).Concat(status).Select(r=>r["InstanceName"]).Distinct().ToList();
        var rows=new List<string[]>();
        for(int i=0;i<Math.Max(ids.Count,cells.Count);i++){
            var id=ids.ElementAtOrDefault(i)??"";
            var c=cells.Count==1&&i==0?cells[0]:new Dictionary<string,string>();
            long? Get(List<Dictionary<string,string>> src,string key)=>Number(src.FirstOrDefault(x=>x["InstanceName"]==id)?[key]);
            long? rated=Get(design,"DesignedCapacity")??Number(Pick(c,"DesignCapacity"));
            long? max=Get(full,"FullChargedCapacity")??Number(Pick(c,"FullChargeCapacity"));
            if(rated is <=0 or >=4294967295)rated=null;
            if(max is <=0 or >=4294967295)max=null;
            long? charge=Number(Pick(c,"EstimatedChargeRemaining"));
            if(charge==null&&max>0)charge=Get(status,"RemainingCapacity")*100/max;
            string loss=max>0&&rated>0?$"{Math.Clamp(100d-100d*max.Value/rated.Value,0,100):N1} %":none;
            string name=c.Count>0?Pick(c,"Name"):"Батарея "+(i+1);
            rows.Add([name,WithUnit(charge is >=0 and <=100?charge:null,"%"),WithUnit(rated,"мВт·ч"),WithUnit(max,"мВт·ч"),loss,Get(cycles,"CycleCount")?.ToString()??none]);
        }
        return new("Аккумулятор",["Модель","Заряд","Паспортная","При полной зарядке","Износ","Циклы"],rows,
            rows.Count==0?"Windows не обнаружила батарею или не предоставила сведения.":"Износ — оценка снижения полной ёмкости относительно паспортной. Текущий заряд меняется независимо от износа. Прочерк означает, что показатель не передан.");
    }
    static Sheet Disks(){
        var physical=Query("MSFT_PhysicalDisk","FriendlyName,DeviceId,HealthStatus,MediaType",storage);
        var counters=Query("MSFT_StorageReliabilityCounter","DeviceId,Temperature,Wear,PowerOnHours",storage);
        var devices=Query("Win32_DiskDrive","Index,Model,PNPDeviceID");
        var smart=Query("MSStorageDriver_FailurePredictStatus","InstanceName,PredictFailure",battery);
        var rows=new List<string[]>();
        if(physical.Count==0)physical=devices.Select(d=>new Dictionary<string,string>{{"FriendlyName",d["Model"]},{"DeviceId",d["Index"]}}).ToList();
        foreach(var d in physical){
            var n=d["DeviceId"];
            var c=counters.FirstOrDefault(x=>x["DeviceId"]==n);
            if(c==null&&int.TryParse(n,out int num))c=Associated(num);
            var pnp=devices.FirstOrDefault(x=>x["Index"]==n&&x["Model"].Trim().Equals(d["FriendlyName"].Trim(),StringComparison.OrdinalIgnoreCase))?["PNPDeviceID"];
            string? fail=pnp==null?null:smart.FirstOrDefault(x=>x["InstanceName"].StartsWith(pnp+"_",StringComparison.OrdinalIgnoreCase))?["PredictFailure"];
            string forecast=fail switch{"True"=>"Риск отказа","False"=>"Нет сигнала",_=>none};
            string kind=Pick(d,"MediaType") switch{"3"=>"HDD","4"=>"SSD","5"=>"SCM",_=>"Диск"};
            string health=Pick(d,"HealthStatus") switch{"0"=>"Исправен","1"=>"Внимание","2"=>"Проблема",_=>none};
            long? temperature=Number(c?["Temperature"]),wear=Number(c?["Wear"]);
            rows.Add([kind+"  ·  "+d["FriendlyName"],health,forecast,WithUnit(temperature is >0 and <200?temperature:null,"°C"),WithUnit(wear is >=0 and <=100?wear:null,"%"),WithUnit(Number(c?["PowerOnHours"]),"ч")]);
        }
        return new("Физические диски",["Модель","Windows","SMART","Нагрев","Износ","Наработка"],rows,
            "SMART показывает прогноз отказа, если он доступен через драйвер. Температуру и износ сообщает поставщик хранилища Windows. Прочерк означает, что устройство или права доступа не позволяют получить значение.");
    }
    static Dictionary<string,string>? Associated(int id){
        try{
            using var search=new ManagementObjectSearcher(storage,$"SELECT * FROM MSFT_PhysicalDisk WHERE DeviceId='{id}'");
            using var result=search.Get();
            foreach(ManagementObject drive in result)using(drive){
                using var links=drive.GetRelated("MSFT_StorageReliabilityCounter");
                foreach(ManagementObject c in links)using(c){
                    return new(){{"Wear",Clean(c["Wear"]?.ToString())},{"Temperature",Clean(c["Temperature"]?.ToString())},{"PowerOnHours",Clean(c["PowerOnHours"]?.ToString())}};
                }
            }
        }catch(ManagementException){}catch(UnauthorizedAccessException){}catch(System.Runtime.InteropServices.COMException){}
        return null;
    }
    static Sheet Services(){
        var rows=Query("Win32_Service","DisplayName,Name,State,StartMode").Select(r=>new[]{r["DisplayName"],r["Name"],
            r["State"] switch{"Running"=>"Работает","Stopped"=>"Остановлена",_=>r["State"]},
            r["StartMode"] switch{"Auto"=>"Автоматически","Manual"=>"Вручную","Disabled"=>"Отключена",_=>r["StartMode"]}}).OrderBy(x=>x[0]).ToList();
        return new("Службы",["Служба","Имя","Состояние","Запуск"],rows,"Состояние и тип запуска служб Windows. Для просмотра автоматических служб выберите фильтр.");
    }
    static Sheet Tasks(){
        var rows=Query("MSFT_ScheduledTask","TaskName,TaskPath,State",@"root\Microsoft\Windows\TaskScheduler").Select(r=>new[]{r["TaskName"],r["TaskPath"],r["State"] switch{
            "1"=>"Отключено","2"=>"В очереди","3"=>"Готово","4"=>"Выполняется",_=>none}}).OrderBy(r=>r[0]).ToList();
        return new("Планировщик",["Задание","Папка","Состояние"],rows,"Доступные задания планировщика Windows. Показаны все типы запуска, включая расписания и вход в систему.");
    }
    static Sheet Startup(){
        var rows=new List<string[]>();
        foreach(string value in Inspect.Startup()){
            var pair=value.Split("   ",2);
            var what=pair[0].StartsWith("LocalMachine")||pair[0]=="CommonStartup"?"Весь ПК":"Профиль";
            var where=pair[0].Contains("Startup")?"Папка автозагрузки":pair[0].Contains("32")?"Реестр · Run 32":"Реестр · Run";
            rows.Add([pair.Length==2?pair[1]:pair[0],what,where]);
        }
        return new("Автозагрузка",["Программа","Область","Источник"],rows,"Реестр Run и папки автозагрузки. Возможны отключённые элементы. Здесь можно только просматривать записи.");
    }
    static string Explain(string name,int id)=> (name.ToLowerInvariant(),id) switch{
        ("microsoft-windows-kernel-power",41) or ("eventlog",6008)=>"Windows зафиксировала нештатное выключение. Проверьте предшествующие события и питание.",
        ("application error",1000) or (".net runtime",1026)=>"Сбой приложения. Уточните имя процесса в системном журнале.",
        ("application hang",1002)=>"Приложение не отвечало. Сопоставьте время с нагрузкой ЦП и диска.",
        ("service control manager",_)=>"Ошибка управления службой. Проверьте её состояние и зависимости.",
        ("disk",_) or ("ntfs",_) or ("stornvme",_)=>"Событие хранилища. Проверьте состояние накопителя и резервные копии.",
        ("microsoft-windows-distributedcom",_)=>"Сбой взаимодействия компонентов Windows. Сверьте время с запуском программ.",
        ("microsoft-windows-windowsupdateclient",_)=>"Событие Центра обновления. Откройте журнал обновлений Windows.",
        ("display",4101)=>"Видеодрайвер перестал отвечать и был восстановлен.",
        _=>"Найдите запись по времени, источнику и коду в «Просмотре событий»."};
    static Sheet Events(){
        var events=new List<(string log,string provider,int id,int level,DateTime at)>();var errors=new List<string>();
        foreach(var log in new[]{"System","Application"})try{
            var query=new EventLogQuery(log,PathType.LogName,"*[System[(Level=1 or Level=2) and TimeCreated[timediff(@SystemTime) <= 604800000]]]"){ReverseDirection=true};
            using var r=new EventLogReader(query);
            for(int i=0;i<1500;i++){
                using var e=r.ReadEvent();if(e==null)break;
                events.Add((log,e.ProviderName??none,e.Id,e.Level??2,e.TimeCreated??DateTime.MinValue));
                if(i==1499)errors.Add(log+" · достигнут предел 1500");
            }
        }catch(Exception e)when(e is EventLogException or UnauthorizedAccessException or System.Security.SecurityException){errors.Add(log+" недоступен");}
        var rows=events.GroupBy(x=>(x.log,x.provider,x.id,x.level)).OrderBy(x=>x.Key.level).ThenByDescending(x=>x.Count()).ThenByDescending(x=>x.Max(y=>y.at)).Select(g=>new[]{
            g.Key.provider+"  ·  "+g.Key.id,g.Key.log+(g.Key.level==1?" · критическое":" · ошибка"),g.Count().ToString(),g.Max(x=>x.at).ToString("dd.MM HH:mm"),Explain(g.Key.provider,g.Key.id)}).ToList();
        return new("События Windows",["Источник и ID","Журнал","Раз","Последнее","Что проверить"],rows,
            "Ошибки и критические события за 7 дней. Группировка по журналу, источнику, уровню и коду. Показано событий "+events.Count+". "+string.Join(". ",errors));
    }
}
