using Microsoft.Data.Sqlite;
namespace Spira;

internal record ChatItem(Guid Id,string Peer,bool Mine,long Time,string Text,string Name,int Size,bool Pending,
                         string OwnReaction="", string PeerReaction="", bool ReactionPending=false);
internal record ChatSummary(string Peer,long Last,int Unread,int Pending);

// An attachment and its message are committed together before acknowledging receipt.
// Each Windows profile and each lab role gets a different database. No telemetry connection.
internal sealed partial class ChatLog {
    readonly string database;
    public static int StoredUnread(string directory){
        string file=Path.Combine(directory,"History.db");
        if(!File.Exists(file))return 0;
        try{
            using var c=new SqliteConnection(new SqliteConnectionStringBuilder{
                DataSource=file,Mode=SqliteOpenMode.ReadOnly,Pooling=false,DefaultTimeout=1
            }.ToString());
            c.Open();
            using var cmd=Command(c,"SELECT count(*) FROM messages WHERE unread=1");
            return Convert.ToInt32(cmd.ExecuteScalar());
        }catch(SqliteException){return 0;}
    }
    public ChatLog(string directory) {
        Directory.CreateDirectory(directory);
        database=new SqliteConnectionStringBuilder{DataSource=Path.Combine(directory,"History.db"),Pooling=false}.ToString();
        using var c=Open();
        using var command=Command(c,"""
            CREATE TABLE IF NOT EXISTS messages (
                seq INTEGER PRIMARY KEY, id TEXT NOT NULL, peer TEXT NOT NULL, mine INTEGER NOT NULL,
                tm INTEGER NOT NULL, body TEXT NOT NULL, filename TEXT NOT NULL, size INTEGER NOT NULL,
                payload BLOB, pending INTEGER NOT NULL, unread INTEGER NOT NULL,
                UNIQUE (peer,mine,id));
            CREATE INDEX IF NOT EXISTS queue ON messages(pending,seq);
            CREATE INDEX IF NOT EXISTS history ON messages(peer,seq);
            CREATE TABLE IF NOT EXISTS localbook (id INTEGER PRIMARY KEY, people TEXT NOT NULL);
            CREATE TABLE IF NOT EXISTS reactions (
                message INTEGER PRIMARY KEY, own TEXT NOT NULL DEFAULT '', other TEXT NOT NULL DEFAULT '',
                revision INTEGER NOT NULL DEFAULT 0, received INTEGER NOT NULL DEFAULT 0, operation TEXT);
            CREATE UNIQUE INDEX IF NOT EXISTS pending_reactions ON reactions(operation) WHERE operation IS NOT NULL;
            CREATE TRIGGER IF NOT EXISTS drop_reactions AFTER DELETE ON messages
                BEGIN DELETE FROM reactions WHERE message=OLD.seq; END;
            """);
        command.ExecuteNonQuery();
    }
    public Contact[] LastBook() {
        using var c=Open();
        using var cmd=Command(c,"SELECT people FROM localbook WHERE id=1");
        return cmd.ExecuteScalar() is string json?JsonSerializer.Deserialize<Contact[]>(json)??[]:[];
    }
    public void SaveBook(Contact[] people) {
        string value=JsonSerializer.Serialize(people.Select(p=>p with {Online=false}));
        Execute("INSERT INTO localbook VALUES(1,@p0) ON CONFLICT(id) DO UPDATE SET people=excluded.people WHERE people<>excluded.people",value);
    }
    SqliteConnection Open() {
        var c=new SqliteConnection(database);
        c.Open();return c;
    }
    static SqliteCommand Command(SqliteConnection con,string sql,params object?[] values) {
        var cmd=con.CreateCommand();cmd.CommandText=sql;
        for(int i=0;i<values.Length;i++)cmd.Parameters.AddWithValue("@p"+i,values[i]??DBNull.Value);
        return cmd;
    }
    int Execute(string sql,params object?[] values) {
        using var c=Open();
        using var cmd=Command(c,sql,values);
        return cmd.ExecuteNonQuery();
    }
    public bool Append(ChatFrame m,bool mine,byte[]? file) {
        m.Validate(true);
        if(m.Op!="message" || (file?.Length??0)!=m.Size || (file!=null)!=(m.Name.Length>0))throw new InvalidDataException();
        return Execute("""
            INSERT OR IGNORE INTO messages(id,peer,mine,tm,body,filename,size,payload,pending,unread)
            VALUES(@p0,@p1,@p2,@p3,@p4,@p5,@p6,@p7,@p2,1-@p2)
            """,m.Id.ToString("N"),m.Peer,mine,Paths.Now,m.Text,m.Name,m.Size,file)==1;
    }
    public bool Delivered(string peer,Guid id)=>Execute("UPDATE messages SET pending=0 WHERE peer=@p0 AND id=@p1 AND mine=1 AND pending=1",peer,id.ToString("N"))==1;
    public void Read(string peer)=>Execute("UPDATE messages SET unread=0 WHERE peer=@p0 AND unread=1",peer);
    public void Cancel(Guid id)=>Execute("DELETE FROM messages WHERE mine=1 AND pending=1 AND id=@p0",id.ToString("N"));
    public void Clear(string peer) {
        using var c=Open();
        using var cmd=Command(c,"PRAGMA secure_delete=ON; DELETE FROM messages WHERE peer=@p0; VACUUM;",peer);
        cmd.ExecuteNonQuery();
    }
    public List<ChatSummary> Summary() {
        using var c=Open();
        using var cmd=Command(c,"SELECT peer,MAX(seq),SUM(unread),SUM(pending) FROM messages GROUP BY peer ORDER BY 2 DESC");
        using var reader=cmd.ExecuteReader();
        var result=new List<ChatSummary>();
        while(reader.Read())result.Add(new(reader.GetString(0),reader.GetInt64(1),reader.GetInt32(2),reader.GetInt32(3)));
        return result;
    }
    public List<ChatItem> History(string peer,int limit=60) {
        using var c=Open();
        using var cmd=Command(c,"""
            SELECT id,peer,mine,tm,body,filename,size,pending,
                   coalesce(r.own,''),coalesce(r.other,''),r.operation IS NOT NULL
            FROM messages m LEFT JOIN reactions r ON r.message=m.seq
            WHERE m.peer=@p0 ORDER BY m.seq DESC LIMIT @p1
            """,peer,limit);
        using var r=cmd.ExecuteReader();
        var rows=new List<ChatItem>();
        while(r.Read())rows.Add(new(Guid.Parse(r.GetString(0)),peer,r.GetBoolean(2),r.GetInt64(3),r.GetString(4),
            r.GetString(5),r.GetInt32(6),r.GetBoolean(7),r.GetString(8),r.GetString(9),r.GetBoolean(10)));
        rows.Reverse();return rows;
    }
    public byte[]? FileData(ChatItem item) {
        using var c=Open();
        using var cmd=Command(c,"SELECT payload FROM messages WHERE id=@p0 AND peer=@p1 AND mine=@p2",item.Id.ToString("N"),item.Peer,item.Mine);
        return cmd.ExecuteScalar() as byte[];
    }
    public (ChatFrame packet, byte[]? bytes)? Next(HashSet<string> online) {
        using var c=Open();
        using var cmd=Command(c,"SELECT peer,id,body,filename,size,payload FROM messages WHERE pending=1 ORDER BY seq");
        using var r=cmd.ExecuteReader();
        while(r.Read()) {
            var peer=r.GetString(0);
            if(!online.Contains(peer))continue;
            return (new("message",peer,Guid.Parse(r.GetString(1)),r.GetString(2),r.GetString(3),r.GetInt32(4)),r.IsDBNull(5)?null:(byte[])r[5]);
        }
        return null;
    }
}
