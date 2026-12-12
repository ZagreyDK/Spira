using System.IO.Pipes;
using System.Buffers.Binary;
using System.Globalization;
using System.Collections.Concurrent;

namespace Spira;

internal record Contact(string Id, string Name, string Department, string Login, bool IT, bool Online = false, bool Reactions = false) {
    public static Contact[] Sort(IEnumerable<Contact> source) =>
        source.OrderBy(x => x.Name, StringComparer.Create(CultureInfo.GetCultureInfo("ru-RU"), true))
              .ThenBy(x => x.Login, StringComparer.OrdinalIgnoreCase).ToArray();
    public static bool Permitted(Contact from, Contact to) => from.Id != to.Id && (from.IT || to.IT);
    public bool Matches(string query) {
        static string Fold(string s) => s.ToLowerInvariant().Replace('ё','е');
        string label = Fold($"{Name} {Department} @{Login}");
        return Fold(query).Split(' ', StringSplitOptions.RemoveEmptyEntries).All(label.Contains);
    }
}

internal record ChatFrame(string Op, string Peer = "", Guid Id = default, string Text = "",
                          string Name = "", int Size = 0, Contact[]? People = null,
                          Guid Target = default, bool TargetMine = false, long Revision = 0) {
    public const string ReactionSupport = "spira.reactions/1";
    public const int Limit = 10 * 1024 * 1024;
    public void Validate(bool incoming) {
        if (Peer == null || Peer.Length > 200 || Text == null || Text.Length > 8000 || Name == null ||
            Name.Length > 220 || Name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 ||
            Name.Any(c => char.IsControl(c) || char.GetUnicodeCategory(c) == UnicodeCategory.Format) ||
            Name is "." or ".." || Size is < 0 or > Limit)
            throw new InvalidDataException("Проверьте размер файла, имя и длину сообщения.");
        bool ok = Op switch {
            "message" => Id != Guid.Empty && Peer.Length > 0 && People == null &&
                         (Name.Length > 0 || (Size == 0 && !string.IsNullOrWhiteSpace(Text))),
            "receipt" => Id != Guid.Empty && Peer.Length > 0 && Size == 0 && People == null,
            "reaction" => Id!=Guid.Empty && Peer.Length>0 && Target!=Guid.Empty && Revision>0 &&
                Size==0 && People==null && Name=="" && (Text=="" || ReactionSet.Valid(Text)),
            "reaction-ack" => Id!=Guid.Empty && Peer.Length>0 && Size==0 && People==null && Name=="" && Text=="",
            "book" => incoming && Size == 0 && People is {Length: <= 2000},
            "ping" => Size == 0 && People == null,
            _ => false
        };
        if (!ok) throw new InvalidDataException("Неизвестный формат сообщения.");
    }
}

// One writer per duplex stream. File bytes do not pass through the JSON serializer.
internal sealed class ChatWire(Stream stream) : IDisposable {
    internal volatile bool Reactions;
    readonly SemaphoreSlim writer = new(1,1);
    public async Task Send(ChatFrame packet, byte[]? bytes, CancellationToken stop, Action<int>? progress = null) {
        packet.Validate(true);
        if ((bytes?.Length ?? 0) != packet.Size) throw new InvalidDataException();
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(stop);
        limit.CancelAfter(TimeSpan.FromSeconds(60));
        var ct = limit.Token;
        await writer.WaitAsync(ct);
        try {
            var json = JsonSerializer.SerializeToUtf8Bytes(packet);
            byte[] length = new byte[4];
            BinaryPrimitives.WriteInt32LittleEndian(length,json.Length);
            await stream.WriteAsync(length,ct);
            await stream.WriteAsync(json,ct);
            if (bytes != null) {
                for (int i=0; i<bytes.Length;) {
                    int n = Math.Min(65536, bytes.Length-i);
                    await stream.WriteAsync(bytes.AsMemory(i,n),ct);
                    i += n;
                    progress?.Invoke(100*i/bytes.Length);
                }
            }
            await stream.FlushAsync(ct);
        } catch { Dispose(); throw; }
        finally { writer.Release(); }
    }
    public async Task<(ChatFrame packet,byte[]? file)> Read(bool incoming, CancellationToken stop) {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(stop);
        limit.CancelAfter(TimeSpan.FromSeconds(75));
        var ct = limit.Token;
        byte[] prefix = new byte[4];
        await stream.ReadExactlyAsync(prefix,ct);
        int n = BinaryPrimitives.ReadInt32LittleEndian(prefix);
        if (n < 2 || n > (incoming ? 2_000_000 : 65536)) throw new InvalidDataException();
        byte[] json = new byte[n];
        await stream.ReadExactlyAsync(json,ct);
        var packet = JsonSerializer.Deserialize<ChatFrame>(json) ?? throw new InvalidDataException();
        packet.Validate(incoming);
        byte[]? file = null;
        if (packet.Name.Length > 0) {
            file = new byte[packet.Size];
            await stream.ReadExactlyAsync(file,ct);
        }
        return (packet,file);
    }
    public void Dispose() => stream.Dispose();
}

// A relay never opens a database or accepts a sender ID from a client.
internal sealed class ChatRelay(IEnumerable<Contact> directory) : IDisposable {
    readonly Dictionary<string,Contact> accounts = directory.ToDictionary(p=>p.Id);
    readonly ConcurrentDictionary<string,ChatWire> live = new();
    readonly object changes = new();
    readonly CancellationTokenSource shutdown = new();
    public Contact[] Visible(string id) {
        var me=accounts[id];
        return Contact.Sort(accounts.Values.Where(p=>Contact.Permitted(me,p))
            .Select(p=>live.TryGetValue(p.Id,out var wire)
                ?p with { Online=true,Reactions=wire.Reactions }:p));
    }
    // Per-stream serialization keeps presence ordered. A suspended client must not
    // block directory updates and message acknowledgements on all other streams.
    async Task Push(string id,ChatWire socket) {
        try { await socket.Send(new("book",id,People:Visible(id)),null,shutdown.Token); }
        catch { socket.Dispose(); }
    }
    void Publish() {
        lock(changes) {
            if(shutdown.IsCancellationRequested)return;
            foreach(var pair in live.ToArray())_=Push(pair.Key,pair.Value);
        }
    }
    public async Task Serve(string id, Stream channel) {
        using var wire=new ChatWire(channel);
        if (!accounts.TryGetValue(id,out var me) || shutdown.IsCancellationRequested || !live.TryAdd(id,wire))return;
        try {
            Publish();
            while (!shutdown.IsCancellationRequested) {
                var (frame,bytes)=await wire.Read(false,shutdown.Token);
                if (frame.Op=="ping") {
                    if(!wire.Reactions && frame.Text==ChatFrame.ReactionSupport){ wire.Reactions=true;Publish(); }
                    await wire.Send(new("ping"),null,shutdown.Token);continue;
                }
                if (!accounts.TryGetValue(frame.Peer,out var recipient) || !Contact.Permitted(me,recipient))continue;
                if (live.TryGetValue(recipient.Id,out var remote)) {
                    if(frame.Op is "reaction" or "reaction-ack" && (!wire.Reactions || !remote.Reactions))continue;
                    try { await remote.Send(frame with { Peer=id },bytes,shutdown.Token); }
                    catch { remote.Dispose(); }
                }
            }
        } catch (Exception ex) when (ex is IOException or OperationCanceledException or ObjectDisposedException or InvalidDataException or JsonException) {}
        finally { live.TryRemove(id,out _); Publish(); }
    }
    public void Dispose() {
        shutdown.Cancel();
        foreach(var socket in live.Values)socket.Dispose();
    }
}

internal sealed class ChatLab : IDisposable {
    public const string Admin="it1", Staff="u1";
    public static readonly Contact[] Directory=Generate();
    readonly ChatRelay relay=new(Directory);
    static Contact[] Generate() {
        List<Contact> list=[
            new(Admin,"Крылов Олег","ИТ","o.krylov",true),
            new("it2","Лебедева Вера","ИТ · 1С","v.lebedeva",true),
            new("it3","Орлов Виктор","ИТ","v.orlov",true),
            new(Staff,"Белова Анна","Бухгалтерия","a.belova",false)
        ];
        string[] last=["Андреев","Быков","Волков","Громов","Демин","Ершов","Жуков","Зимин","Иванов","Климов","Лукин","Морозов","Никитин","Осипов","Петров","Рыбаков","Смирнов","Тихонов","Ушаков","Федотов","Харитонов","Цветков","Чижов","Шишкин","Щукин","Юдин","Яковлев"];
        string[] first=["Дмитрий","Елена","Илья","Дарья","Александр","Мария"];
        string[] dept=["Продажи","Логистика","Склад","Закупки","Бухгалтерия","Отдел кадров","Маркетинг"];
        for(int i=0;list.Count<150;i++){
            int k=i/last.Length;
            list.Add(new("u"+(i+2),last[i%last.Length]+(k%2==1?"а ":" ")+first[k],dept[i%dept.Length],"demo"+(i+2),false));
        }
        return list.ToArray();
    }
    // Private, random, local-only channel for each of the two test windows.
    public async Task<Stream> Open(string id,CancellationToken stop) {
        string name="SpiraLab-"+Guid.NewGuid().ToString("N");
        var options=PipeOptions.Asynchronous|PipeOptions.CurrentUserOnly;
        var server=new NamedPipeServerStream(name,PipeDirection.InOut,1,PipeTransmissionMode.Byte,options,65536,65536);
        var client=new NamedPipeClientStream(".",name,PipeDirection.InOut,options);
        try {
            await Task.WhenAll(server.WaitForConnectionAsync(stop),client.ConnectAsync(5000,stop));
            _=relay.Serve(id,server);
            return client;
        }catch{server.Dispose();client.Dispose();throw;}
    }
    public void Dispose()=>relay.Dispose();
}
