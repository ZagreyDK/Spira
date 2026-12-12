namespace Spira;

internal static class ReactionSet {
    public static readonly (string Symbol,string Name)[] All=[
        ("👍","Нравится"),("❤️","Сердце"),("😂","Смешно"),("😮","Удивление"),
        ("😢","Грустно"),("😡","Сердитый"),("👎","Не нравится"),("🔥","Огонь")
    ];
    public static bool Valid(string symbol)=>All.Any(r=>r.Symbol==symbol);
    public static string Describe(string symbol)=>All.First(r=>r.Symbol==symbol).Name;
}

internal sealed partial class ChatLog {
    // One row per local message. Only the latest local choice needs to cross the wire.
    // The pair of revision counters also covers removal and delayed duplicate packets.
    public void ToggleReaction(ChatItem item,string symbol) {
        if(!ReactionSet.Valid(symbol))throw new ArgumentException("Выберите реакцию из списка.");
        if(Execute("""
            INSERT INTO reactions(message,own,revision,operation)
            SELECT seq,@p3,1,@p4 FROM messages WHERE peer=@p0 AND id=@p1 AND mine=@p2
            ON CONFLICT(message) DO UPDATE SET
                own=CASE WHEN own=excluded.own THEN '' ELSE excluded.own END,
                revision=revision+1,operation=excluded.operation
            """,item.Peer,item.Id.ToString("N"),item.Mine,symbol,Guid.NewGuid().ToString("N"))!=1)
            throw new InvalidOperationException("Сообщение уже удалено.");
    }
    public ChatFrame? NextReaction(HashSet<string> online) {
        if(online.Count==0)return null;
        using var c=Open();
        using var cmd=Command(c,"""
            SELECT m.peer,r.operation,r.own,m.id,m.mine,r.revision
            FROM reactions r JOIN messages m ON m.seq=r.message
            WHERE r.operation IS NOT NULL AND m.pending=0 ORDER BY m.seq
            """);
        using var reader=cmd.ExecuteReader();
        while(reader.Read()) {
            string peer=reader.GetString(0);
            if(!online.Contains(peer))continue;
            return new("reaction",peer,Guid.Parse(reader.GetString(1)),reader.GetString(2),
                Target:Guid.Parse(reader.GetString(3)),TargetMine:reader.GetBoolean(4),Revision:reader.GetInt64(5));
        }
        return null;
    }
    public bool AcceptReaction(ChatFrame frame) {
        frame.Validate(true);
        if(frame.Op!="reaction")throw new InvalidDataException();
        // TargetMine describes the author's side at the sender, so invert it here.
        // An unknown or locally cleared message must never be recreated by a reaction.
        return Execute("""
            INSERT INTO reactions(message,other,received)
            SELECT seq,@p3,@p4 FROM messages WHERE peer=@p0 AND id=@p1 AND mine=@p2
            ON CONFLICT(message) DO UPDATE SET other=excluded.other,received=excluded.received
            WHERE received<excluded.received
            """,frame.Peer,frame.Target.ToString("N"),!frame.TargetMine,frame.Text,frame.Revision)==1;
    }
    public bool ConfirmReaction(string peer,Guid operation)=>Execute("""
        UPDATE reactions SET operation=NULL WHERE operation=@p0
        AND EXISTS(SELECT 1 FROM messages WHERE seq=reactions.message AND peer=@p1)
        """,operation.ToString("N"),peer)==1;
}
