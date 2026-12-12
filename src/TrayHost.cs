using Forms=System.Windows.Forms;
using Drawing=System.Drawing;
namespace Spira;

internal sealed class TrayHost:IDisposable {
    readonly Drawing.Icon icon;
    readonly Forms.ContextMenuStrip menu=new(){ShowImageMargin=false};
    readonly Forms.ToolStripMenuItem load;
    public Forms.NotifyIcon Icon {get;}
    readonly System.Windows.Threading.DispatcherTimer beat=new();
    readonly Drawing.Icon pulse;
    readonly Drawing.Icon dot;
    int step,unread;
    [System.Runtime.InteropServices.DllImport("user32.dll")]static extern bool DestroyIcon(IntPtr handle);
    Drawing.Icon Variant(int inset,bool mark) {
        using var bitmap=new Drawing.Bitmap(32,32);
        using(var g=Drawing.Graphics.FromImage(bitmap)){
            g.SmoothingMode=Drawing.Drawing2D.SmoothingMode.AntiAlias;
            g.DrawIcon(icon,new Drawing.Rectangle(inset,inset,32-2*inset,32-2*inset));
            if(mark){g.FillEllipse(Drawing.Brushes.White,17,0,15,15);g.FillEllipse(Drawing.Brushes.OrangeRed,19,2,11,11);}
        }
        var h=bitmap.GetHicon();
        try{using var borrowed=Drawing.Icon.FromHandle(h);return (Drawing.Icon)borrowed.Clone();}
        finally{DestroyIcon(h);}
    }
    public TrayHost(Action show,Action settings,Action exit,Action? chat=null,Action? animate=null){
        using var ico=System.Windows.Application.GetResourceStream(new Uri("pack://application:,,,/Spira.ico")).Stream;
        icon=new Drawing.Icon(ico,32,32);
        pulse=Variant(2,false);dot=Variant(0,true);
        menu.Items.Add("Открыть Spira",null,(_,_)=>show());
        load=new Forms.ToolStripMenuItem("Ожидание замера"){Enabled=false};
        menu.Items.Add(load);
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add("Настройки",null,(_,_)=>settings());
        menu.Items.Add(Paths.Installed?"Выйти из интерфейса":"Выйти и остановить сбор",null,(_,_)=>exit());
        Icon=new Forms.NotifyIcon{Icon=icon,ContextMenuStrip=menu,Text="Spira 0.3.1",Visible=true};
        menu.Items.Add("Личные сообщения",null,(_,_)=>(chat??show)());
        Icon.MouseClick+=(_,e)=>{if(e.Button==Forms.MouseButtons.Left)(chat??show)();};
        Icon.BalloonTipClicked+=(_,_)=> (chat??show)();
        beat.Interval=TimeSpan.FromSeconds(Random.Shared.Next(8,16));
        beat.Tick+=(_,_)=>{
            if(step==0)animate?.Invoke();
            Icon.Icon=step is 0 or 2?pulse:unread>0?dot:icon;
            beat.Interval=TimeSpan.FromMilliseconds(step switch{0=>130,1=>125,2=>115,_=>Random.Shared.Next(8000,15001)});
            step=(step+1)%4;
        };
        if(System.Windows.SystemParameters.ClientAreaAnimation)beat.Start();
    }
    public void Messages(int n){
        if(n==unread)return;
        unread=n;Icon.Icon=n>0?dot:icon;Display();
    }
    public void Notify(string from)=>Icon.ShowBalloonTip(3800,"Spira · Новое сообщение",from,Forms.ToolTipIcon.Info);
    int alerts;
    string current="Ожидание замера";
    void Display(){
        var line=current+(alerts>0?"   ·   Отклонений "+alerts:"");
        var hint="Spira 0.3.1   ·   "+(unread>0?"Непрочитанных "+unread+"   ·   ":"")+line;
        Icon.Text=hint[..Math.Min(125,hint.Length)];load.Text=line;
    }
    public void Alerts(int count){alerts=count;Display();}
    public void Update(PointData? data,bool running,string notice){
        current=!running?"Сбор остановлен":notice!=""?"Проверьте сбор данных":data==null?"Ожидание замера":
            $"ЦП {data.Cpu?.ToString("N0")??"—"} %   ·   ОЗУ {data.Ram:N0} %";
        Display();
    }
    public void Hint()=>Icon.ShowBalloonTip(2200,"Spira работает в трее","Щелчок открывает сообщения. Правая кнопка — диагностика и выход.",Forms.ToolTipIcon.Info);
    public void Dispose(){
        beat.Stop();Icon.Visible=false;Icon.Dispose();menu.Dispose();icon.Dispose();pulse.Dispose();dot.Dispose();
    }
}
