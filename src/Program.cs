using System.Windows;
using System.ServiceProcess;
using System.Security.Principal;
namespace Spira;

internal static class Program {
    [STAThread] static int Main(string[] args){
        if(args.Length==1&&args[0]=="--relay-service"){
            if(Environment.UserInteractive)return 1;
            ServiceBase.Run(new RelayService());return 0;
        }
        if(args.Length==1&&args[0]=="--service"){
            if(Environment.UserInteractive||!Paths.Installed)return 1;
            ServiceBase.Run(new Agent());return 0;
        }
        try{
#if QA
            if(args.Length>0&&args[0]=="--self-test")return SelfTest.Run();
            if(args.Length==1&&args[0]=="--bench"){
                using var monitor=new Collector(Paths.Root);
                monitor.Start();
                Thread.Sleep(5200);
                using var proc=Process.GetCurrentProcess();
                var start=proc.TotalProcessorTime;
                var startWall=Stopwatch.StartNew();
                Thread.Sleep(45000);
                proc.Refresh();
                var log=$"Collector CPU {100*(proc.TotalProcessorTime-start).TotalSeconds/startWall.Elapsed.TotalSeconds/Environment.ProcessorCount:N2}% | WorkingSet {proc.WorkingSet64/1048576d:N1} MiB | PrivateBytes {proc.PrivateMemorySize64/1048576d:N1} MiB | Last {monitor.Current?.Time} | Errors {monitor.Error}";
                File.WriteAllText("agent-test.txt",log);
                return monitor.Error==null&&monitor.Current!=null?0:1;
            }
#endif
            if(args.Length>0&&args[0]=="--apply"){
                if(!Paths.Installed||!new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator))return 2;
                if(args.Length==3&&int.TryParse(args[1],out var s)&&int.TryParse(args[2],out var days)){
                    new Policy(s,days).Save(Paths.Root);return 0;
                }
                if(args.Length==2&&args[1] is "start" or "stop"){
                    using var sc=new ServiceController(Paths.Service);
                    if(args[1]=="start"){sc.Start();sc.WaitForStatus(ServiceControllerStatus.Running,TimeSpan.FromSeconds(25));}
                    else{sc.Stop();sc.WaitForStatus(ServiceControllerStatus.Stopped,TimeSpan.FromSeconds(25));}
                    return 0;
                }
                return 3;
            }
            if(args.Length==1&&args[0]=="--disk-health"){
                var summary=Catalog.Load("disk");
                var lines=summary.Rows.Select(r=>string.Join("\n",r.Select((v,i)=>summary.Headers[i]+"    "+v)));
                MessageBox.Show((summary.Rows.Count==0?"Нет доступных устройств.":string.Join("\n\n",lines))+"\n\n"+summary.Note,"Spira · Состояние дисков");
                return 0;
            }
            bool lab=args.Length==1&&args[0]=="--sandbox";
            bool startup=args.Length==1&&args[0]=="--tray";
            if(args.Length!=0&&!lab&&!startup)return 4;
            using var wake=new EventWaitHandle(false,EventResetMode.AutoReset,Paths.Installed?@"Local\Spira.Installed.Show":@"Local\Spira.Portable.Show");
            using var guard=new Mutex(true,Paths.Installed?@"Local\Spira.Installed":@"Local\Spira.Portable",out var first);
            if(!first){if(!startup)wake.Set();return 0;}
            Directory.CreateDirectory(Paths.Profile);
            var app=new Application();
            app.DispatcherUnhandledException+=(_,e)=>{
                e.Handled=true;
                Paths.Fault(Paths.Profile,e.Exception);MessageBox.Show(e.Exception.Message,"Spira");
            };
            var window=new Shell();
            if(lab||startup)window.Loaded+=(_,_)=>window.StartChatMode(lab);
            var registration=ThreadPool.RegisterWaitForSingleObject(wake,(_,_)=>window.Dispatcher.BeginInvoke(window.Restore),null,Timeout.Infinite,false);
            try{app.Run(window);}finally{registration.Unregister(null);}
            return 0;
        }catch(Exception e){
            if(args.Length==0)MessageBox.Show("Не удалось запустить Spira. Проверьте права на запись и свободное место."+Environment.NewLine+e.Message,"Spira");
#if QA
            else if(args[0]=="--self-test")File.WriteAllText("self-test-error.txt",e.ToString());
#endif
            return 1;
        }
    }
}

