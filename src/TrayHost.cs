using Forms=System.Windows.Forms;
using Drawing=System.Drawing;
namespace Spira;

internal sealed class TrayHost:IDisposable {
    readonly Drawing.Icon icon;
    readonly Forms.ContextMenuStrip menu=new(){ShowImageMargin=false};
    readonly Forms.ToolStripMenuItem load;
    public Forms.NotifyIcon Icon {get;}
    public TrayHost(Action show,Action settings,Action exit){
        using var ico=System.Windows.Application.GetResourceStream(new Uri("pack://application:,,,/Spira.ico")).Stream;
        icon=new Drawing.Icon(ico,32,32);
        menu.Items.Add("Открыть Spira",null,(_,_)=>show());
        load=new Forms.ToolStripMenuItem("Ожидание замера"){Enabled=false};
        menu.Items.Add(load);
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add("Настройки",null,(_,_)=>settings());
        menu.Items.Add(Paths.Installed?"Выйти из интерфейса":"Выйти и остановить сбор",null,(_,_)=>exit());
        Icon=new Forms.NotifyIcon{Icon=icon,ContextMenuStrip=menu,Text="Spira 0.2",Visible=true};
        Icon.MouseClick+=(_,e)=>{if(e.Button==Forms.MouseButtons.Left)show();};
    }
    int alerts;
    string current="Ожидание замера";
    void Display(){
        var line=current+(alerts>0?"   ·   Отклонений "+alerts:"");
        Icon.Text="Spira 0.2   ·   "+line;load.Text=line;
    }
    public void Alerts(int count){alerts=count;Display();}
    public void Update(PointData? data,bool running,string notice){
        current=!running?"Сбор остановлен":notice!=""?"Проверьте сбор данных":data==null?"Ожидание замера":
            $"ЦП {data.Cpu?.ToString("N0")??"—"} %   ·   ОЗУ {data.Ram:N0} %";
        Display();
    }
    public void Hint()=>Icon.ShowBalloonTip(2200,"Spira работает в трее","Нажмите значок, чтобы вернуть окно. Для выхода откройте меню правой кнопкой.",Forms.ToolTipIcon.Info);
    public void Dispose(){
        Icon.Visible=false;Icon.Dispose();menu.Dispose();icon.Dispose();
    }
}
