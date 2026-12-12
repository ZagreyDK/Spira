using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using static Spira.Palette;
using Path=System.IO.Path;
using A=System.Windows.HorizontalAlignment;

namespace Spira;

internal partial class Shell {
    static string Report(Store db,PointData? current){
        var b=new StringBuilder("Spira 0.3.2  ·  Локальная диагностика\n");
        var drive=Inspect.SystemDrive;
        b.AppendLine($"Windows {Environment.OSVersion.Version} x64   ·   логических процессоров {Environment.ProcessorCount}");
        b.AppendLine($"ОЗУ {Probe.Ram().total:N1} ГиБ   ·   системный диск {MB(drive.AvailableFreeSpace)} свободно из {MB(drive.TotalSize)}");
        b.AppendLine($"Время после запуска ОС {Environment.TickCount64/60000} мин   ·   записей в автозагрузке {Inspect.Startup().Count()}");
        if(current==null){b.AppendLine("Нет текущего замера.");return b.ToString();}
        b.AppendLine($"Замер {Paths.At(current.Time):yyyy-MM-dd HH:mm:ss}   ·   опрос {current.Period} с");
        b.AppendLine($"ЦП {Value(current.Cpu,"%")}   ОЗУ {Value(current.Ram,"%")}   GPU {Value(current.Gpu,"%")}   Диск {Value(current.Disk,"%")}");
        b.AppendLine($"GPU {Value(current.Temp,"°C")}   VRAM {Value(current.Vram,"МиБ")}   Вход {Value(current.Rx,"Мбит/с")}   Выход {Value(current.Tx,"Мбит/с")}");
        var now=Paths.Now;
        b.AppendLine("Пики за последние 24 часа");
        int k=0;
        foreach(var metricName in new[]{"ЦП","ОЗУ","GPU","Диск"}){
            var pk=db.Series(k++,now-86400,now,48).Where(x=>x.Value!=null).MaxBy(x=>x.Value);
            if(pk!=null)b.AppendLine($"{metricName}   {Value(pk.Value,"%")}    {Paths.At(pk.Time):dd.MM HH:mm:ss}");
        }
        b.AppendLine("Прочерк означает отсутствие данных. Процессы и тексты журналов исключены.");
        return b.ToString();
    }
    void Diagnosis(){
        var view=Col(Heading("Диагностика","Проверки на этом ПК"));
        var result=Col();
        int job=0;
        async void Run(int type){
            var id=++job;
            result.Children.Clear();result.Children.Add(Info("Собираю данные…"));
            string data;
            try{
                var sample=last;
                data=await Task.Run(()=>type switch{
                    0=>Report(store,sample),
                    1=>string.Join("\n",Inspect.Errors()),
                    2=>string.Join("\n",Inspect.Startup()),
                    _=>string.Join("\n",store.Changes())});
            }catch(Exception e){data="Не удалось собрать данные. "+e.Message;}
            if(id!=job)return;
            result.Children.Clear();
            if(string.IsNullOrEmpty(data))data=type==3?"Пока нет двух разных записей об установленном ПО.":"Записей нет.";
            var copy=Button("Копировать",()=>{Clipboard.SetText(data);MessageBox.Show(this,"Текст скопирован в буфер обмена.","Spira");},true);
            var save=Button("Сохранить TXT",()=>{
                var dlg=new SaveFileDialog{FileName="Spira-"+DateTime.Now.ToString("yyyyMMdd-HHmmss")+".txt",Filter="Текст|*.txt"};
                if(dlg.ShowDialog(this)==true)File.WriteAllText(dlg.FileName,data,Encoding.UTF8);
            });
            result.Children.Add(Split(H(new[]{"Сводка для Codex","Ошибки Windows","Автозагрузка","Изменения ПО"}[type]),Row(Gap(copy,0,0,8),save)));
            result.Children.Add(Gap(Info(new[]{
                "Содержит числовые показатели и время. Передача в Codex только вручную.",
                "До 50 последних ошибок и критических событий на каждый журнал за 7 дней. Тексты сообщений исключены.",
                "Разделы Run и папки Startup. Включает отключённые элементы. Службы и задания планировщика сюда не входят.",
                "Сравнение двух последних разных списков установленных приложений компьютера. Проверка при старте и раз в час."
            }[type]),0,10,0,17));
            result.Children.Add(Box(Text(data,14,null,false,true),17,Bg,12));
        }
        var buttons=Row();
        foreach(var (label,id) in new[]{"Сводка","Ошибки Windows","Автозагрузка","Изменения ПО"}.Select((x,i)=>(x,i))){
            buttons.Children.Add(Gap(Button(label,()=>{if(id==1)Go(10);else if(id==2)Go(9);else Run(id);},true),0,0,10));
        }
        view.Children.Add(Box(Col(buttons,Divider(),result)));
        ShowBody(view);Run(0);
    }
    string SnapDir=>Path.Combine(Paths.Profile,"Snapshots");
    string? baseFile;
    void Snapshots(){
        var result=Col();
        var buttons=new WrapPanel();
        var body=Col(Heading("Снимки","Локальные файлы JSON"));
        var paths=Directory.Exists(SnapDir)?Directory.GetFiles(SnapDir,"*.json").OrderByDescending(x=>x).ToArray():Array.Empty<string>();
        var statusLine=Info("Выберите базу и сравните её с текущим состоянием или другим снимком.");
        void SetBase(string p){baseFile=p;statusLine.Text="База   ·   "+Path.GetFileName(p);}
        if(baseFile!=null)SetBase(baseFile);else if(paths.Length>0)SetBase(paths[0]);
        void Open(bool choose){
            var dlg=new OpenFileDialog{Filter="Снимок Spira (*.json)|*.json",InitialDirectory=Directory.Exists(SnapDir)?SnapDir:Paths.Profile};
            if(dlg.ShowDialog(this)==true){if(choose)SetBase(dlg.FileName);else Compare(dlg.FileName);}
        }
        Snapshot Read(string file){
            if(new FileInfo(file).Length>4*1024*1024)throw new IOException("Снимок превышает 4 МиБ.");
            var s=JsonSerializer.Deserialize<Snapshot>(File.ReadAllText(file));
            if(s==null||s.Software==null||s.Startup==null||s.Time<=0)throw new InvalidDataException("Неверный формат снимка.");
            return s;
        }
        async void Compare(string? target){
            if(baseFile==null){statusLine.Text="Сначала сохраните снимок или выберите файл базы.";return;}
            string p=baseFile;
            try{
                var diff=await Task.Run(()=>Read(p).Diff(target==null?Snapshot.Get():Read(target)));
                result.Children.Clear();result.Children.Add(Box(Text(diff,14,null,false,true),16,Bg));
            }catch(Exception ex){statusLine.Text=ex.Message;}
        }
        async void Save(){
            try{
                string p=Path.Combine(SnapDir,"Spira-"+DateTime.Now.ToString("yyyy-MM-dd-HHmmss-fff")+".json");
                await Task.Run(()=>Paths.Write(p,JsonSerializer.Serialize(Snapshot.Get())));SetBase(p);
                if(page==2)Snapshots();
            }catch(Exception ex){statusLine.Text=ex.Message;}
        }
        buttons.Children.Add(Gap(Button("Сделать снимок",Save,true),0,0,8));
        buttons.Children.Add(Gap(Button("Выбрать базу",()=>Open(true)),0,0,8));
        buttons.Children.Add(Gap(Button("Сравнить с текущим",()=>Compare(null)),0,0,8));
        buttons.Children.Add(Button("Сравнить с файлом",()=>Open(false)));
        body.Children.Add(Box(Col(buttons,Gap(Info("Место на диске, доступная память, время работы ОС, установленные программы и автозагрузка. Снимки хранятся до ручного удаления."),0,14),Divider(),statusLine,Gap(result,0,14))));
        var list=Col(H("Последние снимки"),Gap(Info(SnapDir),0,5));
        foreach(string p in paths.Take(12)){
            list.Children.Add(Gap(Split(Text(Path.GetFileName(p)),Row(Button("В базу",()=>SetBase(p),true,true),Gap(Button("Сравнить",()=>Compare(p),false,true),9))),0,9));
        }
        body.Children.Add(Gap(Box(list),0,16));ShowBody(body);
    }
    void Disks(){
        var drives=Col(H("Локальные накопители"));
        foreach(var d in DriveInfo.GetDrives().Where(x=>x.DriveType==DriveType.Fixed&&x.IsReady&&x.TotalSize>0)){
            drives.Children.Add(Gap(Split(H(d.Name),Info($"{MB(d.AvailableFreeSpace)} свободно из {MB(d.TotalSize)}")),0,13));
            drives.Children.Add(Gap(new ProgressBar{Maximum=100,Value=100*(1d-d.AvailableFreeSpace/(double)d.TotalSize),Background=Bg,Foreground=Main,Height=9,BorderThickness=new Thickness(0)},0,6));
        }
        var area=Col();var note=Info("Выберите локальную папку. Spira покажет объём её содержимого без удаления файлов.");
        async void Measure(string path,bool single){
            if(path.StartsWith(@"\\")||new DriveInfo(Path.GetPathRoot(path)!).DriveType!=DriveType.Fixed){note.Text="Выберите папку на локальном диске.";return;}
            scan?.Cancel();var cancel=new CancellationTokenSource();scan=cancel;
            area.Children.Clear();note.Text="Подсчёт   ·   "+path;
            try{
                var result=await Task.Run(()=>{
                    var token=cancel.Token;
                    var rows=new List<(string name,long total)>();
                    int skipped=0,files=0;
                    if(single){
                        var t=Inspect.Size(path,token);rows.Add(("Временные файлы текущего пользователя",t.Size));skipped=t.Skipped;files=t.Files;
                    }else{
                        long direct=0;
                        if((File.GetAttributes(path)&FileAttributes.ReparsePoint)!=0)throw new IOException("Выберите исходную папку, а не ссылку.");
                        foreach(var f in new DirectoryInfo(path).EnumerateFileSystemInfos()){
                            token.ThrowIfCancellationRequested();
                            if((f.Attributes&(FileAttributes.ReparsePoint|FileAttributes.Offline))!=0){skipped++;continue;}
                            if(f is FileInfo ff){direct+=ff.Length;files++;}
                            else{
                                var x=Inspect.Size(f.FullName,token);
                                skipped+=x.Skipped;files+=x.Files;rows.Add((f.Name,x.Size));
                            }
                        }
                        rows.Add(("Файлы в корне",direct));
                    }
                    return (rows,skipped,files);
                });
                if(cancel.IsCancellationRequested)return;
                long total=result.rows.Sum(x=>x.total);
                note.Text=$"{path}   ·   {MB(total)}   ·   файлов {result.files:N0}   ·   пропущено {result.skipped:N0}";
                foreach(var row in result.rows.OrderByDescending(x=>x.total).Take(20)){
                    area.Children.Add(Gap(Split(Text(row.name),Info(MB(row.total))),0,12));
                    area.Children.Add(Gap(new ProgressBar{Value=row.total,Maximum=Math.Max(1L,total),Height=6,Background=Bg,Foreground=Main,BorderThickness=new Thickness(0)},0,4));
                }
            }catch(OperationCanceledException){note.Text="Подсчёт отменён.";}catch(Exception ex){note.Text=ex.Message;}
        }
        var controls=Row(Button("Выбрать папку",()=>{
            var picker=new OpenFolderDialog{Title="Выберите локальную папку для анализа"};
            if(picker.ShowDialog(this)==true)Measure(picker.FolderName,false);
        },true),Gap(Button("Проверить Temp",()=>Measure(Path.GetTempPath(),true)),8),Gap(Button("Остановить",()=>scan?.Cancel()),8));
        var physical=Col();FillSheet(physical,"disk",epoch);
        ShowBody(Col(Heading("Диски","Анализ без удаления"),Box(drives),Gap(physical,0,16),Gap(Box(Col(controls,Gap(note,0,15),area,Divider(),Info("До 20 крупнейших элементов. Логические размеры могут включать жёсткие ссылки несколько раз. Ссылки на каталоги, недоступные и облачные файлы могут быть пропущены. Содержимое Temp может быть нужно запущенным приложениям."))),0,16)));
    }
    async Task ApplyAdmin(string args){
        var info=new ProcessStartInfo(Environment.ProcessPath!){UseShellExecute=true,Verb="runas",Arguments="--apply "+args};
        using var p=Process.Start(info)??throw new IOException();
        await p.WaitForExitAsync();
        if(p.ExitCode!=0)throw new InvalidOperationException("Не удалось применить действие. Проверьте права и состояние службы.");
    }
    void Settings(){
        Policy cfg;
        try{cfg=Policy.Load(Paths.Root);}catch{cfg=new();}
        int seconds=cfg.Seconds,days=cfg.Days;
        var options=Col(Gap(H("Сбор показателей"),0,0,0,7));
        var state=Info((running?"Сбор работает":"Сбор остановлен")+"   ·   "+(Paths.Installed?"Служба Spira Agent":"Пока программа работает, в том числе в трее"));
        var feedback=Info("");
        void Options(string label,int[] choices,Func<int> get,Action<int> set){
            var row=Row();
            void Update(){
                row.Children.Clear();
                foreach(int v in choices)row.Children.Add(Gap(Button(v.ToString(),()=>{set(v);Update();},v==get(),true),6));
            }
            Update();options.Children.Add(Gap(Split(Text(label),row),0,14));
        }
        Options("Интервал замера, секунд",new[]{5,15,30,60},()=>seconds,v=>seconds=v);
        Options("Хранить историю, дней",new[]{1,3,7,14,30},()=>days,v=>days=v);
        bool changing=false;
        async void Set(bool toggle){
            if(changing)return;
            changing=true;
            try{
                if(!toggle&&days<cfg.Days&&MessageBox.Show(this,"Записи старше "+days+" дн. будут удалены при следующей очистке базы. Применить?","Срок хранения",MessageBoxButton.YesNo,MessageBoxImage.Warning)!=MessageBoxResult.Yes)return;
                if(Paths.Installed)await ApplyAdmin(toggle?(running?"stop":"start"):$"{seconds} {days}");
                else if(toggle){if(local!=null){local.Dispose();local=null;}else StartPortable();}
                else new Policy(seconds,days).Save(Paths.Root);
                if(!toggle)cfg=new(seconds,days);
                await RefreshData();
                if(toggle&&page==4)Settings();
                else feedback.Text="Сохранено. Новый интервал вступит в силу после очередного замера.";
            }catch(Exception ex){feedback.Text=ex.Message;}
            finally{changing=false;}
        }
        options.Children.Add(Divider());
        options.Children.Add(Split(state,Button(running?"Остановить":"Запустить",()=>Set(true))));
        options.Children.Add(Gap(Row(Button("Сохранить настройки",()=>Set(false),true),Gap(Button(Dark?"Светлая тема":"Тёмно-синяя тема",()=>{Dark=!Dark;Paths.Write(themeFile,Dark?"cosmos":"light");LayoutShell();}),10)),0,15));
        options.Children.Add(Gap(feedback,0,10));
        string size=File.Exists(store.FileName)?MB(new FileInfo(store.FileName).Length):"нет замеров";
        var backupResult=Info("");
        async void Backup(){
            var picker=new OpenFolderDialog{Title="Локальная папка для резервной копии"};
            if(picker.ShowDialog(this)!=true)return;
            try{
                string path=picker.FolderName;
                if(path.StartsWith(@"\\")||new DriveInfo(Path.GetPathRoot(path)!).DriveType!=DriveType.Fixed){backupResult.Text="Выберите локальный диск.";return;}
                string dest=Path.Combine(path,"Spira-backup-"+DateTime.Now.ToString("yyyyMMdd-HHmmss-fff"));
                backupResult.Text="Создаётся копия базы и параметров…";
                await Task.Run(()=>store.Backup(dest));
                backupResult.Text="Проверено   ·   "+dest;
            }catch(Exception e){backupResult.Text="Копия не завершена. "+e.Message;}
        }
        ShowBody(Col(Heading("Настройки","Spira 0.3.2   /   x64"),TraySettings(),Gap(Box(options),0,16),
            Gap(Box(Col(Split(H("Данные на этом компьютере"),Button("Резервная копия",Backup,true)),backupResult,Gap(Info($"История   ·   {size}   ·   {store.FileName}"),0,11),
            Gap(Info("Снимки   ·   "+SnapDir),0,8),Divider(),
            Info("Показатели собираются локально. Раз в минуту сохраняются имена пяти доступных процессов и нагрузка, раз в час проверяется список установленного ПО. Эти списки доступны пользователям данного ПК."),
            Gap(Info("Загрузка GPU показывает самое занятое ядро обработки Windows, при отсутствии счётчиков используется NVIDIA. Температура и видеопамять относятся к первой доступной NVIDIA. Сеть учитывает активные интерфейсы, включая виртуальные."),0,9),
            Gap(Info(Paths.Installed?"Управление службой и параметрами сбора потребует прав администратора.":"Для непрерывной записи установите MSI со службой. Переносная версия хранит историю в папке Data рядом с программой."),0,9))),0,16)));
    }
}
