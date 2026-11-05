using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;

namespace Orbit;

// The Internet widget's watch (Erik 10-29: the evening VRChat kicks are his mobile internet stalling for a few seconds beyond the router,
// not the PC - the widget shows it while it happens, and VRChat's drop says whether the internet was the cause). Once a second, on a thread
// of its own, a ping to the router (the gateway of the interface Windows sends 1.1.1.1 through) and to two places on the internet (1.1.1.1
// and 8.8.8.8 - the better answer counts, so one of them being slow is not the line). Only while an Internet widget is on a watch page and
// SteamVR runs; else the thread sleeps and nothing is sent.
//  - a stall: from the first second the internet answers in 500 ms or more, or not at all, to the first answer under 200 ms again (the
//    logger's numbers, netwatch.ps1). One that lasted a second and was answered (a blip) is forgotten; the rest are kept with how long, the
//    slowest answer, the seconds without one, whether the router stopped answering too (the PC / cable / router side), whether the public
//    address changed with it (the mobile network reconnected) and whether VRChat dropped you with it.
//  - the public address: Cloudflare's trace (https://1.1.1.1/cdn-cgi/trace) once a minute while online, and right after a stall - only
//    whether it changed is kept, never the address itself (not shown, not logged, not saved).
//  - VRChat dropped you (its log's OnDisconnected: ClientTimeout, Sys/RoomWatcher.cs): tied to a stall going on or over within 45 s, else
//    noted on its own ("the internet was fine").
// The day's events (from 5 AM) survive a restart: internet.json beside the config (the last two days; nothing else in it).
public enum NetState { Unknown, Ok, Slow, Down, NoRouter }

public sealed class NetEvent
{
    public enum Kinds { Stall, Kick, NewIp }
    public Kinds Kind { get; set; }
    public DateTime At { get; set; }                 // local time it began
    public double Seconds { get; set; }              // a stall's length (so far, while it goes on)
    public int Worst { get; set; } = -1;             // its slowest answer, ms (-1: none came)
    public int Lost { get; set; }                    // seconds without an answer from the internet
    public bool RouterLost { get; set; }             // the router stopped answering too
    public bool NewIp { get; set; }                  // the public address changed with it
    public bool Kick { get; set; }                   // VRChat dropped you with it
    [JsonIgnore] public bool Open;                   // still going
    [JsonIgnore] public DateTime End => At.AddSeconds(Seconds);
    public NetEvent Copy() => (NetEvent)MemberwiseClone();
}

// What the watch reads: the last second's state, the last 10 minutes, the day's events. Immutable once published (the rings are shared
// with the watch's thread, which writes a sample a report has not reached yet - as TempReport's).
public sealed class NetReport
{
    public const int History = NetTrack.History;     // samples kept for the graph (one a second: 10 minutes)
    public NetState State;
    public int Ms = -1, RouterMs = -1;               // the last answers, ms (-1: none; RouterMs -2: no router known)
    public double At;
    public int Seq;
    public NetEvent Open;                            // the stall going on (null: none)
    public NetEvent[] Today = Array.Empty<NetEvent>();      // since 5 AM, newest first
    public int Stalls, Kicks, NewIps;                // the day's counts (Kicks: every drop, a stall's or not)
    public double Longest;                           // the day's longest stall, s
    internal short[] RNet, RGw;
    internal int Head, Count, Size;

    // the samples, oldest first (i = 0 .. Count - 1): ms, -1 no answer (the router -2: none known)
    public int Net(int i) => RNet[(Head - Count + i + 2 * Size) % Size];
    public int Router(int i) => RGw[(Head - Count + i + 2 * Size) % Size];

    // a made-up report (the tools): samples from 'sample' (i = 0 oldest: (router, net)), the events as given (newest first)
    public static NetReport Fake(NetState state, int ms, int router, int count, Func<int, (int gw, int net)> sample, params NetEvent[] today)
    {
        int size = History + 30;
        var r = new NetReport { State = state, Ms = ms, RouterMs = router, At = Clock.Now, Seq = 1, RNet = new short[size], RGw = new short[size], Size = size };
        for (int i = 0; i < count; i++)
        {
            var (g, n) = sample(i);
            r.RGw[r.Head] = (short)g;
            r.RNet[r.Head] = (short)n;
            r.Head = (r.Head + 1) % size;
        }
        r.Count = count;
        r.Today = today;
        foreach (var e in today) r.Count0(e);
        foreach (var e in today) if (e.Open) r.Open = e;
        return r;
    }

    void Count0(NetEvent e)
    {
        if (e.Kick) Kicks++;
        if (e.Kind == NetEvent.Kinds.Stall)
        {
            Stalls++;
            Longest = Math.Max(Longest, e.Seconds);
        }
        if (e.NewIp) NewIps++;
    }

    internal void CountAll() { foreach (var e in Today) Count0(e); }
}

// The stalls and events from the samples - pure (the time comes in: the tools feed it made-up seconds), on the watch's thread.
public sealed class NetTrack
{
    public const int SlowMs = 500, CalmMs = 200;       // a stall from 500 ms (or no answer), over at the first answer under 200
    public const double KickWindow = 45;               // VRChat's drop is a stall's when it goes on, or ended this long before
    public const double IpWindow = 90;                 // a changed address is a stall's when it ended this long before (checked right after)
    public const double DownCard = 3;                  // s without an answer before "No internet"
    public const double KeepHours = 48;
    public const int History = 600;

    const int Ring = History + 30;
    readonly short[] _net = new short[Ring], _gw = new short[Ring];
    int _head, _count;
    readonly List<NetEvent> _events = new();           // oldest first (the last two days)
    NetEvent _open;
    double _openT, _lostSince = -1, _prevT = -1, _lostS;
    bool _downSaid;

    public NetState State { get; private set; } = NetState.Unknown;
    public int Ms { get; private set; } = -1;
    public int RouterMs { get; private set; } = -1;
    public bool Changed;                                // an event began, ended or changed in a way worth saving (the caller clears it)

    // what Feed says happened this second
    public enum Say { Nothing, Down, Back, Stalled }

    // one second: gw / net = the round trip in ms, -1 no answer (gw -2: no router known). ended: the stall that just ended (worth a word)
    public Say Feed(double t, DateTime wall, int gw, int net, out NetEvent ended)
    {
        ended = null;
        // the time since the last sample: a second without an answer lasts as long as the pings' timeout (~1.5 s, not 1) - Lost counts
        // seconds by the clock, not samples (review 10-29)
        double dt = _prevT < 0 ? 1 : Math.Clamp(t - _prevT, 0, 5);
        _prevT = t;
        _gw[_head] = (short)Math.Clamp(gw, -2, 30000);
        _net[_head] = (short)Math.Clamp(net, -1, 30000);
        _head = (_head + 1) % Ring;
        _count = Math.Min(_count + 1, History);
        Ms = net;
        RouterMs = gw;
        bool lost = net < 0;
        _lostSince = lost ? (_lostSince < 0 ? t : _lostSince) : -1;
        var say = Say.Nothing;
        if (_open == null && (lost || net >= SlowMs))
        {
            _open = new NetEvent { Kind = NetEvent.Kinds.Stall, At = wall, Seconds = 1, Open = true };
            _openT = t;
            _downSaid = false;
            _lostS = 0;
            _events.Add(_open);
        }
        else if (_open != null && !lost && net < CalmMs)
        {
            var s = _open;
            s.Seconds = Math.Max(1, Math.Round(t - _openT));
            s.Open = false;
            _open = null;
            if (Worth(s))
            {
                ended = s;
                Changed = true;
                say = _downSaid ? Say.Back : Say.Stalled;
            }
            else _events.Remove(s);                     // a blip: a second, answered
        }
        if (_open != null)
        {
            var s = _open;
            s.Seconds = Math.Max(1, Math.Round(t - _openT) + 1);
            if (lost) { _lostS += dt; s.Lost = Math.Max(1, (int)Math.Round(_lostS)); }
            else if (net > s.Worst) s.Worst = net;
            if (gw < 0 && lost) s.RouterLost = true;
            if (lost && !_downSaid && t - _lostSince >= DownCard - 1e-6)
            {
                _downSaid = true;
                Changed = true;
                say = Say.Down;
            }
        }
        State = lost ? (gw < 0 ? NetState.NoRouter : NetState.Down) : _open != null ? NetState.Slow : NetState.Ok;
        return say;
    }

    // worth keeping (and a card): longer than a second, a second without any answer, or VRChat's drop / a new address came with it
    public static bool Worth(NetEvent s) => s.Seconds >= 2 || s.Lost > 0 || s.Kick || s.NewIp;

    // VRChat dropped you (now): the stall going on or ended within KickWindow gets it; else an event of its own. Returns the event.
    public NetEvent Kick(DateTime wall, out bool stall)
    {
        var s = Recent(wall, KickWindow);
        stall = s != null;
        if (s != null) s.Kick = true;
        else
        {
            s = new NetEvent { Kind = NetEvent.Kinds.Kick, At = wall, Kick = true };
            _events.Add(s);
        }
        Changed = true;
        return s;
    }

    // the public address changed (found now): the stall going on or ended within IpWindow gets it; else an event of its own
    public NetEvent NewIp(DateTime wall)
    {
        var s = Recent(wall, IpWindow);
        if (s != null) s.NewIp = true;
        else
        {
            s = new NetEvent { Kind = NetEvent.Kinds.NewIp, At = wall, NewIp = true };
            _events.Add(s);
        }
        Changed = true;
        return s;
    }

    // the stall going on, else the newest one that ended within 'window' before 'wall' (a blip still going on counts: it is kept then)
    NetEvent Recent(DateTime wall, double window)
    {
        if (_open != null) return _open;
        for (int i = _events.Count - 1; i >= 0; i--)
        {
            var e = _events[i];
            if (e.Kind != NetEvent.Kinds.Stall) continue;
            return e.End >= wall.AddSeconds(-window) && e.At <= wall ? e : null;
        }
        return null;
    }

    // a long gap (the watch was off): the graph starts over; a stall going on is closed where it was last seen (and saved: Changed)
    public void Pause()
    {
        _count = 0;
        if (_open != null)
        {
            _open.Open = false;
            if (Worth(_open)) Changed = true;
            else _events.Remove(_open);
            _open = null;
        }
        State = NetState.Unknown;
        Ms = RouterMs = -1;
        _lostSince = _prevT = -1;
    }

    // the report of now (copies: the watch reads it while this goes on)
    public NetReport Report(DateTime now, int seq)
    {
        var r = new NetReport
        {
            State = State, Ms = Ms, RouterMs = RouterMs, At = Clock.Now, Seq = seq, RNet = _net, RGw = _gw, Head = _head, Count = _count, Size = Ring,
            Open = _open?.Copy(),
        };
        var from = TodayLog.Start(PhotoWatcher.DayOf(now));
        // (a stall going on that is not yet worth keeping - its first second - is no stall of the day yet: the count flickered by one)
        bool Shown(NetEvent e) => e.At >= from && !(e.Open && !Worth(e));
        int n = 0;
        foreach (var e in _events) if (Shown(e)) n++;
        if (n > 0)
        {
            var a = new NetEvent[n];
            int k = 0;
            for (int i = _events.Count - 1; i >= 0 && k < n; i--)
                if (Shown(_events[i])) a[k++] = _events[i].Copy();
            r.Today = a;
            r.CountAll();
        }
        return r;
    }

    // ---- kept between runs: internet.json (the closed events of the last two days) ----

    static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    sealed class Saved
    {
        public List<NetEvent> Events { get; set; } = new();
    }

    public void Save(string path, DateTime now)
    {
        try
        {
            var s = new Saved();
            var from = now.AddHours(-KeepHours);
            _events.RemoveAll(e => !e.Open && e.At < from);          // (in memory too: the app runs for days without SteamVR's end)
            foreach (var e in _events) if (e.At >= from && !e.Open) s.Events.Add(e);
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            string tmp = path + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(s, Json));
            File.Move(tmp, path, true);
        }
        catch (Exception e) { Log.Info("internet: not saved: " + e.Message); }
    }

    public void Load(string path, DateTime now)
    {
        try
        {
            if (!File.Exists(path) || new FileInfo(path).Length > 1 << 20) return;
            var s = JsonSerializer.Deserialize<Saved>(File.ReadAllText(path), Json);
            if (s?.Events == null) return;
            var from = now.AddHours(-KeepHours);
            foreach (var e in s.Events)
                if (e != null && e.At >= from && e.At <= now.AddMinutes(5) && e.Seconds >= 0 && e.Seconds < 86400) _events.Add(e);
            _events.Sort((a, b) => a.At.CompareTo(b.At));
        }
        catch (Exception e) { Log.Info("internet: internet.json not read: " + e.Message); }
    }

    public int EventCount => _events.Count;
}

public sealed class NetWatch : IDisposable
{
    public const string Kind = "net";
    public const double Every = 1;
    public const int RouterTimeout = 1000, NetTimeout = 1500;
    static readonly IPAddress A = IPAddress.Parse("1.1.1.1"), B = IPAddress.Parse("8.8.8.8");
    const string TraceUrl = "https://1.1.1.1/cdn-cgi/trace";

    // the cards: on with an Internet widget on a page unless switched off in its opened view (null = never switched)
    public static bool AlertsOn(Config c) => c.Net?.Alerts ?? true;

    // what the app turns into a card (made on the watch's thread, shown on the app's)
    public readonly record struct Note(NetTrack.Say Say, NetEvent Event, NetState State, bool Kick, bool KickStall);
    public readonly ConcurrentQueue<Note> Notes = new();

    public string FilePath = Path.Combine(Log.Dir, "internet.json");

    readonly AutoResetEvent _wake = new(false);
    readonly ConcurrentQueue<DateTime> _kicks = new();
    Thread _thread;
    volatile bool _stop, _active;
    NetReport _pub;
    readonly NetTrack _track = new();
    int _seq;

    public bool Active
    {
        get => _active;
        set
        {
            if (value == _active) return;
            _active = value;
            if (value && _thread == null)
            {
                _thread = new Thread(Run) { IsBackground = true, Name = "internet", Priority = ThreadPriority.BelowNormal };
                _thread.Start();
            }
            _wake.Set();
        }
    }

    // the newest report (null: none yet, or switched off)
    public NetReport Report => Volatile.Read(ref _pub);

    // VRChat dropped you (RoomWatcher's event; the app's thread): handled with the next sample
    public void Kicked()
    {
        if (_active) _kicks.Enqueue(DateTime.Now);
    }

    void Run()
    {
        bool loaded = false, paused = true;
        while (!_stop)
        {
            if (!_active)
            {
                if (!paused)
                {
                    _track.Pause();
                    paused = true;
                    // the stall the pause closed, saved now; the public address starts over (one found after hours away is no news of a stall)
                    if (_track.Changed) { _track.Changed = false; _track.Save(FilePath, DateTime.Now); }
                    (_ip, _ipTask) = (null, null);
                }
                Volatile.Write(ref _pub, null);
                _wake.WaitOne();
                continue;
            }
            if (!loaded) { _track.Load(FilePath, DateTime.Now); loaded = true; }
            if (paused) { paused = false; _ipAt = 0; Log.Info("internet: watching (the router, 1.1.1.1 and 8.8.8.8 once a second)"); }
            double t0 = Clock.Now;
            try { Sample(t0); }
            catch (Exception e) { Log.Info("internet: " + e.GetType().Name + ": " + e.Message); }
            _wake.WaitOne(TimeSpan.FromSeconds(Math.Clamp(Every - (Clock.Now - t0), 0.05, Every)));
        }
        Close();
    }

    // ---- one second ----

    IPAddress _router;
    string _routerIf;
    double _routerAt = -1;
    readonly Ping[] _ping = new Ping[3];
    readonly Task<PingReply>[] _tasks = new Task<PingReply>[3];

    void Sample(double t)
    {
        if (_routerAt < 0 || t >= _routerAt) FindRouter(t);
        _tasks[0] = _router != null ? Send(0, _router, RouterTimeout) : null;
        _tasks[1] = Send(1, A, NetTimeout);
        _tasks[2] = Send(2, B, NetTimeout);
        int gw = _router == null ? -2 : Rtt(0), na = Rtt(1), nb = Rtt(2);
        int net = na < 0 ? nb : nb < 0 ? na : Math.Min(na, nb);
        var wall = DateTime.Now;
        var say = _track.Feed(t, wall, gw, net, out var ended);
        if (say == NetTrack.Say.Down)
        {
            Notes.Enqueue(new Note(say, null, _track.State, false, false));
            Log.Info($"internet: no answer for {NetTrack.DownCard:0} s - {(gw < 0 ? "the router does not answer either" : "the router answers")}");
            _routerAt = 0;                              // (the way out may have changed: look for it again)
        }
        if (ended != null)
        {
            if (say != NetTrack.Say.Nothing) Notes.Enqueue(new Note(say, ended.Copy(), _track.State, false, false));
            Log.Info($"internet: a stall of {ended.Seconds:0} s from {ended.At:HH:mm:ss} - {(ended.Lost > 0 ? $"{ended.Lost} s without an answer" : $"slowest {ended.Worst} ms")}" +
                     $"{(ended.RouterLost ? ", the router gone too" : ", the router fine")}");
            _ipAt = 0;                                  // (did the mobile network reconnect? the address now)
        }
        while (_kicks.TryDequeue(out var k))
        {
            var e = _track.Kick(k, out bool stall);
            Notes.Enqueue(new Note(NetTrack.Say.Nothing, e.Copy(), _track.State, true, stall));
            Log.Info(stall ? $"internet: VRChat dropped you - with the stall from {e.At:HH:mm:ss} ({e.Seconds:0} s)" : "internet: VRChat dropped you - the internet was fine");
        }
        CheckIp(t, net >= 0);
        if (_track.Changed)
        {
            _track.Changed = false;
            _track.Save(FilePath, wall);
        }
        Volatile.Write(ref _pub, _track.Report(wall, ++_seq));
    }

    Task<PingReply> Send(int i, IPAddress to, int timeout)
    {
        try
        {
            _ping[i] ??= new Ping();
            return _ping[i].SendPingAsync(to, timeout);
        }
        catch (InvalidOperationException)
        {
            // the last one never came back (it should, by its timeout): a new Ping for this one
            _ping[i] = new Ping();
            return _ping[i].SendPingAsync(to, timeout);
        }
        catch (Exception e) when (e is PingException or SocketException) { return null; }
    }

    // the round trip (ms; -1: no answer). Waits for that ping at most its timeout and a half
    int Rtt(int i)
    {
        var task = _tasks[i];
        if (task == null) return -1;
        try
        {
            if (!task.Wait(i == 0 ? RouterTimeout + 500 : NetTimeout + 500)) { _ping[i] = null; return -1; }
            var r = task.Result;
            return r.Status == IPStatus.Success ? (int)Math.Min(r.RoundtripTime, 30000) : -1;
        }
        catch (AggregateException) { return -1; }
    }

    // the router: the IPv4 gateway of the interface Windows would send 1.1.1.1 through (every 30 s, and after the internet went away)
    void FindRouter(double t)
    {
        _routerAt = t + 30;
        IPAddress found = null;
        string name = null;
        try
        {
            uint idx = 0;
            bool best = GetBestInterface(BitConverter.ToUInt32(A.GetAddressBytes(), 0), out idx) == 0;
            foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (ni.OperationalStatus != OperationalStatus.Up || ni.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel) continue;
                var ip = ni.GetIPProperties();
                IPv4InterfaceProperties v4;
                try { v4 = ip.GetIPv4Properties(); }
                catch (NetworkInformationException) { continue; }
                if (v4 == null || (best && v4.Index != idx)) continue;
                foreach (var g in ip.GatewayAddresses)
                    if (g.Address.AddressFamily == AddressFamily.InterNetwork && !g.Address.Equals(IPAddress.Any)) { found = g.Address; name = ni.Name; break; }
                if (found != null) break;
            }
        }
        catch (Exception e) when (e is NetworkInformationException or DllNotFoundException or EntryPointNotFoundException) { Log.Info("internet: no router found: " + e.Message); }
        if (!Equals(found, _router) || name != _routerIf)
            Log.Info(found != null ? $"internet: the router is {found} (through '{name}')" : "internet: no router (no network with a gateway)");
        _router = found;
        _routerIf = name;
    }

    [DllImport("iphlpapi.dll")]
    static extern int GetBestInterface(uint destAddr, out uint bestIfIndex);

    // ---- the public address: whether it changed (the address itself stays in here) ----

    static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(5) };
    Task<string> _ipTask;
    string _ip;
    double _ipAt;

    void CheckIp(double t, bool online)
    {
        if (_ipTask != null)
        {
            if (!_ipTask.IsCompleted) return;
            string ip = null;
            if (_ipTask.Status == TaskStatus.RanToCompletion)
                foreach (var line in _ipTask.Result.Split('\n'))
                    if (line.StartsWith("ip=", StringComparison.Ordinal)) { ip = line[3..].Trim(); break; }
            _ipTask = null;
            if (!string.IsNullOrEmpty(ip))
            {
                if (_ip != null && ip != _ip)
                {
                    var e = _track.NewIp(DateTime.Now);
                    Log.Info(e.Kind == NetEvent.Kinds.Stall ? $"internet: a new public address after the stall from {e.At:HH:mm:ss} (the network reconnected)"
                        : "internet: a new public address (the network reconnected)");
                }
                _ip = ip;
            }
        }
        if (!online || t < _ipAt) return;
        _ipAt = t + 60;
        try { _ipTask = Http.GetStringAsync(TraceUrl); }
        catch (Exception e) when (e is HttpRequestException or InvalidOperationException) { _ipTask = null; }
    }

    // --nettest: the watch for 8 s on the real network - the router it found, each second's answers, the public address checked (only
    // whether one came: it is never logged); its events into a file of the tool's own (the app's internet.json is not touched)
    public static int Probe()
    {
        using var w = new NetWatch { FilePath = Path.Combine(Path.GetTempPath(), "orbit-nettest-internet.json") };
        w.Active = true;
        int seq = 0;
        for (int i = 0; i < 40 && seq < 8; i++)
        {
            Thread.Sleep(250);
            var r = w.Report;
            if (r == null || r.Seq == seq) continue;
            seq = r.Seq;
            Log.Info($"nettest: {r.State}, internet {r.Ms} ms, router {r.RouterMs} ms ({r.Count} s kept)");
        }
        Log.Info($"nettest: the router {(w._router != null ? $"{w._router} through '{w._routerIf}'" : "not found")}; the public address {(w._ip != null ? "read" : "not read")}");
        w.Active = false;
        return w._router != null && seq >= 8 ? 0 : 1;
    }

    void Close()
    {
        for (int i = 0; i < _ping.Length; i++) { _ping[i]?.Dispose(); _ping[i] = null; }
    }

    public void Dispose()
    {
        _stop = true;
        _wake.Set();
    }
}

// the Internet widget's setting (Config.Net): its cards (null = never switched: on)
public sealed class NetConfig
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? Alerts { get; set; }
}
