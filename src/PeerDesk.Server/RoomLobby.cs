using System.Security.Cryptography;

namespace PeerDesk.Server;

// Private discovery for registered devices and short-lived room guests. A room is not a device credential or permission grant.
// All state transitions share the session gate. Password derivation never holds that gate.
internal sealed class RoomLobby
{
    internal sealed record Entry(string Name, string Nickname, string Password, bool Create, string? ExpectedId);
    internal sealed record Ticket(string RoomId);
    internal sealed record Request(string RoomId, string Target, string Mode);
    private sealed record Member(string Nickname, DateTimeOffset Seen);
    private sealed class Room(string name, FixedPasswordCredential verifier)
    {
        internal readonly string Name = name;
        internal readonly string Id = Convert.ToHexString(RandomNumberGenerator.GetBytes(16));
        internal readonly FixedPasswordCredential Verifier = verifier;
        internal readonly Dictionary<string,Member> People = new();
    }
    private readonly Dictionary<string, Room> rooms = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, Room> membership = new();
    private readonly Dictionary<string,Queue<DateTimeOffset>> attempts = new();
    private readonly object gate;
    private readonly Func<DateTimeOffset> clock;
    private readonly Func<string,bool> registered;
    private readonly Action<string> revoke;
    internal RoomLobby(object gate, Func<DateTimeOffset> clock, Func<string,bool> registered, Action<string> revoke)
    {
        this.gate=gate; this.clock=clock; this.registered=registered; this.revoke=revoke;
    }
    private static bool Label(string? value) => value is {Length: >=1 and <=24} && value.Trim()==value &&
        value.All(c=>char.IsLetterOrDigit(c)||c is ' ' or '-' or '_');

    internal bool Joined(string id) => membership.ContainsKey(id);
    internal bool Together(string a,string b,string roomId) =>
        membership.TryGetValue(a,out var first) && first.Id==roomId && membership.TryGetValue(b,out var second) && ReferenceEquals(first,second);
    internal void Remove(string id)
    {
        if(!membership.Remove(id,out var room))return;
        room.People.Remove(id);
        if(room.People.Count==0)rooms.Remove(room.Name);
        revoke(id);
    }
    // Called under the session gate, including by the media lease path.
    private DateTimeOffset nextSweep;
    internal void Sweep(bool force=false)
    {
        if(membership.Count==0&&attempts.Count==0)return;
        var now=clock();
        if(!force&&now<nextSweep&&nextSweep-now<=TimeSpan.FromSeconds(1))return;
        nextSweep=now.AddSeconds(1);
        foreach(var (id,r) in membership.ToArray()){
            var age=now-r.People[id].Seen;
            if(age<TimeSpan.Zero||age>=TimeSpan.FromSeconds(45)||!registered(id))Remove(id);
        }
        foreach(var (id,q) in attempts.ToArray())
            if(!registered(id)||q.Count==0||now-q.Last()>=TimeSpan.FromMinutes(1))attempts.Remove(id);
    }
    private static IResult Snapshot(Room r) => Results.Ok(new {roomId=r.Id, name=r.Name,
        peers=r.People.Select(p=>new {deviceId=p.Key,nickname=p.Value.Nickname}).ToArray()});

    internal async Task<IResult> Enter(string id, Entry? e, CancellationToken ct, string? guestToken=null)
    {
        if(e==null||!Label(e.Name)||!Label(e.Nickname)||!FixedPasswordCredential.IsAcceptable(e.Password)||
            string.IsNullOrWhiteSpace(e.Password)||e.ExpectedId?.Length>32)return Results.BadRequest();
        Room? original;
        lock(gate){
            Sweep(true);
            if(!registered(id))return Results.Unauthorized();
            var now=clock();
            if(!attempts.TryGetValue(id,out var q))attempts[id]=q=new();
            while(q.Count>0&&now-q.Peek()>=TimeSpan.FromMinutes(1))q.Dequeue();
            if(q.Count>=6)return Results.StatusCode(429);
            q.Enqueue(now);
            rooms.TryGetValue(e.Name,out original);
            if(e.Create&&(original!=null||e.ExpectedId!=null))return Results.Conflict();
        }
        FixedPasswordCredential? created=null;
        if(e.Create){
            created=await FixedPasswordCredential.CreateBoundedAsync(e.Password,1,ct);
            if(created==null)return Results.StatusCode(429);
        }else{
            var ok=await (original?.Verifier??FixedPasswordCredential.None).VerifyBoundedAsync(e.Password,ct);
            if(!ok.HasValue)return Results.StatusCode(429);
            if(!ok.Value||original==null||e.ExpectedId!=null&&original.Id!=e.ExpectedId)return Results.StatusCode(403);
        }
        lock(gate){
            ct.ThrowIfCancellationRequested();
            Sweep(true);
            if(!registered(id))return Results.Unauthorized();
            rooms.TryGetValue(e.Name,out var current);
            if(!ReferenceEquals(original,current))return Results.Conflict();
            if(membership.TryGetValue(id,out var prior)&&!ReferenceEquals(prior,current))return Results.Conflict();
            if(current==null){
                if(!e.Create||created==null||rooms.Count>=128)return Results.StatusCode(429);
                rooms[e.Name]=current=new Room(e.Name,created);
            }
            if(!current.People.ContainsKey(id)&&current.People.Count>=32)return Results.StatusCode(429);
            if(current.People.Any(p=>p.Key!=id&&string.Equals(p.Value.Nickname,e.Nickname,StringComparison.OrdinalIgnoreCase)))return Results.Conflict();
            current.People[id]=new Member(e.Nickname,clock());
            membership[id]=current;
            if(guestToken!=null)
                return Results.Ok(new {deviceId=id,bearerToken=guestToken,roomId=current.Id,name=current.Name,
                    peers=current.People.Select(p=>new {deviceId=p.Key,nickname=p.Value.Nickname}).ToArray()});
            return Snapshot(current);
        }
    }
    internal IResult Visit(string id,Ticket? ticket,bool leave)
    {
        lock(gate){
            Sweep(true);
            if(!registered(id)||!membership.TryGetValue(id,out var room)||room.Id!=ticket?.RoomId)return Results.StatusCode(403);
            if(leave){Remove(id);return Results.Ok(new {left=true});}
            room.People[id]=room.People[id] with {Seen=clock()};
            return Snapshot(room);
        }
    }
}