using System.DirectoryServices;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Principal;
using System.ServiceProcess;

namespace Spira;

// No discovery and no network fallback in the home lab. Production endpoints are
// enabled explicitly by an administrator. The role and the sender belong to the server.
internal record DomainChat(string Host,int Port) {
    internal static string Config=>Path.Combine(AppContext.BaseDirectory,"chat.json");
    internal static DomainChat Load(){
        var x=JsonSerializer.Deserialize<DomainChat>(File.ReadAllText(Config));
        if(x==null||string.IsNullOrEmpty(x.Host)||!x.Host.Contains('.')||
           Uri.CheckHostName(x.Host)!=UriHostNameType.Dns||x.Port is <1024 or >65535)
            throw new InvalidDataException("Проверьте имя сервера и порт в chat.json.");
        return x;
    }
    public static void Check(NegotiateStream s) {
        if(!s.IsAuthenticated||!s.IsMutuallyAuthenticated||!s.IsEncrypted||!s.IsSigned)
            throw new AuthenticationException("Требуется взаимная проверка подлинности и шифрование.");
    }
    public async Task<Stream> Open(CancellationToken stop) {
        using var limit=CancellationTokenSource.CreateLinkedTokenSource(stop);
        limit.CancelAfter(TimeSpan.FromSeconds(15));
        var tcp=new TcpClient{NoDelay=true};
        try {
            await tcp.ConnectAsync(Host,Port,limit.Token);
            var s=new NegotiateStream(tcp.GetStream(),false);
            using var cancel=limit.Token.Register(tcp.Dispose);
            await s.AuthenticateAsClientAsync(CredentialCache.DefaultNetworkCredentials,"SpiraChat/"+Host,
                ProtectionLevel.EncryptAndSign,TokenImpersonationLevel.Identification);
            Check(s);return s;
        }catch{tcp.Dispose();throw;}
    }
}

internal record RelaySettings(string Bind,int Port,string UsersGroupDN,string ITGroupDN) {
    public Contact[] Members() {
        var people=new Dictionary<string,Contact>();
        const AuthenticationTypes auth=AuthenticationTypes.Secure|AuthenticationTypes.Signing|AuthenticationTypes.Sealing;
        void Add(string group,bool it) {
            if(!group.StartsWith("CN=",StringComparison.OrdinalIgnoreCase))throw new InvalidDataException();
            using var g=new DirectoryEntry("LDAP://"+group,null,null,auth);
            if(g.SchemaClassName!="group")throw new InvalidDataException();
            foreach(string member in g.Properties["member"]) {
                using var user=new DirectoryEntry("LDAP://"+member,null,null,auth);
                if(user.SchemaClassName!="user")continue;
                string Field(string name)=>user.Properties[name].Value?.ToString()?.Trim()??"";
                if(!int.TryParse(Field("userAccountControl"),out int flags)||(flags&2)!=0)continue;
                if(user.Properties["objectSid"].Value is not byte[] sid)continue;
                string id=new SecurityIdentifier(sid,0).Value;
                string name=(Field("sn")+" "+Field("givenName")).Trim();
                string login=Field("sAMAccountName");
                if(name=="")name=Field("displayName");
                people[id]=new(id,name==""?login:name,Field("department"),login,it);
            }
        }
        if(string.Equals(UsersGroupDN,ITGroupDN,StringComparison.OrdinalIgnoreCase))throw new InvalidDataException();
        Add(UsersGroupDN,false); Add(ITGroupDN,true);
        if(people.Count>1000||!people.Values.Any(p=>p.IT))throw new InvalidDataException();
        return people.Values.ToArray();
    }
}

internal sealed class RelayService:ServiceBase {
    readonly CancellationTokenSource stop=new();
    readonly SemaphoreSlim capacity=new(250);
    TcpListener? socket;
    ChatRelay? hub;
    public RelayService(){ServiceName="SpiraChat";AutoLog=false;}
    protected override void OnStart(string[] args) {
        var file=Path.Combine(AppContext.BaseDirectory,"relay.json");
        var cfg=JsonSerializer.Deserialize<RelaySettings>(File.ReadAllText(file))??throw new InvalidDataException();
        var ip=IPAddress.Parse(cfg.Bind);
        if(ip.Equals(IPAddress.Any)||ip.Equals(IPAddress.IPv6Any)||cfg.Port is <1024 or >65535)throw new InvalidDataException();
        RequestAdditionalTime(90000);
        hub=new(cfg.Members());
        socket=new(ip,cfg.Port);socket.Start();
        _=Listen(socket,hub,stop.Token);
    }
    async Task Listen(TcpListener server,ChatRelay relay,CancellationToken ct) {
        try {
            while(!ct.IsCancellationRequested) {
                var client=await server.AcceptTcpClientAsync(ct);
                if(!capacity.Wait(0)){client.Dispose();continue;}
                _=Authenticate(client,relay,ct);
            }
        } catch(Exception)when(ct.IsCancellationRequested){}
        catch{Stop();}
    }
    async Task Authenticate(TcpClient client,ChatRelay relay,CancellationToken ct) {
        try {
            using var wire=new NegotiateStream(client.GetStream(),false);
            using(var timeout=CancellationTokenSource.CreateLinkedTokenSource(ct)) {
                timeout.CancelAfter(TimeSpan.FromSeconds(15));
                using var cancel=timeout.Token.Register(client.Dispose);
                await wire.AuthenticateAsServerAsync(CredentialCache.DefaultNetworkCredentials,
                    ProtectionLevel.EncryptAndSign,TokenImpersonationLevel.Identification);
                DomainChat.Check(wire);
            }
            if(wire.RemoteIdentity is WindowsIdentity user && user.User is { } sid)
                await relay.Serve(sid.Value,wire);
        }catch(Exception e)when(e is not OutOfMemoryException){ /* Reject the session. No message content is logged. */ }
        finally {client.Dispose();capacity.Release();}
    }
    protected override void OnStop(){stop.Cancel();socket?.Stop();hub?.Dispose();}
}
