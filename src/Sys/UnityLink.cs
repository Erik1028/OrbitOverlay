using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using System.Threading;

namespace Orbit;

// Unity's VRChat builds and uploads (Erik 11-28 "3 is": a card in VR when the build is done or fails, when the upload is done or fails,
// and the upload's progress on the watch). Unity tells: the bridge (unity/OrbitBridge: an editor script in the project, on the VRChat SDK's
// own builder events) sends a small JSON for each step over UDP to 127.0.0.1:42070 - this PC only, nothing leaves it, nothing is sent
// back. Here: listened to while SteamVR runs (or the settings show the watch); the state now (building, uploading and how far, done,
// failed), today's builds and uploads (in memory only), the cards. A build followed by an upload (Build and Upload) is one card: the
// upload's - the build's own card waits BuildCardWait to see whether an upload starts.
public enum UnityState { None, Building, Built, BuildFailed, Uploading, Uploaded, UploadFailed }

public sealed class UnityStep
{
    public DateTime At;                     // when it ended
    public bool Upload, Ok;
    public string Project, Error;
    public double Secs = -1;
}

public sealed class UnityReport
{
    public int Seq, TextSeq;                // TextSeq: the words changed (a progress step changes Seq and Pct only... and the words: TextSeq too)
    public UnityState State;
    public string Project, Scene, Error, Status;
    public float Pct = -1;                  // the upload's part done (0..1; -1: none)
    public DateTime Since = DateTime.MinValue;      // when this state began
    public double Secs = -1;                // the step that ended: how long it took
    public bool Stale;                      // building / uploading, nothing heard for StaleAfter (Unity closed or stuck?)
    public UnityStep[] Today = Array.Empty<UnityStep>();    // newest first
    public bool Active => State is UnityState.Building or UnityState.Uploading;

    static int _fakeSeq;

    // the tools' (UnityTest.cs): a made-up report
    public static UnityReport Fake(UnityState s, float pct = 0.62f, string error = null)
    {
        var at = new DateTime(2026, 11, 28, 21, 40, 0);
        int seq = Interlocked.Increment(ref _fakeSeq);
        return new UnityReport
        {
            Seq = seq, TextSeq = seq, State = s, Project = "room 3d model", Scene = "try", Pct = s == UnityState.Uploading ? pct : -1,
            Status = s == UnityState.Uploading ? "Uploading world bundle" : null, Since = at,
            Error = s is UnityState.BuildFailed or UnityState.UploadFailed ? error ?? "Assets/Editor/RobiAutok.cs(42,7): error CS1002: ; expected" : null,
            Secs = s is UnityState.Built or UnityState.Uploaded or UnityState.BuildFailed or UnityState.UploadFailed ? 133 : -1,
            Today = new[]
            {
                new UnityStep { At = at.AddMinutes(-12), Upload = true, Ok = true, Project = "room 3d model", Secs = 96 },
                new UnityStep { At = at.AddMinutes(-15), Upload = false, Ok = true, Project = "room 3d model", Secs = 131 },
                new UnityStep { At = at.AddMinutes(-58), Upload = false, Ok = false, Project = "room 3d model", Error = "error CS1002", Secs = 12 },
            },
        };
    }
}

public sealed class UnityLink : IDisposable
{
    public const string Kind = "unity";
    public const int Port = 42070;
    public const double BuildCardWait = 4;          // s: a build's card waits this long for an upload that would follow it
    public const double StaleAfter = 600;           // s: building / uploading with nothing heard - not believed any more
    const int Keep = 40;

    // the cards: on unless switched off in the widget's opened view (null = never switched)
    public static bool AlertsOn(Config c) => c.Unity?.Alerts ?? true;

    public readonly record struct Note(UnityState State, string Project, string Scene, string Error, double Secs);
    public readonly ConcurrentQueue<Note> Notes = new();

    public int ListenPort = Port;                    // (the tools: a port of their own)

    readonly AutoResetEvent _wake = new(false);
    readonly ConcurrentQueue<byte[]> _in = new();    // (the tools hand messages in here too: Feed)
    Thread _thread, _rx;
    volatile bool _stop, _active;
    Socket _sock;
    UnityReport _pub;
    int _seq, _textSeq;

    public bool Active
    {
        get => _active;
        set
        {
            if (value == _active) return;
            _active = value;
            if (value && _thread == null)
            {
                _thread = new Thread(Run) { IsBackground = true, Name = "unity", Priority = ThreadPriority.BelowNormal };
                _thread.Start();
            }
            _wake.Set();
        }
    }

    // the newest report (null: none yet, or not listening)
    public UnityReport Report => Volatile.Read(ref _pub);

    // the tools': a message as the bridge sends it, handled on the link's thread (or at once with step: a link not running)
    internal void Feed(byte[] json) { _in.Enqueue(json); _wake.Set(); }
    internal void StepForTest(double t) => Step(t);

    // ---- the thread ----

    void Run()
    {
        bool paused = true;
        while (!_stop)
        {
            if (!_active)
            {
                if (!paused) { Close(); Volatile.Write(ref _pub, null); paused = true; }
                _wake.WaitOne();
                continue;
            }
            if (paused) { paused = false; Open(); }
            try { Step(Clock.Now); }
            catch (Exception e) { Log.Info("unity: " + e.GetType().Name + ": " + e.Message); }
            _wake.WaitOne(500);
        }
        Close();
    }

    double _openAt = double.NegativeInfinity;

    // the socket: 127.0.0.1 only; its own thread receives (a port taken: tried again in 30 s)
    void Open()
    {
        if (_sock != null || Clock.Now - _openAt < 30) return;
        _openAt = Clock.Now;
        try
        {
            var s = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
            s.Bind(new IPEndPoint(IPAddress.Loopback, ListenPort));
            _sock = s;
            var rx = new Thread(() => Receive(s)) { IsBackground = true, Name = "unity rx", Priority = ThreadPriority.BelowNormal };
            _rx = rx;
            rx.Start();
            Log.Info($"unity: listening on 127.0.0.1:{ListenPort} for the Unity bridge");
        }
        catch (SocketException e) { Log.Info($"unity: can't listen on 127.0.0.1:{ListenPort} ({e.SocketErrorCode})"); }
    }

    void Close()
    {
        try { _sock?.Dispose(); } catch (Exception) { }
        _sock = null;
    }

    void Receive(Socket s)
    {
        var buf = new byte[8192];
        EndPoint from = new IPEndPoint(IPAddress.Loopback, 0);
        while (!_stop)
        {
            int n;
            try { n = s.ReceiveFrom(buf, ref from); }
            catch (SocketException e) when (e.SocketErrorCode == SocketError.ConnectionReset) { continue; }
            catch (Exception) { return; }          // closed
            if (n <= 0 || n > 4096 || from is not IPEndPoint ep || !IPAddress.IsLoopback(ep.Address)) continue;
            _in.Enqueue(buf.AsSpan(0, n).ToArray());
            _wake.Set();
        }
    }

    // ---- the state ----

    UnityState _state;
    string _project, _scene, _error, _status;
    float _pct = -1;
    DateTime _since = DateTime.MinValue;
    double _secs = -1, _heardAt = double.NegativeInfinity, _buildOkAt = double.NegativeInfinity, _stepStart = double.NegativeInfinity;
    bool _buildCardDue;
    readonly List<UnityStep> _steps = new();        // oldest first
    bool _changed = true;

    void Step(double t)
    {
        if (_sock == null && _active && _thread != null) Open();
        while (_in.TryDequeue(out var m)) Handle(m, t);
        // a build's card when no upload followed it
        if (_buildCardDue && t - _buildOkAt >= BuildCardWait)
        {
            _buildCardDue = false;
            Notes.Enqueue(new Note(UnityState.Built, _project, _scene, null, _secs));
        }
        bool stale = _state is UnityState.Building or UnityState.Uploading && t - _heardAt > StaleAfter;
        var today = TodayLog.Start(PhotoWatcher.DayOf(DateTime.Now));
        if (!_changed && stale == _wasStale && today == _day && Volatile.Read(ref _pub) != null) return;
        bool words = _changed || stale != _wasStale || today != _day;
        (_changed, _wasStale, _day) = (false, stale, today);
        if (words) _textSeq++;
        int n = 0;
        for (int i = _steps.Count - 1; i >= 0 && _steps[i].At >= today; i--) n++;
        var a = new UnityStep[n];
        for (int i = 0; i < n; i++) a[i] = _steps[_steps.Count - 1 - i];
        Volatile.Write(ref _pub, new UnityReport
        {
            Seq = ++_seq, TextSeq = _textSeq, State = _state, Project = _project, Scene = _scene, Error = _error, Status = _status, Pct = _pct,
            Since = _since, Secs = _secs, Stale = stale, Today = a,
        });
    }

    bool _wasStale;
    DateTime _day;

    // one message: {"v":1,"what":"build"|"upload","state":"start"|"progress"|"ok"|"error","project":..,"scene":..,"error":..,"status":..,"pct":0.42}
    void Handle(byte[] m, double t)
    {
        string what = null, state = null, project = null, scene = null, error = null, status = null;
        float pct = -1;
        try
        {
            var rd = new Utf8JsonReader(m, new JsonReaderOptions { MaxDepth = 4 });
            if (!rd.Read() || rd.TokenType != JsonTokenType.StartObject) return;
            while (rd.Read() && rd.TokenType == JsonTokenType.PropertyName)
            {
                string k = rd.GetString();
                if (!rd.Read()) return;
                switch (k)
                {
                    case "what": what = rd.TokenType == JsonTokenType.String ? rd.GetString() : null; break;
                    case "state": state = rd.TokenType == JsonTokenType.String ? rd.GetString() : null; break;
                    case "project": project = Text(ref rd, 80); break;
                    case "scene": scene = Text(ref rd, 80); break;
                    case "error": error = Text(ref rd, 400); break;
                    case "status": status = Text(ref rd, 80); break;
                    case "pct": if (rd.TokenType == JsonTokenType.Number && rd.TryGetDouble(out double p) && double.IsFinite(p)) pct = (float)Math.Clamp(p, 0, 1); break;
                    default: rd.Skip(); break;
                }
            }
        }
        catch (JsonException) { return; }
        catch (InvalidOperationException) { return; }
        bool upload = what == "upload";
        if (what is not ("build" or "upload") || state is not ("start" or "progress" or "ok" or "error")) return;
        _heardAt = t;
        if (project != null) _project = project;
        if (scene != null) _scene = scene;
        var was = _state;
        switch (state)
        {
            case "start":
                (_state, _error, _status, _pct, _since, _secs, _stepStart) = (upload ? UnityState.Uploading : UnityState.Building, null, null, upload ? 0 : -1, DateTime.Now, -1, t);
                if (upload) _buildCardDue = false;          // (Build and Upload: the upload's card says it)
                Log.Info($"unity: {(upload ? "uploading" : "building")} {_project ?? "?"}");
                break;
            case "progress":
                if (!upload) { if (status != null && status != _status) { _status = status; _changed = true; } return; }
                if (_state != UnityState.Uploading) (_state, _since, _stepStart) = (UnityState.Uploading, DateTime.Now, t);
                if (pct >= 0 && MathF.Abs(pct - _pct) < 0.005f && status == _status) return;
                if (pct >= 0) _pct = pct;
                if (status != null) _status = status;
                break;
            case "ok":
            case "error":
            {
                bool ok = state == "ok";
                double secs = double.IsFinite(_stepStart) && (was == (upload ? UnityState.Uploading : UnityState.Building)) ? t - _stepStart : -1;
                (_state, _error, _secs, _since, _status) = (upload ? (ok ? UnityState.Uploaded : UnityState.UploadFailed) : ok ? UnityState.Built : UnityState.BuildFailed,
                    ok ? null : error ?? "", secs, DateTime.Now, null);
                if (upload && ok) _pct = 1;
                _steps.Add(new UnityStep { At = DateTime.Now, Upload = upload, Ok = ok, Project = _project, Error = ok ? null : error, Secs = secs });
                if (_steps.Count > Keep) _steps.RemoveAt(0);
                if (!upload && ok) { _buildCardDue = true; _buildOkAt = t; }
                else Notes.Enqueue(new Note(_state, _project, _scene, _error, secs));
                Log.Info($"unity: {(upload ? "the upload" : "the build")} {(ok ? "is done" : "failed")}" + (secs >= 0 ? $" after {secs:0} s" : "") +
                         (ok ? "" : $": {Cut(error, 160)}"));
                break;
            }
        }
        _changed = true;
    }

    static string Text(ref Utf8JsonReader rd, int max)
    {
        if (rd.TokenType != JsonTokenType.String) return null;
        var s = rd.GetString();
        if (string.IsNullOrWhiteSpace(s)) return null;
        s = s.Replace('\r', ' ').Replace('\n', ' ').Trim();
        return s.Length > max ? s[..max] : s;
    }

    static string Cut(string s, int n) => s == null ? "-" : s.Length > n ? s[..n] + "..." : s;

    public void Dispose()
    {
        _stop = true;
        _wake.Set();
        Close();
    }
}

public sealed class UnityConfig
{
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public bool? Alerts { get; set; }        // the cards (null = never switched: on)
}
