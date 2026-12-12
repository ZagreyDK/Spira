using System.Windows;
using System.Windows.Controls;
using static Spira.Palette;

namespace Spira;

internal partial class Shell{
    static readonly (string key,string name,string desc)[] Parts={
        ("summary","Сводка","Показатели и пики за сутки"),("anomaly","Аномалии","Норма, последние 15 минут и порог"),
        ("hardware","Паспорт ПК","Имя ПК и серийные номера"),("apps","Программы","Названия, версии и издатели"),
        ("disk","Физические диски","Модели и доступные датчики"),("power","Аккумулятор","Ёмкость, износ и заряд"),
        ("network","Сетевые адаптеры","IP-адреса, DNS и шлюзы"),("links","Связь за неделю","Интервалы доступности сети"),
        ("startup","Автозагрузка","Названия и источник запуска"),("services","Службы","Состояние и тип запуска"),
        ("tasks","Планировщик","Названия и папки заданий"),("events","События Windows","Коды, частота и пояснения")};
    Sheet CollectSection(string key,PointData? sample){
        long now=Paths.Now;
        if(key=="summary"){
            var summary=new List<string[]>{
                new[]{"Версия ОС","Windows "+Environment.OSVersion.Version+" x64"},
                new[]{"Логические процессоры",Environment.ProcessorCount.ToString()},
                new[]{"ОЗУ",Probe.Ram().total.ToString("N1")+" ГиБ"},
                new[]{"Свободно на системном диске",MB(Inspect.SystemDrive.AvailableFreeSpace)},
                new[]{"Последний замер",sample==null?"—":Paths.At(sample.Time).ToString("dd.MM.yyyy HH:mm:ss")}};
            for(int i=0;i<8;i++)summary.Add([names[i],Value(sample?.Metric(i),units[i])]);
            for(int i=0;i<4;i++){
                var pk=store.Series(i,now-86400,now,48).Where(x=>x.Value!=null).MaxBy(x=>x.Value);
                if(pk!=null)summary.Add([names[i]+" · пик за сутки",Value(pk.Value,"%")+"  ·  "+Paths.At(pk.Time).ToString("dd.MM HH:mm:ss")]);
            }
            return new("Сводка",["Показатель","Значение"],summary,"Состояние ПК и максимумы за последние 24 часа. Сведения о процессах и тексты журналов исключены.");
        }
        if(key=="anomaly")return new("Аномалии",["Показатель","Норма","15 минут","Порог","Результат"],
            store.Analyze(now).Select(f=>new[]{f.Name,Value(f.Count>=24?f.Normal:null,"%"),Value(f.Recent,"%"),Value(f.Count>=24?f.Threshold:null,"%"),!f.Ready?"Нужно больше данных":f.High?"Выше нормы":"В норме"}).ToList(),"Сравнение с предыдущими семью днями. Анализ фиксирует устойчивое превышение.");
        if(key=="links")return new("История сети",["С","По","Подключение"],Groups(store.Links(now-604800)).Select(v=>new[]{
            Paths.At(v.start).ToString("dd.MM.yyyy HH:mm:ss"),Paths.At(v.end).ToString("dd.MM.yyyy HH:mm:ss"),LinkReading.Describe(v.code)}).ToList(),"Границы наблюдаемых интервалов. Пробелы в записи не означают обрыв связи.");
        return Catalog.Load(key);
    }
    void ExportPage(){
        var view=Col(Heading("Экспорт","Сохранение на этом ПК"));
        var formats=Row();var choices=new System.Windows.Controls.Primitives.UniformGrid{Columns=2};
        var selected=new HashSet<string>{"summary"};
        var feedback=Info("Выбрана только сводка. Дополнительные разделы могут содержать сведения о сотруднике и компьютере.");
        string format="pdf";bool working=false;
        void Formats(){
            formats.Children.Clear();
            foreach(var pair in new[]{("pdf","PDF"),("xlsx","Excel"),("json","JSON")}){
                formats.Children.Add(Gap(Button(pair.Item2,()=>{format=pair.Item1;Formats();},format==pair.Item1),6));
            }
        }
        Formats();
        foreach(var part in Parts){
            var box=new CheckBox{IsChecked=selected.Contains(part.key),FontSize=14,Foreground=Palette.Text,
                VerticalContentAlignment=VerticalAlignment.Center,Content=Col(Text(part.name,14,null,true),Gap(Info(part.desc),0,3))};
            box.Click+=(_,_)=>{
                if(box.IsChecked==true)selected.Add(part.key);else selected.Remove(part.key);
                feedback.Text=selected.Count==0?"Выберите хотя бы один раздел.":$"Выбрано разделов   ·   {selected.Count}. Перед отправкой проверьте содержимое файла.";
            };
            choices.Children.Add(Gap(Box(box,12,Bg,10),0,0,9,8));
        }
        async void Save(){
            if(working||selected.Count==0)return;
            var picker=new SaveFileDialog{FileName="Spira-"+DateTime.Now.ToString("yyyyMMdd-HHmmss")+"."+format,
                Filter=format.ToUpperInvariant()+"|*."+format,DefaultExt="."+format,AddExtension=true,OverwritePrompt=true};
            if(picker.ShowDialog(this)!=true)return;
            if(!System.IO.Path.GetExtension(picker.FileName).Equals("."+format,StringComparison.OrdinalIgnoreCase)){feedback.Text="Расширение файла должно соответствовать выбранному формату.";return;}
            var file=picker.FileName;var sample=last;
            var items=Parts.Where(p=>selected.Contains(p.key)).ToList();
            working=true;choices.IsEnabled=false;formats.IsEnabled=false;
            try{
                var sections=new List<Sheet>();
                foreach(var item in items){
                    feedback.Text="Подготовка   ·   "+item.name;
                    sections.Add(await Task.Run(()=>CollectSection(item.key,sample)));
                }
                feedback.Text="Сохраняю файл…";
                await Task.Run(()=>Reports.Write(file,sections.ToArray()));
                feedback.Text="Сохранено   ·   "+file;
            }catch(Exception ex){feedback.Text="Не удалось сохранить файл. "+ex.Message;}
            finally{working=false;choices.IsEnabled=true;formats.IsEnabled=true;}
        }
        view.Children.Add(Box(Col(Split(H("Формат отчёта"),formats),Gap(Info("PDF для чтения и печати, Excel для фильтрации, JSON для обработки в скриптах и Codex. Передача на сервер отключена."),0,8),
            Divider(),Split(H("Разделы отчёта"),Button("Сохранить файл",Save,true)),Gap(feedback,0,10,0,15),choices)));
        ShowBody(view);
    }
}
