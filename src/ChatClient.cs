namespace Spira;

internal sealed class ChatClient : IDisposable {
    readonly Func<CancellationToken,Task<Stream>> connect;
    readonly CancellationTokenSource stop=new();
    readonly SemaphoreSlim signal=new(0,1);
    readonly object gate=new();
    readonly string account;
    CancellationTokenSource? upload;
    Guid sending;
    volatile Contact[] people=[];
    volatile bool connected;
    public Contact[] People=>people;
    public bool Connected=>connected;
    public readonly ChatLog Log;
    public event Action<string?>? Changed;
    public event Action<Guid,int>? Progress;
    public Task End {get;private set;}=Task.CompletedTask;
    volatile bool paused;
    public bool Paused=>paused;
    public string Status=>paused?"Отключено вручную":connected?"В сети":"Нет связи с сервером";
    CancellationTokenSource? session;
    public ChatClient(string id,string directory,Func<CancellationToken,Task<Stream>> open) {
        account=id;Log=new(directory);connect=open;people=Log.LastBook();
    }
    public void Start()=>End=Task.Run(Run);
    public void Pause(bool value) {
        paused=value;
        lock(gate)session?.Cancel();
        Wake();
    }
    void Wake(){try{signal.Release();}catch(SemaphoreFullException){}}
    public void Queue(string peer,string text,string fileName="",byte[]? file=null) {
        if(!people.Any(p=>p.Id==peer))throw new InvalidOperationException("Сотрудник недоступен.");
        Log.Append(new("message",peer,Guid.NewGuid(),text,fileName,file?.Length??0),true,file);
        Wake();
    }
    public void Cancel(Guid id) {
        lock(gate) {
            if(sending==id)upload?.Cancel();
            Log.Cancel(id);
        }
    }
    public void React(ChatItem message,string symbol) {
        if(!people.Any(p=>p.Id==message.Peer))throw new InvalidOperationException("Сотрудник недоступен.");
        Log.ToggleReaction(message,symbol);
        Wake();
    }
    public void Clear(string peer) {
        lock(gate) {upload?.Cancel();Log.Clear(peer);}
    }
    async Task Run() {
        while(!stop.IsCancellationRequested) {
            using var run=CancellationTokenSource.CreateLinkedTokenSource(stop.Token);
            lock(gate)session=run;
            try {
                if(!paused) {
                    using var wire=new ChatWire(await connect(run.Token));
                    var reader=Receive(wire,run.Token);
                    var sender=Transmit(wire,run.Token);
                    await Task.WhenAny(reader,sender);
                    run.Cancel();wire.Dispose();
                    await Task.WhenAll(reader,sender);
                }
            }catch(Exception e) when (e is not OutOfMemoryException) {
                if(e is Microsoft.Data.Sqlite.SqliteException)Paths.Fault(Paths.Profile,e);
            }finally{
                lock(gate)session=null;
                connected=false;
                people=people.Select(p=>p with { Online=false }).ToArray();
                Changed?.Invoke(null);
            }
            if(stop.IsCancellationRequested)return;
            try { await signal.WaitAsync(paused?Timeout.Infinite:3000,stop.Token); }
            catch(OperationCanceledException){return;}
        }
    }
    async Task Receive(ChatWire wire,CancellationToken ct) {
        while(!ct.IsCancellationRequested) {
            var (packet,file)=await wire.Read(true,ct);
            switch(packet.Op) {
                case "book":
                    if (packet.Peer!=account)throw new InvalidDataException();
                    people=Contact.Sort(packet.People!);
                    Log.SaveBook(people);
                    connected=true;Wake();Changed?.Invoke(null);break;
                case "message":
                    if(!people.Any(p=>p.Id==packet.Peer))break;
                    bool fresh=Log.Append(packet,false,file);
                    if(fresh)Changed?.Invoke(packet.Peer);
                    await wire.Send(new("receipt",packet.Peer,packet.Id),null,ct);break;
                case "receipt":
                    if(Log.Delivered(packet.Peer,packet.Id)) {
                        Wake();Changed?.Invoke(null);
                    }
                    break;
                case "reaction":
                    if(!people.Any(p=>p.Id==packet.Peer))break;
                    if(Log.AcceptReaction(packet))Changed?.Invoke(null);
                    await wire.Send(new("reaction-ack",packet.Peer,packet.Id),null,ct);
                    break;
                case "reaction-ack":
                    if(Log.ConfirmReaction(packet.Peer,packet.Id)){ Wake();Changed?.Invoke(null); }
                    break;
            }
        }
    }
    async Task Transmit(ChatWire wire,CancellationToken ct) {
        long nextPing=0;
        var retry=new Dictionary<Guid,long>();
        while(!ct.IsCancellationRequested) {
            if(Paths.Now>=nextPing) {await wire.Send(new("ping",Text:ChatFrame.ReactionSupport),null,ct);nextPing=Paths.Now+15;}
            var ready=people.Where(p=>p.Online).Select(p=>p.Id).ToHashSet();
            (ChatFrame packet,byte[]? bytes)? next;
            using var send=CancellationTokenSource.CreateLinkedTokenSource(ct);
            lock(gate){
                next=ready.Count==0?null:Log.Next(ready);
                if(next==null && ready.Count!=0 &&
                   Log.NextReaction(people.Where(p=>p.Online && p.Reactions).Select(p=>p.Id).ToHashSet()) is {} reaction)
                    next=(reaction,null);
                if(next!=null){sending=next.Value.packet.Id;upload=send;}
            }
            int delay=15000;
            if(next is (var packet,var bytes)){
                try {
                    if(!retry.TryGetValue(packet.Id,out long when)||Paths.Now>=when) {
                        retry.Clear();retry[packet.Id]=Paths.Now+15;
                        int step=-1;
                        await wire.Send(packet,bytes,send.Token,p=>{
                            if(p/5!=step){step=p/5;Progress?.Invoke(packet.Id,p);}
                        });
                    }
                    delay=3000;
                }finally{lock(gate){sending=Guid.Empty;upload=null;}}
            }
            await signal.WaitAsync(delay,ct);
        }
    }
    public void Dispose() { stop.Cancel(); lock(gate)session?.Cancel(); Wake(); }
}
