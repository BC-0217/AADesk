using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;
using PeerDesk.Core;
using PeerDesk.Server;

int failures = 0;
void Check(bool condition, string name)
{
    Console.WriteLine((condition ? "PASS " : "FAIL ") + name);
    if (!condition) failures++;
}

// Loopback self-signed cert exported through PFX (DefaultKeySet) so Schannel finds the key.
using var rsa = RSA.Create(2048);
var certReq = new CertificateRequest("CN=localhost", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
var san = new SubjectAlternativeNameBuilder();
san.AddDnsName("localhost");
san.AddIpAddress(IPAddress.Loopback);
certReq.CertificateExtensions.Add(san.Build());
using var raw = certReq.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(1));
using var cert = X509CertificateLoader.LoadPkcs12(raw.Export(X509ContentType.Pfx), (string?)null, X509KeyStorageFlags.DefaultKeySet);
string pin = Convert.ToHexString(cert.GetCertHash(HashAlgorithmName.SHA256));

const string invite = "SNAPSHOT_SMOKE_INVITATION_OK";
var clock = new TestClock { CurrentTime = DateTimeOffset.FromUnixTimeSeconds(1_800_000_000) };
var app = PeerDeskServerApp.BuildApp(Array.Empty<string>(), new ServerOptions
{
    InvitationCode = invite,
    EphemeralCertificate = cert,
    Clock = clock,
    Port = 0,
    SessionTtl = TimeSpan.FromSeconds(60)
});
await app.StartAsync();
try
{
    string baseUrl = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First();
    using var client = PinnedHttpClientFactory.CreateClient(pin);

    HttpRequestMessage Req(HttpMethod method, string path, string? token, object? body = null)
    {
        var r = new HttpRequestMessage(method, baseUrl + path);
        if (token != null) r.Headers.Add("Authorization", $"Bearer {token}");
        if (body != null) r.Content = JsonContent.Create(body);
        return r;
    }
    async Task<T> Post<T>(string path, string? token, object body)
    {
        using var resp = await client.SendAsync(Req(HttpMethod.Post, path, token, body));
        if (!resp.IsSuccessStatusCode) throw new InvalidOperationException($"{path} -> {(int)resp.StatusCode}");
        return (await resp.Content.ReadFromJsonAsync<T>())!;
    }
    async Task<(HttpStatusCode status, List<SessionResponse>? sessions, bool noStore)> Snapshot(string? token)
    {
        using var resp = await client.SendAsync(Req(HttpMethod.Get, "/api/v1/sessions/snapshot", token));
        if (resp.StatusCode != HttpStatusCode.OK) return (resp.StatusCode, null, false);
        var list = await resp.Content.ReadFromJsonAsync<SessionListResponse>();
        return (resp.StatusCode, list?.Sessions, resp.Headers.CacheControl?.NoStore == true);
    }

    var a = await Post<RegisterResponse>("/api/v1/register", null, new RegisterRequest(invite));
    var b = await Post<RegisterResponse>("/api/v1/register", null, new RegisterRequest(invite));
    var c = await Post<RegisterResponse>("/api/v1/register", null, new RegisterRequest(invite));

    // Unauthenticated
    Check((await Snapshot(null)).status == HttpStatusCode.Unauthorized, "no token -> 401");
    Check((await Snapshot(Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)))).status == HttpStatusCode.Unauthorized, "unknown token -> 401");

    var empty = await Snapshot(a.BearerToken);
    Check(empty.status == HttpStatusCode.OK && empty.sessions is { Count: 0 } && empty.noStore, "no sessions -> empty list, no-store");

    // Pending
    var s1 = await Post<SessionResponse>("/api/v1/sessions/request", a.BearerToken, new SessionRequest(b.DeviceId, b.TemporaryPassword));
    var sa = await Snapshot(a.BearerToken);
    var sb = await Snapshot(b.BearerToken);
    var sc = await Snapshot(c.BearerToken);
    Check(sa.sessions is [{ Status: SessionStatus.Pending }] && sa.sessions[0].SessionId == s1.SessionId &&
          sa.sessions[0].InitiatorDeviceId == a.DeviceId && sa.sessions[0].TargetDeviceId == b.DeviceId, "initiator sees Pending");
    Check(sb.sessions is [{ Status: SessionStatus.Pending }] && sb.sessions[0].SessionId == s1.SessionId, "target sees Pending");
    Check(sc.status == HttpStatusCode.OK && sc.sessions is { Count: 0 }, "third party sees 0 (Pending)");

    // Approved
    await Post<SessionResponse>("/api/v1/sessions/decision", b.BearerToken, new DecisionRequest(s1.SessionId, true));
    sa = await Snapshot(a.BearerToken);
    sb = await Snapshot(b.BearerToken);
    Check(sa.sessions is [{ Status: SessionStatus.Approved }] && sb.sessions is [{ Status: SessionStatus.Approved }], "participants see Approved");

    // Connected
    await Post<SessionResponse>("/api/v1/sessions/connect", a.BearerToken, new ConnectRequest(s1.SessionId));
    sa = await Snapshot(a.BearerToken);
    sb = await Snapshot(b.BearerToken);
    sc = await Snapshot(c.BearerToken);
    Check(sa.sessions is [{ Status: SessionStatus.Connected }] && sb.sessions is [{ Status: SessionStatus.Connected }], "participants see Connected");
    Check(sc.sessions is { Count: 0 }, "third party sees 0 (Connected)");

    // Second session C -> B (B password was invalidated on Connect; rotate for a new one), then rejected.
    clock.Advance(TimeSpan.FromSeconds(1));
    var bPw = await Post<PasswordResponse>("/api/v1/devices/password/rotate", b.BearerToken, new { });
    var s2 = await Post<SessionResponse>("/api/v1/sessions/request", c.BearerToken, new SessionRequest(b.DeviceId, bPw.TemporaryPassword));
    await Post<SessionResponse>("/api/v1/sessions/decision", b.BearerToken, new DecisionRequest(s2.SessionId, false));
    sb = await Snapshot(b.BearerToken);
    sa = await Snapshot(a.BearerToken);
    sc = await Snapshot(c.BearerToken);
    Check(sb.sessions is [{ Status: SessionStatus.Connected }, { Status: SessionStatus.Rejected }] &&
          sb.sessions[0].SessionId == s1.SessionId && sb.sessions[1].SessionId == s2.SessionId, "target sees both, terminal included, ordered by CreatedAt");
    Check(sa.sessions is [{ Status: SessionStatus.Connected }] && sa.sessions[0].SessionId == s1.SessionId, "A does not see C->B session");
    Check(sc.sessions is [{ Status: SessionStatus.Rejected }] && sc.sessions[0].SessionId == s2.SessionId, "C sees only its own Rejected session");

    // Repeated reads must not renew Connected TTL (no media activity bump).
    clock.Advance(TimeSpan.FromSeconds(30));
    for (int i = 0; i < 3; i++) await Snapshot(a.BearerToken);
    sb = await Snapshot(b.BearerToken);
    Check(sb.sessions is [{ Status: SessionStatus.Connected }, ..], "still Connected before TTL");
    clock.Advance(TimeSpan.FromSeconds(30));
    sa = await Snapshot(a.BearerToken);
    sb = await Snapshot(b.BearerToken);
    Check(sa.sessions is [{ Status: SessionStatus.Expired }] && sa.sessions[0].SessionId == s1.SessionId, "Connected expires on read at TTL (reads do not renew)");
    Check(sb.sessions is [{ Status: SessionStatus.Expired }, { Status: SessionStatus.Rejected }], "target sees Expired + Rejected");

    // Pending expiry observed on read.
    var cPw = await Post<PasswordResponse>("/api/v1/devices/password/rotate", c.BearerToken, new { });
    var s3 = await Post<SessionResponse>("/api/v1/sessions/request", a.BearerToken, new SessionRequest(c.DeviceId, cPw.TemporaryPassword));
    clock.Advance(TimeSpan.FromSeconds(59));
    sc = await Snapshot(c.BearerToken);
    Check(sc.sessions is { Count: 2 } && sc.sessions[1].SessionId == s3.SessionId && sc.sessions[1].Status == SessionStatus.Pending, "Pending before TTL");
    clock.Advance(TimeSpan.FromSeconds(1));
    sc = await Snapshot(c.BearerToken);
    Check(sc.sessions is { Count: 2 } && sc.sessions[1].Status == SessionStatus.Expired, "Pending expires on read at TTL");

    // Compatibility: /pending still answers with the legacy shape.
    using (var pend = await client.SendAsync(Req(HttpMethod.Get, "/api/v1/sessions/pending", b.BearerToken)))
        Check(pend.StatusCode == HttpStatusCode.OK && (await pend.Content.ReadFromJsonAsync<SessionListResponse>())?.Sessions is { Count: 0 }, "/pending compatibility");

    const string rooms="/api/v2/rooms/";
    const string roomPassword="test-room-2026";
    object Entry(string nick,bool create=false,string password=roomPassword,string? expectedId=null) =>
        new {name="우리집",nickname=nick,password,create,expectedId};
    async Task<int> Code(string path,string? token,object body){
        using var response=await client.SendAsync(Req(HttpMethod.Post,path,token,body));
        return (int)response.StatusCode;
    }
    Check(await Code(rooms+"enter",null,Entry("가",true))==401,"room requires enrolled device");
    var created=await Post<System.Text.Json.JsonElement>(rooms+"enter",a.BearerToken,Entry("사무실",true));
    string roomId=created.GetProperty("roomId").GetString()!;
    Check(created.GetProperty("peers").GetArrayLength()==1&&!created.ToString().Contains(roomPassword),"only self, no room password");
    Check(await Code(rooms+"enter",b.BearerToken,Entry("노트북",false,"wrong-000"))==403,"wrong room password");
    Check(await Code(rooms+"enter",b.BearerToken,Entry("사무실"))==409,"nickname collision");
    Check(await Code(rooms+"enter",b.BearerToken,Entry("노트북",false,roomPassword,new string('B',32)))==403,"reject stale room identity");
    Check(await Code(rooms+"enter",b.BearerToken,Entry("노트북"))==200,"room joined");
    var roster=await Post<System.Text.Json.JsonElement>(rooms+"pulse",a.BearerToken,new{roomId});
    Check(roster.GetProperty("peers").GetArrayLength()==2,"roster heartbeat");
    Check(await Code(rooms+"pulse",c.BearerToken,new{roomId})==403,"outsider cannot enumerate");
    var view=new{roomId,target=b.DeviceId,mode="view"};
    Check(await Code(rooms+"request",c.BearerToken,view)==403,"outsider cannot connect");
    var other=await Post<System.Text.Json.JsonElement>(rooms+"enter",c.BearerToken,new{name="다른방",nickname="타인",password=roomPassword,create=true});
    Check(await Code(rooms+"request",c.BearerToken,view)==403,"different room cannot use another ticket");
    Check(await Code(rooms+"request",c.BearerToken,new{roomId=other.GetProperty("roomId").GetString(),target=b.DeviceId,mode="control"})==403,"no cross-room control");
    Check(await Code("/api/v1/sessions/request",a.BearerToken,new SessionRequest(b.DeviceId))==403,"no legacy room bypass");
    var request=await Post<SessionResponse>(rooms+"request",a.BearerToken,view);
    Check(request.RoomMode=="view"&&!request.AutoApprovalEligible&&request.Status=="Pending","room password never authorizes control");
    string roomSession=request.SessionId;
    Check(await Code("/api/v1/sessions/decision",b.BearerToken,new DecisionRequest(roomSession,true))==200,"manual approval");
    Check(await Code("/api/v1/sessions/connect",a.BearerToken,new ConnectRequest(roomSession))==200,"connect approved view");
    string route="/api/v1/sessions/"+roomSession;
    Check(await Code(route+"/sharing",b.BearerToken,new{enabled=true})==403,"no legacy screen fallback");
    Check(await Code(route+"/sharing",b.BearerToken,new{enabled=true,statefulInputVersion=1,mediaOptimizationVersion=1,captureLeaseVersion=1})==200,"strict screen enabled");
    string configure="/api/v2/sessions/"+roomSession+"/opaque/configure";
    Check(await Code(configure,b.BearerToken,new{permissionBits=3,permissionRevision=1,geometryVersion=1})==403,"view cannot grant control");
    Check(await Code(configure,b.BearerToken,new{permissionBits=1,permissionRevision=1,geometryVersion=1})==200,"view-only descriptor");
    Check(await Code(route+"/input",a.BearerToken,new{})==403,"no legacy input");
    Check(await Code(rooms+"leave",b.BearerToken,new{roomId})==200,"leave");
    Check((await Snapshot(a.BearerToken)).sessions!.Any(x=>x.SessionId==roomSession&&x.Status=="Revoked"),"leave revokes connected session");
    Check(await Code(rooms+"enter",b.BearerToken,Entry("노트북"))==200,"rejoin");
    var control=await Post<SessionResponse>(rooms+"request",a.BearerToken,new{roomId,target=b.DeviceId,mode="control"});
    Check(control.RoomMode=="control"&&control.Status=="Pending","control requires fresh approval");
    clock.Advance(TimeSpan.FromSeconds(46));
    Check(await Code(rooms+"pulse",a.BearerToken,new{roomId})==403,"heartbeat cannot revive expired room");
    Check((await Snapshot(b.BearerToken)).sessions!.Any(x=>x.SessionId==control.SessionId&&x.Status=="Revoked"),"timeout revokes pending session");

    // No enrollment or invitation; room bearer never grants a device API.
    var host=await Post<System.Text.Json.JsonElement>(rooms+"guest",null,Entry("PC-111111",true));
    string guestRoom=host.GetProperty("roomId").GetString()!, hostToken=host.GetProperty("bearerToken").GetString()!;
    Check(await Code(rooms+"guest",null,Entry("PC-222222",false,"incorrect"))==403,"guest password rejected");
    var visitor=await Post<System.Text.Json.JsonElement>(rooms+"guest",null,Entry("PC-222222"));
    string visitorToken=visitor.GetProperty("bearerToken").GetString()!;
    Check(visitor.GetProperty("peers").GetArrayLength()==2&&!visitor.ToString().Contains(hostToken),"guest roster isolated");
    Check(await Code("/api/v1/sessions/request",visitorToken,new SessionRequest(a.DeviceId))==401,"guest cannot request legacy session");
    Check(await Code(rooms+"enter",visitorToken,Entry("PC-222222"))==401,"guest not enrolled");
    var pending=await Post<SessionResponse>(rooms+"request",visitorToken,new{roomId=guestRoom,target=host.GetProperty("deviceId").GetString(),mode="control"});
    Check(pending.Status=="Pending"&&!pending.AutoApprovalEligible,"guest approval required");
    Check(await Code("/api/v1/sessions/decision",hostToken,new DecisionRequest(pending.SessionId,true))==200,"guest manual approval");
    Check(await Code("/api/v1/sessions/connect",visitorToken,new ConnectRequest(pending.SessionId))==200,"guest connect");
    Check(await Code(rooms+"leave",visitorToken,new{roomId=guestRoom})==200,"guest leave");
    Check((await Snapshot(visitorToken)).status==HttpStatusCode.Unauthorized,"guest bearer invalid after leave");
    Check((await Snapshot(hostToken)).sessions!.Any(x=>x.SessionId==pending.SessionId&&x.Status=="Revoked"),"guest leave ends session");
    clock.Advance(TimeSpan.FromSeconds(46));
    Check((await Snapshot(hostToken)).status==HttpStatusCode.Unauthorized,"guest expires");
    // Per-device rate guard: 60 ops per 60 s window, then 429 (clock frozen).
    clock.Advance(TimeSpan.FromSeconds(120));
    int okCount = 0;
    HttpStatusCode last = HttpStatusCode.OK;
    for (int i = 0; i < 61; i++)
    {
        last = (await Snapshot(c.BearerToken)).status;
        if (last == HttpStatusCode.OK) okCount++; else break;
    }
    Check(okCount == 60 && last == (HttpStatusCode)429, "rate guard -> 429 after 60 reads");
    Check((await Snapshot(a.BearerToken)).status == HttpStatusCode.OK, "rate guard is per-device");
}
finally
{
    await app.StopAsync();
    await app.DisposeAsync();
}

Console.WriteLine(failures == 0 ? "SessionSnapshotSmoke: all checks passed" : $"SessionSnapshotSmoke: {failures} failure(s)");
return failures == 0 ? 0 : 1;
