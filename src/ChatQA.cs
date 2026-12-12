#if QA
namespace Spira;

internal static class ChatQA {
    static void Check(bool ok,string msg)=>SelfTest.Check(ok,"Chat: "+msg);
    static async Task Wait(Func<bool> ready,string msg) {
        var clock=Stopwatch.StartNew();
        while(!ready()&&clock.ElapsedMilliseconds<11000)await Task.Delay(35);
        Check(ready(),msg);
    }
    public static async Task Network() {
        string root=Path.Combine(Paths.Root,"ChatTest");
        using var lab=new ChatLab();
        const string it=ChatLab.Admin,user=ChatLab.Staff;
        ChatClient New(string id)=>new(id,Path.Combine(root,id),ct=>lab.Open(id,ct));
        using var admin=New(it);
        admin.Start();
        await Wait(()=>admin.Connected,"admin online");
        Check(admin.People.Length==149 && admin.People.Count(p=>p.IT)==2,"150 accounts minus self");
        Check(admin.People.SequenceEqual(Contact.Sort(admin.People.Reverse())),"Russian order");
        Check(admin.People.Single(p=>p.Matches("БЕЛОВА бухг")).Id==user,"multi term search");
        Check(admin.People.Single(p=>p.Matches("@a.belova")).Id==user,"login search");
        admin.Queue(user,"Проверка");
        await Wait(()=>admin.Log.History(user).Single().Pending,"queued for offline user");
        admin.Pause(true);
        await Wait(()=>!admin.Connected,"simulate network loss");
        using var staff=New(user);
        staff.Start();
        await Wait(()=>staff.Connected,"user online");
        Check(staff.People.Length==3&&staff.People.All(p=>p.IT),"user sees IT only");
        Check(!staff.Log.History(it).Any(),"relay has no stored message");
        admin.Pause(false);
        await Wait(()=>admin.Connected&&admin.People.Any(p=>p.Id==user&&p.Online),"both online");
        await Wait(()=>!admin.Log.History(user).Single().Pending,"acknowledged");
        var first=staff.Log.History(it).Single();
        Check(first.Text=="Проверка"&&!first.Mine&&staff.Log.Summary().Single().Unread==1,"received once");
        Check(!staff.Log.Append(new("message",it,first.Id,"Проверка"),false,null),"retry is idempotent");
        staff.Log.Read(it);
        Check(staff.Log.Summary().Single().Unread==0,"mark read");
        Check(!admin.Log.Delivered("u2",first.Id),"receipt scoped by correspondent");
        var bytes=new byte[ChatFrame.Limit];new Random(123).NextBytes(bytes);
        staff.Queue(it,"Файл","проверка.bin",bytes);
        await Wait(()=>staff.Log.History(it).Count==2&&!staff.Log.History(it).Last().Pending,"10 MiB file transferred");
        var file=admin.Log.History(user).Last();
        Check(admin.Log.FileData(file)!.SequenceEqual(bytes),"attachment byte integrity");
        bool rejected=false;
        try{staff.Queue(it,"","test",new byte[ChatFrame.Limit+1]);}catch(InvalidDataException){rejected=true;}
        Check(rejected,"over 10 MiB refused");
        rejected=false;
        try{staff.Queue(it,"","../unsafe",[]);}catch(InvalidDataException){rejected=true;}
        Check(rejected,"unsafe attachment filename rejected");
        using var outsider=new ChatWire(await lab.Open("u2",default));
        await outsider.Read(true,default);
        await outsider.Send(new("message",user,Guid.NewGuid(),"denied"),null,default);
        await outsider.Send(new("message",it,Guid.NewGuid(),"allowed"),null,default);
        await Wait(()=>admin.Log.History("u2").Count==1,"relay identifies actual sender");
        Check(staff.Log.History("u2").Count==0,"server blocks staff-to-staff even with raw sender");
        admin.Queue("it2","удалить");
        var pending=admin.Log.History("it2").Single();
        admin.Cancel(pending.Id);
        Check(!admin.Log.History("it2").Any(),"cancel pending");
        staff.Clear(it);
        Check(!staff.Log.History(it).Any()&&admin.Log.History(user).Count==2,"clear local history only");
        admin.Dispose();
        await admin.End;
        await Wait(()=>!staff.People.Single(p=>p.Id==it).Online,"status update on disconnect");
        staff.Queue(it,"after restart");
        staff.Dispose();await staff.End;
        using var again=New(user);using var receiver=New(it);
        Check(again.People.Length==3&&again.People.All(p=>!p.Online),"offline contacts restored without stale presence");
        Check(again.Log.History(it).Single().Pending,"queued persistently");
        again.Start();receiver.Start();
        await Wait(()=>!again.Log.History(it).Single().Pending,"resend after restart");
        Check(receiver.Log.History(user).Last().Text=="after restart","history preserved on restart");
    }
}
#endif
