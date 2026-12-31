using System.Collections.Concurrent;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Numerics;
using System.Security.Cryptography;
using System.Text;
namespace LintCondition;

// Online play, up to four players. The host's game is the server: it runs the one true world and streams it to everyone
// else, who send back only their controls. Everything after the handshake is encrypted and authenticated.
//
// The link: each side makes a fresh P-256 key pair (ECDH), so every session has its own keys and a recording of one is no
// use later. The shared secret is mixed with a key stretched from the room name and password (PBKDF2-SHA256, salted by
// the host), and both sides prove they got the same result before anything else is sent. Someone without the room name
// and password can't join, and can't read or tamper with the traffic: every message is AES-256-GCM sealed with a counter
// nonce, so altered, replayed or reordered messages are rejected and the connection dropped.

/// <summary>Messages, by their first byte.</summary>
public enum Msg : byte { Lobby = 1, Start = 2, Snap = 3, Refuse = 4, Closed = 5, Input = 10, Bye = 11, Kit = 12 }

/// <summary>An encrypted, authenticated connection, once the handshake is done. Reading and writing each run on their own
/// thread; the game picks up messages from <see cref="Inbox"/> and posts with <see cref="Send"/>.</summary>
public sealed class SecureLink : IDisposable
{
    public const int Port = 27015, MaxFrame = 1 << 20, Iterations = 150_000;
    static readonly byte[] Magic = "LINT"u8.ToArray(); const byte Version = 2;

    readonly TcpClient tcp; readonly NetworkStream ns; readonly AesGcm tx, rx; ulong txN, rxN;
    readonly BlockingCollection<byte[]> outbox = new();
    public readonly ConcurrentQueue<byte[]> Inbox = new();
    public volatile bool Closed; public volatile string Why = "";
    public string Remote { get; }
    /// <summary>For the self-test: bytes that actually crossed the wire (encrypted), and a hook to corrupt the next frame.</summary>
    public long WireBytes; public volatile bool TamperNext;

    SecureLink(TcpClient t, byte[] sendKey, byte[] recvKey)
    {
        tcp = t; ns = t.GetStream(); tx = new AesGcm(sendKey, 16); rx = new AesGcm(recvKey, 16);
        Remote = t.Client.RemoteEndPoint?.ToString() ?? "?"; tcp.ReceiveTimeout = 0; tcp.SendTimeout = 15000;
        new Thread(ReadLoop) { IsBackground = true, Name = "net-read" }.Start();
        new Thread(WriteLoop) { IsBackground = true, Name = "net-write" }.Start();
    }

    public void Send(byte[] msg) { if (!Closed) try { outbox.Add(msg); } catch (InvalidOperationException) { } }
    public void Close(string why = "") { if (Closed) return; if (why != "" && Why == "") Why = why; Closed = true; outbox.CompleteAdding(); try { tcp.Close(); } catch { } }
    public void Dispose() => Close();

    static byte[] Nonce(ulong n) { var b = new byte[12]; for (int i = 0; i < 8; i++) b[4 + i] = (byte)(n >> (56 - 8 * i)); return b; }
    void WriteLoop()
    {
        try
        {
            foreach (var m in outbox.GetConsumingEnumerable())
            {
                var frame = new byte[m.Length + 16];
                tx.Encrypt(Nonce(txN++), m, frame.AsSpan(0, m.Length), frame.AsSpan(m.Length));
                if (TamperNext) { TamperNext = false; frame[0] ^= 0x40; }
                WriteFrame(ns, frame); Interlocked.Add(ref WireBytes, frame.Length + 4);
            }
        }
        catch (Exception e) { Close(e is IOException or SocketException or ObjectDisposedException ? "Connection lost" : e.Message); }
    }
    void ReadLoop()
    {
        try
        {
            while (!Closed)
            {
                var f = ReadFrame(ns); if (f.Length < 16) throw new CryptographicException();
                var m = new byte[f.Length - 16];
                rx.Decrypt(Nonce(rxN++), f.AsSpan(0, m.Length), f.AsSpan(m.Length), m); // throws if altered, replayed or out of order
                Inbox.Enqueue(m);
            }
        }
        catch (CryptographicException) { Close("A message failed its security check, so the connection was dropped"); }
        catch (Exception) { Close("Connection lost"); }
    }

    // ---- framing ---------------------------------------------------------------------------
    static void WriteFrame(Stream s, byte[] b)
    {
        var h = new byte[4]; h[0] = (byte)(b.Length >> 24); h[1] = (byte)(b.Length >> 16); h[2] = (byte)(b.Length >> 8); h[3] = (byte)b.Length;
        lock (s) { s.Write(h); s.Write(b); s.Flush(); }
    }
    static byte[] ReadFrame(Stream s)
    {
        var h = new byte[4]; s.ReadExactly(h); int n = h[0] << 24 | h[1] << 16 | h[2] << 8 | h[3];
        if (n < 0 || n > MaxFrame) throw new IOException("bad frame");
        var b = new byte[n]; s.ReadExactly(b); return b;
    }

    // ---- handshake -------------------------------------------------------------------------
    /// <summary>The key stretched from the room name and password. Room names ignore case and spaces at the ends.</summary>
    public static byte[] PasswordKey(string room, string password, byte[] salt)
    {
        var r = SHA256.HashData(Encoding.UTF8.GetBytes(room.Trim().ToLowerInvariant()));
        return Rfc2898DeriveBytes.Pbkdf2(Encoding.UTF8.GetBytes(password), salt.Concat(r).ToArray(), Iterations, HashAlgorithmName.SHA256, 32);
    }
    static byte[] H(byte[] key, string label, byte[]? more = null) => HMACSHA256.HashData(key, Encoding.ASCII.GetBytes(label).Concat(more ?? Array.Empty<byte>()).ToArray());
    static (byte[] master, byte[] transcript) Mix(ECDiffieHellman mine, byte[] theirPub, byte[] pwKey, byte[] cn, byte[] hn, byte[] salt, byte[] cpub, byte[] hpub)
    {
        using var other = ECDiffieHellman.Create(); other.ImportSubjectPublicKeyInfo(theirPub, out _);
        var z = mine.DeriveKeyFromHash(other.PublicKey, HashAlgorithmName.SHA256);
        var transcript = SHA256.HashData(new[] { Version }.Concat(cn).Concat(hn).Concat(salt).Concat(cpub).Concat(hpub).ToArray());
        return (HMACSHA256.HashData(pwKey, z.Concat(transcript).ToArray()), transcript);
    }

    /// <summary>Join a host. Throws with a message fit for the player if it doesn't work out.</summary>
    public static SecureLink Connect(string host, int port, string room, string password, int timeoutMs = 8000)
    {
        var t = new TcpClient { NoDelay = true, ReceiveTimeout = timeoutMs, SendTimeout = timeoutMs };
        try
        {
            if (!t.ConnectAsync(host, port).Wait(timeoutMs)) throw new IOException($"No answer from {host}:{port}");
            var s = t.GetStream();
            using var ec = ECDiffieHellman.Create(ECCurve.NamedCurves.nistP256);
            var cpub = ec.PublicKey.ExportSubjectPublicKeyInfo(); var cn = RandomNumberGenerator.GetBytes(32);
            WriteFrame(s, Magic.Append(Version).Concat(cn).Concat(cpub).ToArray());
            var hello = ReadFrame(s);
            if (hello.Length < 5 + 32 + 16 + 40 || !hello.AsSpan(0, 4).SequenceEqual(Magic)) throw new IOException("That isn't a Lint Condition game");
            if (hello[4] != Version) throw new IOException("The host is running a different version of the game");
            var hn = hello[5..37]; var salt = hello[37..53]; var hpub = hello[53..];
            var pw = PasswordKey(room, password, salt);
            var (master, tr) = Mix(ec, hpub, pw, cn, hn, salt, cpub, hpub);
            WriteFrame(s, H(master, "client ok", tr));
            var answer = ReadFrame(s);
            if (answer.Length == 0 || answer[0] != 1) throw new IOException(answer.Length > 1 ? Encoding.UTF8.GetString(answer, 1, answer.Length - 1) : "Refused");
            if (answer.Length != 33 || !CryptographicOperations.FixedTimeEquals(answer.AsSpan(1), H(master, "host ok", tr))) throw new IOException("The host couldn't prove it knows the password");
            return new SecureLink(t, H(master, "c2s"), H(master, "s2c"));
        }
        catch (AggregateException e) { t.Close(); throw new IOException($"Couldn't reach {host}:{port} ({e.InnerException?.Message})"); }
        catch (SocketException e) { t.Close(); throw new IOException($"Couldn't reach {host}:{port} ({e.Message})"); }
        catch (CryptographicException) { t.Close(); throw new IOException("The host sent a bad key"); }
        catch { t.Close(); throw; }
    }

    /// <summary>The host's side of the handshake. Returns null (and has told them why) if they got it wrong.</summary>
    public static SecureLink? Accept(TcpClient t, byte[] pwKey, byte[] salt)
    {
        t.NoDelay = true; t.ReceiveTimeout = 8000; t.SendTimeout = 8000; var s = t.GetStream();
        var hello = ReadFrame(s);
        if (hello.Length < 5 + 32 + 40 || !hello.AsSpan(0, 4).SequenceEqual(Magic)) { t.Close(); return null; }
        using var ec = ECDiffieHellman.Create(ECCurve.NamedCurves.nistP256);
        var hpub = ec.PublicKey.ExportSubjectPublicKeyInfo(); var hn = RandomNumberGenerator.GetBytes(32);
        WriteFrame(s, Magic.Append(Version).Concat(hn).Concat(salt).Concat(hpub).ToArray());
        if (hello[4] != Version) { t.Close(); return null; }
        var cn = hello[5..37]; var cpub = hello[37..];
        byte[] master, tr;
        try { (master, tr) = Mix(ec, cpub, pwKey, cn, hn, salt, cpub, hpub); } catch (CryptographicException) { t.Close(); return null; }
        var proof = ReadFrame(s);
        if (!CryptographicOperations.FixedTimeEquals(proof, H(master, "client ok", tr)))
        {
            Thread.Sleep(600); // slows down guessing
            try { WriteFrame(s, new byte[] { 0 }.Concat(Encoding.UTF8.GetBytes("Wrong room name or password")).ToArray()); } catch { }
            t.Close(); return null;
        }
        WriteFrame(s, new byte[] { 1 }.Concat(H(master, "host ok", tr)).ToArray());
        return new SecureLink(t, H(master, "s2c"), H(master, "c2s"));
    }
}

/// <summary>A hosted game: listens for players, checks their room name and password, and keeps the ones who got in.</summary>
public sealed class NetHost : IDisposable
{
    public sealed class Peer { public SecureLink Link = null!; public int Id; public Upgrades Kit = new(); public string Name = ""; }
    public readonly string Room; public readonly int Port;
    readonly TcpListener listener; readonly byte[] salt, pwKey; readonly List<Peer> peers = new(); readonly Dictionary<string, (int n, DateTime t)> fails = new();
    /// <summary>Taking new players (in the lobby). Once a night starts, newcomers are turned away.</summary>
    public volatile bool Open = true; volatile bool stopped;
    public const int MaxGuests = World.MaxPlayers - 1;
    public string LastRefused = "";

    public NetHost(string room, string password, int port = SecureLink.Port, bool loopbackOnly = false)
    {
        Room = room.Trim(); salt = RandomNumberGenerator.GetBytes(16); pwKey = SecureLink.PasswordKey(room, password, salt);
        if (loopbackOnly) listener = new TcpListener(IPAddress.Loopback, port); // the self-test: nothing outside this PC
        else { listener = new TcpListener(IPAddress.IPv6Any, port); listener.Server.DualMode = true; }
        listener.Start();
        Port = ((IPEndPoint)listener.LocalEndpoint).Port;
        new Thread(AcceptLoop) { IsBackground = true, Name = "net-accept" }.Start();
        if (loopbackOnly) Forwarding = ""; else new Thread(Forward) { IsBackground = true, Name = "net-upnp" }.Start();
    }

    public List<Peer> Peers { get { lock (peers) { peers.RemoveAll(p => p.Link.Closed && p.Id < 0); return peers.ToList(); } } }
    public int Count { get { lock (peers) return peers.Count(p => !p.Link.Closed); } }

    void AcceptLoop()
    {
        while (!stopped)
        {
            TcpClient t;
            try { t = listener.AcceptTcpClient(); } catch { if (stopped) return; continue; }
            new Thread(() => Greet(t)) { IsBackground = true, Name = "net-greet" }.Start();
        }
    }
    void Greet(TcpClient t)
    {
        string ip = (t.Client.RemoteEndPoint as IPEndPoint)?.Address.ToString() ?? "?";
        lock (fails) if (fails.TryGetValue(ip, out var f) && f.n >= 5 && DateTime.UtcNow - f.t < TimeSpan.FromMinutes(1)) { t.Close(); return; } // too many wrong guesses: wait a minute
        SecureLink? link;
        try { link = SecureLink.Accept(t, pwKey, salt); } catch { t.Close(); return; }
        if (link == null) { lock (fails) { var f = fails.GetValueOrDefault(ip); fails[ip] = (DateTime.UtcNow - f.t < TimeSpan.FromMinutes(1) ? f.n + 1 : 1, DateTime.UtcNow); } return; }
        lock (peers)
        {
            peers.RemoveAll(p => p.Link.Closed);
            string? no = !Open ? "That game has already started" : peers.Count >= MaxGuests ? "That game is full (4 players)" : null;
            if (no != null) { LastRefused = no; link.Send(Net.Refuse(no)); Thread.Sleep(200); link.Close(no); return; }
            peers.Add(new Peer { Link = link, Id = -1 });
        }
    }

    public void Broadcast(byte[] msg) { foreach (var p in Peers) p.Link.Send(msg); }
    public void Dispose()
    {
        stopped = true; try { listener.Stop(); } catch { }
        foreach (var p in Peers) { p.Link.Send(Net.Closed("The host closed the game")); }
        Thread.Sleep(100); foreach (var p in Peers) p.Link.Close();
        Unforward(); // tidy up a forwarding this game made (one set up by hand stays)
    }

    /// <summary>This computer's addresses, for friends on the same network: the home network first (behind a router, so a
    /// 192.168.x.x, 10.x.x.x or 172.16-31.x.x address with a gateway), then anything else such as a VPN.</summary>
    public static List<string> LocalAddresses()
    {
        var list = new List<(string ip, int rank)>();
        try
        {
            foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (ni.OperationalStatus != OperationalStatus.Up || ni.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel) continue;
                var props = ni.GetIPProperties(); bool gateway = props.GatewayAddresses.Any(g => g.Address.AddressFamily == AddressFamily.InterNetwork && !g.Address.Equals(IPAddress.Any));
                foreach (var a in props.UnicastAddresses)
                    if (a.Address.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(a.Address))
                        list.Add((a.Address.ToString(), (Home(a.Address) ? 0 : 2) + (gateway ? 0 : 1)));
            }
        }
        catch { }
        return list.OrderBy(x => x.rank).Select(x => x.ip).Distinct().ToList();
    }
    /// <summary>A private home-network address (what routers hand out), as opposed to a VPN's or a public one.</summary>
    public static bool Home(IPAddress a) { var b = a.GetAddressBytes(); return b[0] == 10 || (b[0] == 172 && b[1] >= 16 && b[1] < 32) || (b[0] == 192 && b[1] == 168); }

    // ---- automatic port forwarding --------------------------------------------------------
    /// <summary>The address friends on the internet use: the router's public one, once it has agreed to forward the port.</summary>
    public volatile string? PublicAddress;
    /// <summary>How the automatic port forwarding went, for the lobby.</summary>
    public volatile string Forwarding = "Asking your router to forward the port...";
    bool mapped;
    /// <summary>Ask the router (UPnP) to forward the port to this computer, so friends can join over the internet without
    /// anyone changing router settings by hand. Runs in the background; many routers allow it, some have it switched off.</summary>
    void Forward()
    {
        var home = LocalAddresses().FirstOrDefault(ip => IPAddress.TryParse(ip, out var a) && Home(a));
        if (home == null) { Forwarding = "No home network found, so the port can't be forwarded automatically"; return; }
        try
        {
            var kind = Type.GetTypeFromProgID("HNetCfg.NATUPnP"); if (kind == null) { Forwarding = "Automatic port forwarding isn't available on this PC"; return; }
            dynamic nat = Activator.CreateInstance(kind)!; dynamic? maps = null;
            for (int i = 0; i < 4 && maps == null && !stopped; i++) { maps = nat.StaticPortMappingCollection; if (maps == null) Thread.Sleep(1500); }
            if (stopped) return;
            if (maps == null) { Forwarding = "Your router didn't answer (UPnP may be off). Forward the port by hand for internet play"; return; }
            bool existed = false; try { existed = maps.Item(Port, "TCP") != null; } catch { }
            dynamic m = maps.Add(Port, "TCP", Port, home, true, "Lint Condition");
            mapped = !existed; string? pub = null; try { pub = (string)m.ExternalIPAddress; } catch { }
            if (!string.IsNullOrWhiteSpace(pub) && IPAddress.TryParse(pub, out var pa) && !Home(pa) && !(pa.GetAddressBytes()[0] == 100 && (pa.GetAddressBytes()[1] & 0xC0) == 64))
            { PublicAddress = pub; Forwarding = $"Your router is forwarding port {Port} to this PC"; }
            else Forwarding = $"Your router forwarded port {Port}, but it has no public address of its own (your provider may share one), so internet play may not work";
        }
        catch (Exception e) { Forwarding = $"Your router refused to forward port {Port} ({e.Message.Split('\n')[0].Trim()}). Forward it by hand for internet play"; }
    }
    void Unforward()
    {
        if (!mapped) return;
        try { var kind = Type.GetTypeFromProgID("HNetCfg.NATUPnP"); if (kind == null) return; dynamic nat = Activator.CreateInstance(kind)!; dynamic? maps = nat.StaticPortMappingCollection; maps?.Remove(Port, "TCP"); } catch { }
    }
}

/// <summary>Packing and unpacking messages, and mirroring the world: the host sends what changed since last time (TCP keeps
/// everything in order, so each side always agrees on the last state), and the client copies it into its own copy of the
/// world, built from the same seed so the house, loot and enemies all start out identical.</summary>
public static class Net
{
    /// <summary>A shareable join link (the password is never part of it): lint://address:port/room</summary>
    public static string Link(string address, int port, string room) => $"lint://{(address.Contains(':') ? $"[{address}]" : address)}:{port}/{Uri.EscapeDataString(room)}";
    public static bool ParseLink(string s, out string address, out int port, out string room)
    {
        address = ""; room = ""; port = SecureLink.Port; s = s.Trim();
        if (!s.StartsWith("lint://", StringComparison.OrdinalIgnoreCase)) return false;
        var rest = s[7..]; int slash = rest.IndexOf('/'); var hp = slash < 0 ? rest : rest[..slash]; room = slash < 0 ? "" : Uri.UnescapeDataString(rest[(slash + 1)..]);
        return SplitHost(hp, out address, out port);
    }
    /// <summary>"host", "host:port", "[v6]:port" or a bare IPv6 address.</summary>
    public static bool SplitHost(string hp, out string address, out int port)
    {
        port = SecureLink.Port; hp = hp.Trim(); address = hp;
        if (hp.StartsWith('[')) { int e = hp.IndexOf(']'); if (e < 0) return false; address = hp[1..e]; if (e + 1 < hp.Length && hp[e + 1] == ':' && !int.TryParse(hp[(e + 2)..], out port)) return false; }
        else if (hp.Count(c => c == ':') == 1) { int c = hp.IndexOf(':'); address = hp[..c]; if (!int.TryParse(hp[(c + 1)..], out port)) return false; }
        return address.Length > 0 && port is > 0 and < 65536;
    }

    static byte[] Pack(Msg m, Action<BinaryWriter> body) { var ms = new MemoryStream(); var w = new BinaryWriter(ms); w.Write((byte)m); body(w); w.Flush(); return ms.ToArray(); }
    public static byte[] Refuse(string why) => Pack(Msg.Refuse, w => w.Write(why));
    public static byte[] Closed(string why) => Pack(Msg.Closed, w => w.Write(why));
    public static byte[] Bye() => Pack(Msg.Bye, _ => { });
    public static byte[] Lobby(int players, int you) => Pack(Msg.Lobby, w => { w.Write((byte)players); w.Write((byte)you); });
    /// <summary>A night to start. <see cref="Print"/> is a fingerprint of the house and loot it builds, so a guest on a different
    /// version of the game finds out straight away instead of playing in a different house.</summary>
    public record struct StartInfo(int Seed, int Night, int Players, Site Site, int You, int[] Up, ulong Print = 0, string[]? Names = null);
    public const int NameMax = 16;
    /// <summary>A player name made safe to show: printable characters only, trimmed, at most <see cref="NameMax"/> long.</summary>
    public static string CleanName(string? s)
    {
        var t = new string((s ?? "").Where(ch => ch >= 32 && ch < 127).ToArray()).Trim();
        return t.Length > NameMax ? t[..NameMax].TrimEnd() : t;
    }
    public static ulong Fingerprint(World w)
    {
        ulong h = 1469598103934665603;
        void Mix(float f) { h = (h ^ (uint)BitConverter.SingleToInt32Bits(f)) * 1099511628211; }
        void MixS(string s) { foreach (var ch in s) h = (h ^ ch) * 1099511628211; }
        Mix(w.Level.Solids.Count); Mix(w.Level.Spots.Count); Mix(w.Quota); Mix(w.Total); MixS(w.Wanted.Name);
        foreach (var s in w.Level.Solids) { Mix(s.B.Min.X); Mix(s.B.Min.Z); Mix(s.B.Max.Y); }
        foreach (var l in w.Loots) { MixS(l.Def.Name); Mix(l.Home.X); Mix(l.Home.Y); Mix(l.Home.Z); }
        Mix(w.Vacuums.Count); Mix(w.Dusters.Count); Mix(w.Humans.Count); Mix(w.Cats.Count);
        Mix(w.Lives); foreach (var p in w.Players) { Mix(p.Capacity); Mix(p.SpeedMul); Mix(p.Quiet); Mix(p.ClingTime); } // everyone's upgrades
        return h;
    }
    /// <summary>Up holds every player's upgrade levels, five per player in player order: each bunny has its own.</summary>
    public static byte[] Start(StartInfo s) => Pack(Msg.Start, w => { w.Write(s.Seed); w.Write(s.Night); w.Write((byte)s.Players); w.Write((byte)s.Site); w.Write((byte)s.You); w.Write((byte)s.Up.Length); foreach (var u in s.Up) w.Write((byte)u); w.Write(s.Print);
        var names = s.Names ?? Array.Empty<string>(); w.Write((byte)names.Length); foreach (var n in names) w.Write(CleanName(n)); });
    public static StartInfo ReadStart(BinaryReader r)
    {
        var s = new StartInfo(r.ReadInt32(), r.ReadInt32(), r.ReadByte(), (Site)Math.Min(r.ReadByte(), (byte)Site.Workshop), r.ReadByte(), Array.Empty<int>());
        var up = new int[r.ReadByte()]; for (int i = 0; i < up.Length; i++) up[i] = r.ReadByte();
        s = s with { Up = up, Print = r.ReadUInt64() };
        var names = new string[r.ReadByte()]; for (int i = 0; i < names.Length; i++) names[i] = CleanName(r.ReadString());
        return s with { Names = names };
    }
    /// <summary>A guest's upgrade levels and name, sent to the host whenever they change, so the guest's bunny gets what they
    /// bought and the others see who it is.</summary>
    public static byte[] Kit(int[] levels, string name = "") => Pack(Msg.Kit, w => { foreach (var l in levels.Take(5)) w.Write((byte)l); w.Write(CleanName(name)); });
    /// <summary>Split a Start message's levels into one set of upgrades per player.</summary>
    public static List<Upgrades> Kits(int[] up, int players) => Enumerable.Range(0, players).Select(i => Upgrades.From(up.Skip(i * 5).Take(5))).ToList();

    public static byte[] Input(PlayerInput i) => Pack(Msg.Input, w =>
    {
        V2(w, i.Move); V3(w, i.Aim);
        w.Write((byte)((i.Jump ? 1 : 0) | (i.JumpPressed ? 2 : 0) | (i.Sprint ? 4 : 0) | (i.Creep ? 8 : 0) | (i.GrabPressed ? 16 : 0) | (i.GrabHeld ? 32 : 0) | (i.TossPressed ? 64 : 0)));
    });
    public static PlayerInput ReadInput(BinaryReader r)
    {
        var i = new PlayerInput { Move = RV2(r), Aim = RV3(r) }; int b = r.ReadByte();
        i.Jump = (b & 1) != 0; i.JumpPressed = (b & 2) != 0; i.Sprint = (b & 4) != 0; i.Creep = (b & 8) != 0; i.GrabPressed = (b & 16) != 0; i.GrabHeld = (b & 32) != 0; i.TossPressed = (b & 64) != 0;
        if (!float.IsFinite(i.Move.X) || !float.IsFinite(i.Move.Y) || i.Move.LengthSquared() > 1.01f) i.Move = i.Move.LengthSquared() > 0 && float.IsFinite(i.Move.X) && float.IsFinite(i.Move.Y) ? Vector2.Normalize(i.Move) : default;
        if (!float.IsFinite(i.Aim.X) || !float.IsFinite(i.Aim.Y) || !float.IsFinite(i.Aim.Z)) i.Aim = default;
        return i;
    }

    static void V2(BinaryWriter w, Vector2 v) { w.Write(v.X); w.Write(v.Y); }
    static void V3(BinaryWriter w, Vector3 v) { w.Write(v.X); w.Write(v.Y); w.Write(v.Z); }
    static Vector2 RV2(BinaryReader r) => new(r.ReadSingle(), r.ReadSingle());
    static Vector3 RV3(BinaryReader r) => new(r.ReadSingle(), r.ReadSingle(), r.ReadSingle());

    // ---- world snapshots ------------------------------------------------------------------
    /// <summary>What was last sent, per entity, so only changes go out.</summary>
    public sealed class Baseline { public byte[]? World; public readonly List<byte[]>[] Lists = Enumerable.Range(0, 6).Select(_ => new List<byte[]>()).ToArray(); }

    static int Ix<T>(List<T> l, T? x) where T : class => x == null ? -1 : l.IndexOf(x);
    static T? At<T>(List<T> l, int i) where T : class => i >= 0 && i < l.Count ? l[i] : null;

    static void WorldState(BinaryWriter w, World x) { w.Write(x.Time); w.Write(x.Banked); w.Write(x.Lives); w.Write(x.Won); w.Write(x.Lost); w.Write(x.VentFound); w.Write(x.EndText); w.Write(x.LeaveHold); }
    static void ReadWorld(BinaryReader r, World x) { x.Time = r.ReadSingle(); x.Banked = r.ReadInt32(); x.Lives = r.ReadInt32(); x.Won = r.ReadBoolean(); x.Lost = r.ReadBoolean(); x.VentFound = r.ReadBoolean(); x.EndText = r.ReadString(); x.LeaveHold = r.ReadSingle(); }

    static void PlayerState(BinaryWriter w, World x, Player p)
    {
        V3(w, p.Pos); V3(w, p.Vel); w.Write(p.Facing); w.Write(p.Squash); w.Write(p.Bob); w.Write(p.Static); w.Write(p.Stamina); w.Write(p.Captured); w.Write(p.Shaken);
        w.Write((ushort)((p.Winded ? 1 : 0) | (p.Sprinting ? 2 : 0) | (p.Grounded ? 4 : 0) | (p.Climbing ? 8 : 0) | (p.Creeping ? 16 : 0) | (p.Out ? 32 : 0) | (p.Inside ? 64 : 0) | (p.Tucked ? 128 : 0)));
        w.Write(p.CaughtBy); w.Write((short)Ix(x.Loots, p.Target)); w.Write((sbyte)Ix(x.Vacuums, p.Riding));
        w.Write((byte)p.Held.Count); foreach (var l in p.Held) w.Write((short)x.Loots.IndexOf(l));
    }
    static void ReadPlayer(BinaryReader r, World x, Player p)
    {
        p.Pos = RV3(r); p.Vel = RV3(r); p.Facing = r.ReadSingle(); p.Squash = r.ReadSingle(); p.Bob = r.ReadSingle(); p.Static = r.ReadSingle(); p.Stamina = r.ReadSingle(); p.Captured = r.ReadSingle(); p.Shaken = r.ReadSingle();
        int b = r.ReadUInt16(); p.Winded = (b & 1) != 0; p.Sprinting = (b & 2) != 0; p.Grounded = (b & 4) != 0; p.Climbing = (b & 8) != 0; p.Creeping = (b & 16) != 0; p.Out = (b & 32) != 0; p.Inside = (b & 64) != 0; p.Tucked = (b & 128) != 0;
        p.CaughtBy = r.ReadString(); p.Target = At(x.Loots, r.ReadInt16()); p.Riding = At(x.Vacuums, r.ReadSByte());
        p.Held.Clear(); int n = r.ReadByte(); for (int i = 0; i < n; i++) if (At(x.Loots, r.ReadInt16()) is Loot l) p.Held.Add(l);
    }
    static void LootState(BinaryWriter w, World x, Loot l)
    {
        V3(w, l.Pos); V3(w, l.Vel); w.Write(l.Spin); w.Write((byte)((l.Resting ? 1 : 0) | (l.Chipped ? 2 : 0) | (l.Gone ? 4 : 0)));
        w.Write((sbyte)Ix(x.Players, l.Holder)); w.Write((sbyte)Ix(x.Humans, l.Carrier)); w.Write((sbyte)Ix(x.Vacuums, l.Swallowed));
    }
    static void ReadLoot(BinaryReader r, World x, Loot l)
    {
        l.Pos = RV3(r); l.Vel = RV3(r); l.Spin = r.ReadSingle(); int b = r.ReadByte(); l.Resting = (b & 1) != 0; l.Chipped = (b & 2) != 0; l.Gone = (b & 4) != 0;
        l.Holder = At(x.Players, r.ReadSByte()); l.Carrier = At(x.Humans, r.ReadSByte()); l.Swallowed = At(x.Vacuums, r.ReadSByte());
    }
    static void VacuumState(BinaryWriter w, World x, Vacuum v) { w.Write((byte)v.State); V3(w, v.Pos); V3(w, v.Delta); w.Write(v.Yaw); w.Write(v.Stun); w.Write(v.Alert); w.Write(v.Spin); w.Write(v.Sucking); w.Write((short)Ix(x.Loots, v.Jammed)); }
    static void ReadVacuum(BinaryReader r, World x, Vacuum v) { v.State = (Vacuum.Mode)r.ReadByte(); v.Pos = RV3(r); v.Delta = RV3(r); v.Yaw = r.ReadSingle(); v.Stun = r.ReadSingle(); v.Alert = r.ReadSingle(); v.Spin = r.ReadSingle(); v.Sucking = r.ReadBoolean(); v.Jammed = At(x.Loots, r.ReadInt16()); }
    static void DusterState(BinaryWriter w, World x, Duster d) { V3(w, d.Pos); w.Write(d.Yaw); w.Write(d.Alert); w.Write(d.Swoop); }
    static void ReadDuster(BinaryReader r, World x, Duster d) { d.Pos = RV3(r); d.Yaw = r.ReadSingle(); d.Alert = r.ReadSingle(); d.Swoop = r.ReadSingle(); }
    static void HumanState(BinaryWriter w, World x, Human h)
    {
        w.Write((byte)h.State); V3(w, h.Pos); foreach (var f in new[] { h.Yaw, h.Alert, h.Swing, h.Bend, h.Reaching, h.ReachHigh, h.Speed, h.Gait, h.Phase, h.Turn, h.Busy, h.Follow }) w.Write(f);
        w.Write((short)Ix(x.Loots, h.Carrying)); w.Write((short)h.Suspicion);
    }
    static void ReadHuman(BinaryReader r, World x, Human h)
    {
        h.State = (Human.Mode)r.ReadByte(); h.Pos = RV3(r);
        h.Yaw = r.ReadSingle(); h.Alert = r.ReadSingle(); h.Swing = r.ReadSingle(); h.Bend = r.ReadSingle(); h.Reaching = r.ReadSingle(); h.ReachHigh = r.ReadSingle();
        h.Speed = r.ReadSingle(); h.Gait = r.ReadSingle(); h.Phase = r.ReadSingle(); h.Turn = r.ReadSingle(); h.Busy = r.ReadSingle(); h.Follow = r.ReadSingle();
        h.Carrying = At(x.Loots, r.ReadInt16()); h.Mirrored = r.ReadInt16();
    }
    static void CatState(BinaryWriter w, World x, Cat c)
    {
        w.Write((byte)c.State); V3(w, c.Pos); foreach (var f in new[] { c.Yaw, c.Alert, c.Speed, c.Gait, c.Phase, c.Turn, c.Ground, c.Leap, c.LeapDur, c.Hop, c.Crouch, c.Base }) w.Write(f); w.Write(c.Striking);
    }
    static void ReadCat(BinaryReader r, World x, Cat c)
    {
        c.State = (Cat.Mode)r.ReadByte(); c.Pos = RV3(r);
        c.Yaw = r.ReadSingle(); c.Alert = r.ReadSingle(); c.Speed = r.ReadSingle(); c.Gait = r.ReadSingle(); c.Phase = r.ReadSingle(); c.Turn = r.ReadSingle();
        c.Ground = r.ReadSingle(); c.Leap = r.ReadSingle(); c.LeapDur = r.ReadSingle(); c.Hop = r.ReadSingle(); c.Crouch = r.ReadSingle(); c.Base = r.ReadSingle(); c.Striking = r.ReadBoolean();
    }

    static byte[] Blob(Action<BinaryWriter> f) { var ms = new MemoryStream(); var w = new BinaryWriter(ms); f(w); w.Flush(); return ms.ToArray(); }
    static void Changes<T>(BinaryWriter o, List<T> items, List<byte[]> last, Action<BinaryWriter, T> write)
    {
        var changed = new List<(int, byte[])>();
        for (int i = 0; i < items.Count; i++)
        {
            var b = Blob(w => write(w, items[i]));
            if (i >= last.Count) last.Add(b); else if (last[i].AsSpan().SequenceEqual(b)) continue; else last[i] = b;
            changed.Add((i, b));
        }
        o.Write((ushort)items.Count); o.Write((ushort)changed.Count);
        foreach (var (i, b) in changed) { o.Write((ushort)i); o.Write((ushort)b.Length); o.Write(b); }
    }
    static void Apply<T>(BinaryReader r, List<T> items, Action<BinaryReader, T> read)
    {
        int count = r.ReadUInt16(), n = r.ReadUInt16();
        if (count != items.Count) throw new InvalidDataException("The host's world doesn't match this one");
        for (int k = 0; k < n; k++)
        {
            int i = r.ReadUInt16(), len = r.ReadUInt16(); var b = r.ReadBytes(len);
            if (i < items.Count) read(new BinaryReader(new MemoryStream(b)), items[i]);
        }
    }

    /// <summary>The world as it stands, minus whatever hasn't changed since the last snapshot, plus the events since then.</summary>
    public static byte[] Snap(World x, Baseline b, IReadOnlyList<Event> events) => Pack(Msg.Snap, o =>
    {
        WorldState(o, x);
        Changes(o, x.Players, b.Lists[0], (w, p) => PlayerState(w, x, p));
        Changes(o, x.Loots, b.Lists[1], (w, l) => LootState(w, x, l));
        Changes(o, x.Vacuums, b.Lists[2], (w, v) => VacuumState(w, x, v));
        Changes(o, x.Dusters, b.Lists[3], (w, d) => DusterState(w, x, d));
        Changes(o, x.Humans, b.Lists[4], (w, h) => HumanState(w, x, h));
        Changes(o, x.Cats, b.Lists[5], (w, c) => CatState(w, x, c));
        o.Write((ushort)Math.Min(events.Count, 4000));
        for (int i = 0; i < Math.Min(events.Count, 4000); i++) { var e = events[i]; o.Write((byte)e.Kind); V3(o, e.Pos); o.Write(e.Text); o.Write((sbyte)e.Player); }
    });
    /// <summary>Copy a snapshot into the client's world, and hand back the events in it.</summary>
    public static void ApplySnap(BinaryReader r, World x, List<Event> events)
    {
        ReadWorld(r, x);
        Apply(r, x.Players, (q, p) => ReadPlayer(q, x, p));
        Apply(r, x.Loots, (q, l) => ReadLoot(q, x, l));
        Apply(r, x.Vacuums, (q, v) => ReadVacuum(q, x, v));
        Apply(r, x.Dusters, (q, d) => ReadDuster(q, x, d));
        Apply(r, x.Humans, (q, h) => ReadHuman(q, x, h));
        Apply(r, x.Cats, (q, c) => ReadCat(q, x, c));
        int n = r.ReadUInt16();
        for (int i = 0; i < n; i++) { var k = (Ev)r.ReadByte(); var pos = RV3(r); var t = r.ReadString(); int pl = r.ReadSByte(); if (Enum.IsDefined(k)) events.Add(new Event(k, pos, t, pl)); }
    }
}

/// <summary>The host's half of an online game: the lobby, everyone's controls coming in, and the world going out.</summary>
public sealed class HostSession : IDisposable
{
    public readonly NetHost Net;
    public World? World; Net.Baseline baseline = new(); readonly List<Event> outbox = new(); float since;
    /// <summary>Player number of each guest in the current night (the host is always player 0).</summary>
    readonly Dictionary<NetHost.Peer, int> seat = new(); int lobbyShown = -1;
    public const float SnapRate = 1 / 60f;
    public HostSession(string room, string password, int port = SecureLink.Port, bool loopbackOnly = false) { Net = new NetHost(room, password, port, loopbackOnly); }
    public int Guests => Net.Count;
    public int Players => 1 + Guests;

    /// <summary>Lobby upkeep: tell everyone how many are in whenever that changes.</summary>
    public void Lobby()
    {
        var ps = Net.Peers.Where(p => !p.Link.Closed).ToList();
        if (ps.Count != lobbyShown || ps.Any(p => p.Id < 0))
        {
            lobbyShown = ps.Count;
            for (int i = 0; i < ps.Count; i++) { ps[i].Id = i + 1; ps[i].Link.Send(LintCondition.Net.Lobby(ps.Count + 1, i + 1)); }
        }
        foreach (var p in ps) while (p.Link.Inbox.TryDequeue(out var m)) Between(p, m);
    }
    /// <summary>A message from a guest outside a night: leaving, or their upgrades.</summary>
    static void Between(NetHost.Peer p, byte[] m)
    {
        if (m.Length == 0) return;
        if (m[0] == (byte)Msg.Bye) p.Link.Close("Left");
        else if (m[0] == (byte)Msg.Kit && m.Length >= 6)
        {
            p.Kit = Upgrades.From(m.Skip(1).Take(5).Select(b => (int)b));
            try { p.Name = m.Length > 6 ? LintCondition.Net.CleanName(new BinaryReader(new MemoryStream(m, 6, m.Length - 6)).ReadString()) : ""; } catch (Exception e) when (e is EndOfStreamException or IOException) { }
        }
    }

    /// <summary>Start a night for everyone in the lobby, each with the upgrades they bought (the host's are
    /// <paramref name="up"/>). Newcomers are turned away until it's back to the lobby.</summary>
    public World Begin(int seed, int night, Site site, Upgrades up, string name = "")
    {
        Net.Open = false;
        var ps = Net.Peers.Where(p => !p.Link.Closed).Take(NetHost.MaxGuests).ToList(); int n = ps.Count + 1;
        foreach (var p in ps) while (p.Link.Inbox.TryDequeue(out var m)) Between(p, m); // the latest upgrades, from anyone still shopping
        seat.Clear(); for (int i = 0; i < ps.Count; i++) { ps[i].Id = i + 1; seat[ps[i]] = i + 1; }
        var kits = new List<Upgrades> { up }; kits.AddRange(ps.Select(p => p.Kit));
        World = new World(seed, night, n, up, site, kits); baseline = new(); outbox.Clear(); since = 1;
        var names = new List<string> { LintCondition.Net.CleanName(name) }; names.AddRange(ps.Select(p => p.Name));
        for (int i = 0; i < n; i++) World.Players[i].Name = names[i];
        ulong print = LintCondition.Net.Fingerprint(World); var levels = kits.SelectMany(k => k.Levels).ToArray();
        foreach (var p in ps) p.Link.Send(LintCondition.Net.Start(new(seed, night, n, site, seat[p], levels, print, names.ToArray())));
        return World;
    }
    /// <summary>Back to the lobby between nights (or after one), letting new players in again.</summary>
    public void Reopen() { Net.Open = true; lobbyShown = -1; }

    /// <summary>Read guests' controls into <paramref name="pending"/> (keeping any button press until a step uses it), and
    /// take anyone who has dropped out of the night.</summary>
    public void Pump(PlayerInput[] pending)
    {
        if (World == null) return;
        foreach (var (p, id) in seat.ToList())
        {
            while (p.Link.Inbox.TryDequeue(out var m))
            {
                if (m.Length == 0) continue;
                if (m[0] == (byte)Msg.Input && m.Length >= 22)
                {
                    var n = LintCondition.Net.ReadInput(new BinaryReader(new MemoryStream(m, 1, m.Length - 1))); var o = pending[id];
                    n.JumpPressed |= o.JumpPressed; n.GrabPressed |= o.GrabPressed; n.TossPressed |= o.TossPressed; pending[id] = n;
                }
                else if (m[0] == (byte)Msg.Bye) p.Link.Close("Left");
            }
            if (p.Link.Closed)
            {
                seat.Remove(p); pending[id] = default;
                if (id < World.Players.Count && !World.Players[id].Out)
                {
                    var pl = World.Players[id]; pl.Out = true; foreach (var l in pl.Held) { l.Holder = null; l.Pos = pl.Pos + new System.Numerics.Vector3(0, .5f, 0); l.Resting = false; } pl.Held.Clear();
                    World.Emit(Ev.Lost, pl.Pos, $"Player {id + 1} lost connection");
                }
            }
        }
    }

    /// <summary>Queue this frame's events, and send a snapshot if it's time (always once the night is over).</summary>
    public void Send(float dt)
    {
        if (World == null) return;
        outbox.AddRange(World.Events); since += dt;
        if (since < SnapRate && !World.Won && !World.Lost) return;
        since = 0; var msg = LintCondition.Net.Snap(World, baseline, outbox); outbox.Clear();
        foreach (var p in seat.Keys) p.Link.Send(msg);
        BytesSent += msg.Length; Snaps++;
    }
    public long BytesSent; public int Snaps;
    public void Dispose() => Net.Dispose();
}

/// <summary>A guest's half: keeps its copy of the world in step with the host's and sends the player's controls.</summary>
public sealed class ClientSession : IDisposable
{
    public readonly SecureLink Link; public readonly string Address;
    public int You = -1, InLobby; public World? World; public string? Ended; public bool NewNight;
    PlayerInput held; float since;
    /// <summary>Messages handled so far.</summary>
    public int Received;
    public ClientSession(SecureLink link, string address) { Link = link; Address = address; }

    /// <summary>Handle everything that's arrived. Events from snapshots are added to <paramref name="events"/>.</summary>
    public void Pump(List<Event> events)
    {
        while (Link.Inbox.TryDequeue(out var m))
        {
            if (m.Length == 0) continue;
            Received++; var r = new BinaryReader(new MemoryStream(m, 1, m.Length - 1));
            try
            {
                switch ((Msg)m[0])
                {
                    case Msg.Lobby: InLobby = r.ReadByte(); You = r.ReadByte(); break;
                    case Msg.Start:
                        var s = Net.ReadStart(r); int n = Math.Clamp(s.Players, 1, World.MaxPlayers); var kits = Net.Kits(s.Up, n);
                        You = s.You; World = new World(s.Seed, s.Night, n, kits[0], s.Site, kits); NewNight = true; held = default;
                        for (int i = 0; i < n && s.Names != null && i < s.Names.Length; i++) World.Players[i].Name = s.Names[i];
                        if (Net.Fingerprint(World) != s.Print) { World = null; NewNight = false; Ended = "Your game doesn't build the same house as the host's. Are you both on the same version?"; Link.Close(Ended); return; }
                        break;
                    case Msg.Snap: if (World != null) Net.ApplySnap(r, World, events); break;
                    case Msg.Refuse: case Msg.Closed: Ended = r.ReadString(); Link.Close(Ended); return;
                }
            }
            catch (Exception e) when (e is EndOfStreamException or InvalidDataException or IOException) { Ended = "Out of step with the host: " + e.Message; Link.Close(Ended); return; }
        }
        if (Link.Closed && Ended == null) Ended = Link.Why == "" ? "Lost connection to the host" : Link.Why;
    }
    /// <summary>Pass on the controls, at most 60 times a second; a button press in between isn't lost.</summary>
    public void SendInput(PlayerInput i, float dt)
    {
        i.JumpPressed |= held.JumpPressed; i.GrabPressed |= held.GrabPressed; i.TossPressed |= held.TossPressed; held = i; since += dt;
        if (since < HostSession.SnapRate) return;
        since = 0; Link.Send(Net.Input(held)); held = default;
    }
    public void Dispose() { Link.Send(Net.Bye()); Thread.Sleep(30); Link.Close(); }
    int[]? sentKit; string? sentName;
    /// <summary>Tell the host this player's upgrade levels and name, if they've changed since last time.</summary>
    public void SendKit(int[] levels, string name = "")
    {
        if (sentKit != null && sentKit.SequenceEqual(levels) && sentName == name) return;
        sentKit = levels.ToArray(); sentName = name; Link.Send(Net.Kit(sentKit, name));
    }
}