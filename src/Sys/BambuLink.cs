using System;
using System.Buffers.Binary;
using System.Buffers.Text;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;
using System.Threading;

namespace Orbit;

// A Bambu Lab printer on the LAN (Erik 11-28: "3D-nyomtató widget" - his A1 mini): what the printer widget shows. Read only: Orbit asks
// the printer for its status (pushall) and never sends it a command.
//  - found: the printers' own announcements (SSDP NOTIFY on UDP 2021, every few seconds: the IP, the serial, the model, the firmware) -
//    listened to, nothing sent
//  - its status: the printer's own MQTT broker (TLS on 8883, user "bblp", the access code from the printer's screen as the password),
//    the topic device/<serial>/report; the printer sends changes, merged here; a full report asked at the start and every 5 minutes
//  - its camera (A1, A1 mini, P1): TLS on 6000, the access code in its 80-byte hello, then JPEG frames - only while the widget's picture
//    is in view (WantCamera), one decoded a second at most
// The access code: typed in the desktop window (SettingsWindow.AskPrinterDialog), kept DPAPI-protected for this Windows user
// (PrinterConfig.Code), unprotected only for the moment a connection is made - never a string, never logged. The printer's TLS
// certificate is remembered at the first connection (PrinterConfig.Pin): a printer answering with another one is not given the code.
public enum PrinterState { Unknown, NoPrinter, NoCode, Connecting, Refused, Offline, Idle, Preparing, Printing, Paused, Finished, Failed, Cancelled }

// the camera: not wanted; this model's camera is not one Orbit reads (X1, H2D: RTSP); connecting; frames coming; the printer sent no
// picture (its camera off, or its LAN liveview); no connection
public enum PrinterCamera { Off, Unsupported, Connecting, Live, NoPicture, Failed }

public sealed class PrinterReport
{
    public int Seq, TextSeq;                // TextSeq: changed only when something the texts show did (not for a camera frame)
    public PrinterState State;
    public bool PinChanged;                 // Refused because the printer's certificate is not the one remembered
    public string Model, ModelCode, Ip, Serial, Firmware;     // "A1 mini", "N1"
    public string Pin;                      // the connection's certificate (the app remembers the first)
    public string Job;                      // the print's name (its plate / file, no extension)
    public int Percent = -1, Remaining = -1, Layer = -1, Layers = -1;     // %, minutes left
    public int Stage = -1;                  // the printer's stage (stg_cur: BambuLink.StageName)
    public int Speed = -1;                  // 1 silent, 2 standard, 3 sport, 4 ludicrous
    public int Error;                       // print_error (0: none)
    public int Hms;                         // its HMS warnings now (Info ones not counted)
    public string HmsCode;                  // the most serious one: "0300-0100-0001-0007"
    public int Signal = int.MinValue;       // Wi-Fi, dBm
    public uint Filament;                   // the loaded filament's colour (0xAARRGGBB; 0: not known)
    public string FilamentType;             // "PLA"
    public double Nozzle = double.NaN, NozzleTarget = double.NaN, Bed = double.NaN, BedTarget = double.NaN;
    public DateTime Started = DateTime.MinValue, Ended = DateTime.MinValue, ReadyAt = DateTime.MinValue;
    public bool StartGuessed;               // Started is when Orbit first saw it printing (the printer did not say)
    public PrinterCamera Camera;
    public uint[] Frame;                    // the newest picture (premultiplied BGRA, FrameW x FrameH; null: none)
    public int FrameW, FrameH, FrameSeq;

    public bool Active => State is PrinterState.Preparing or PrinterState.Printing or PrinterState.Paused;

    static int _fakeSeq;

    // the tools' (PrinterTest.cs): a made-up report, nothing read (each one's words its own: TextSeq)
    public static PrinterReport Fake(PrinterState state, int percent = 45, int remaining = 72, string job = "Benchy", int layer = 45, int layers = 120)
    {
        bool active = state is PrinterState.Preparing or PrinterState.Printing or PrinterState.Paused;
        bool done = state is PrinterState.Finished or PrinterState.Failed or PrinterState.Cancelled;
        var at = new DateTime(2026, 11, 28, 20, 28, 0);
        return new PrinterReport
        {
            Seq = Interlocked.Increment(ref _fakeSeq), TextSeq = _fakeSeq, State = state, Model = "A1 mini", ModelCode = "N1", Ip = "192.168.1.105", Serial = "0309TEST0000000", Firmware = "01.09.00.00",
            Job = state >= PrinterState.Idle && state != PrinterState.Idle ? job : null,
            Percent = active ? percent : state == PrinterState.Finished ? 100 : -1, Remaining = active ? remaining : -1,
            Layer = active ? layer : -1, Layers = active || done ? layers : -1, Stage = state == PrinterState.Preparing ? 2 : state == PrinterState.Paused ? 16 : 0,
            Speed = 2, Error = state == PrinterState.Failed ? 0x0300_8003 : state == PrinterState.Cancelled ? BambuLink.CancelledError : 0,
            Signal = -48, Filament = 0xFFF2A33A, FilamentType = "PLA",
            Nozzle = state is PrinterState.Printing or PrinterState.Preparing ? 218.6 : 31.4, NozzleTarget = state is PrinterState.Printing or PrinterState.Preparing ? 220 : 0,
            Bed = state is PrinterState.Printing or PrinterState.Preparing ? 59.8 : 27.1, BedTarget = state is PrinterState.Printing or PrinterState.Preparing ? 60 : 0,
            Started = active || done ? at : DateTime.MinValue, Ended = done ? at.AddMinutes(84) : DateTime.MinValue,
            ReadyAt = active ? at.AddMinutes(12 + remaining) : DateTime.MinValue,
            Camera = PrinterCamera.Off,
        };
    }
}

public sealed class BambuLink : IDisposable
{
    public const string Kind = "printer";
    public const int MqttPort = 8883, CameraPort = 6000, SsdpPort = 2021;
    public const int CancelledError = 0x0300_400C;       // print_error: "the print was cancelled" (FAILED with it: cancelled)
    const double LookFor = 8;                            // s: no printer heard of yet - looking
    const double PingEvery = 30, PushEvery = 300;        // s: MQTT's keep-alive (60) and a full report
    const double QuietMax = 75;                          // s: nothing came (not even a ping's answer) - the connection is dead
    const double CameraGrace = 3;                        // s: the picture out of view before the camera is let go
    const int FrameW = 640, FrameH = 360;                // the decoded picture at most (the printers' are 16:9)
    const double DecodeEvery = 1;                        // s: a frame decoded at most this often (the rest read and dropped)
    const double SeenGap = 15 * 60;                      // s: a print's end seen after a gap this long is no card (when did it end?)

    // the cards: on with a printer widget on a page unless switched off in its opened view (null = never switched)
    public static bool AlertsOn(Config c) => c.Printer?.Alerts ?? true;

    // a print's end or pause (made on the link's thread, shown on the app's)
    public readonly record struct Note(PrinterState State, string Job, TimeSpan Took, bool TookGuessed, int Error, string Hms, int Stage);
    public readonly ConcurrentQueue<Note> Notes = new();

    // the tools point these elsewhere (loopback servers of their own)
    public int PortMqtt = MqttPort, PortCamera = CameraPort, PortSsdp = SsdpPort;
    public bool LoopbackOk;                              // 127.0.0.1 accepted as a printer (only the tools)
    public bool SsdpOff;                                 // no listening (the tools: their own announcements come through Announce)

    readonly AutoResetEvent _wake = new(false);
    readonly object _lock = new();
    Thread _thread;
    volatile bool _stop, _active, _wantCamera;
    PrinterReport _pub;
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
                _thread = new Thread(Run) { IsBackground = true, Name = "printer", Priority = ThreadPriority.BelowNormal };
                _thread.Start();
            }
            _wake.Set();
        }
    }

    // the widget's picture is in view (the app, every update): the camera runs while it is, and CameraGrace after
    public bool WantCamera
    {
        get => _wantCamera;
        set { if (value != _wantCamera) { _wantCamera = value; _wake.Set(); } }
    }

    // the newest report (null: none yet, or switched off); a new one only when something changed
    public PrinterReport Report => Volatile.Read(ref _pub);

    // the printer set (the app, every update: the config's - only a change is taken)
    sealed record Target(string Ip, string Serial, string Model, string Code, string Pin);
    static readonly Target NoTarget = new(null, null, null, null, null);
    Target _want = NoTarget;

    public void Use(string ip, string serial, string model, string code, string pin)
    {
        var w = Volatile.Read(ref _want);
        if (w.Ip == ip && w.Serial == serial && w.Model == model && w.Code == code && w.Pin == pin) return;
        Volatile.Write(ref _want, new Target(ip, serial, model, code, pin));
        _wake.Set();
    }

    // ---- the access code, protected for this Windows user (its own entropy: not the bulb's key) ----

    static readonly byte[] Entropy = Encoding.ASCII.GetBytes("OrbitOverlay.BambuAccessCode.v1");

    public static string Protect(ReadOnlySpan<byte> code)
    {
        var b = code.ToArray();
        try { return Convert.ToBase64String(ProtectedData.Protect(b, Entropy, DataProtectionScope.CurrentUser)); }
        finally { Array.Clear(b); }
    }

    // null: none, or not this Windows user's
    public static byte[] Unprotect(string kept)
    {
        if (string.IsNullOrEmpty(kept)) return null;
        try { return ProtectedData.Unprotect(Convert.FromBase64String(kept), Entropy, DataProtectionScope.CurrentUser); }
        catch (Exception e) when (e is CryptographicException or FormatException) { return null; }
    }

    // a typed code that can be one (1-32 printable ASCII; the printers show 8 characters)
    public static bool CodeOk(ReadOnlySpan<char> c)
    {
        if (c.Length is < 1 or > 32) return false;
        foreach (char ch in c) if (ch is < '!' or > '~') return false;
        return true;
    }

    // ---- the models ----

    public static string ModelName(string code) => code switch
    {
        "N1" => "A1 mini", "N2S" => "A1", "C11" => "P1P", "C12" => "P1S", "BL-P001" => "X1 Carbon", "BL-P002" => "X1", "C13" => "X1E",
        "O1D" => "H2D", null or "" => null, _ => "Bambu Lab",
    };

    // the camera on port 6000 (the others stream RTSP)
    public static bool CameraOn6000(string code) => code is null or "N1" or "N2S" or "C11" or "C12";

    // the printer's stage (stg_cur) in words - the ones that say something (English; the widget translates)
    public static string StageName(int stage) => stage switch
    {
        1 => "Leveling the bed", 2 => "Heating the bed", 4 => "Changing the filament", 6 => "The filament ran out",
        7 => "Heating the nozzle", 8 => "Calibrating extrusion", 9 => "Scanning the bed", 10 => "Checking the first layer",
        13 => "Homing", 14 => "Cleaning the nozzle", 16 => "Paused on the printer", 19 => "Calibrating the flow",
        20 => "Nozzle temperature problem", 21 => "Bed temperature problem", 22 => "Unloading the filament", 24 => "Loading the filament",
        25 => "Calibrating the motors",
        _ => null,
    };

    public static string ErrorText(int e) => e == 0 ? null : $"{(uint)e >> 16:X4}-{(uint)e & 0xFFFF:X4}";

    static string Short(string serial) => serial == null ? "-" : serial.Length <= 6 ? "..." : serial[..3] + "..." + serial[^3..];

    // ================= the thread =================

    void Run()
    {
        bool paused = true;
        while (!_stop)
        {
            if (!_active)
            {
                if (!paused) { Pause(); paused = true; }
                _wake.WaitOne();
                continue;
            }
            if (paused) { paused = false; Resume(); }
            try { Step(Clock.Now); }
            catch (Exception e) { Log.Info("printer: " + e.GetType().Name + ": " + e.Message); }
            _wake.WaitOne(250);
        }
        Pause();
    }

    double _resumedAt;

    void Resume()
    {
        _resumedAt = Clock.Now;
        (_retryAt, _fails, _end, _endFor, _camRetryAt) = (0, 0, End.None, null, 0);
        _publishedKey = default;
        Log.Info("printer: watching");
    }

    void Pause()
    {
        CloseMqtt("not watched");
        CloseCamera();
        _ssdp?.Dispose();
        _ssdp = null;
        Volatile.Write(ref _pub, null);
    }

    // ---- what the printers announce ----

    sealed class Seen { public string Serial, Ip, Model, Firmware; public double At; }
    readonly Dictionary<string, Seen> _seen = new();
    Socket _ssdp;
    double _ssdpAt = -1;
    readonly byte[] _udp = new byte[2048];

    void ReadSsdp(double t)
    {
        if (SsdpOff) return;
        if (_ssdp == null)
        {
            if (_ssdpAt >= 0 && t < _ssdpAt) return;
            _ssdpAt = t + 30;
            try
            {
                var s = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
                s.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
                s.Bind(new IPEndPoint(IPAddress.Any, PortSsdp));
                s.Blocking = false;
                _ssdp = s;
            }
            catch (SocketException e) { Log.Info($"printer: can't listen for printers on UDP {PortSsdp} ({e.SocketErrorCode})"); return; }
        }
        EndPoint from = new IPEndPoint(IPAddress.Any, 0);
        for (int i = 0; i < 32 && _ssdp.Available > 0; i++)
        {
            int n;
            try { n = _ssdp.ReceiveFrom(_udp, ref from); }
            catch (SocketException) { break; }
            Announce(_udp.AsSpan(0, n), ((IPEndPoint)from).Address, t);
        }
        // a printer not heard of for 10 minutes is forgotten (it is off, or gone)
        if (_seen.Count > 0)
        {
            string old = null;
            foreach (var kv in _seen) if (t - kv.Value.At > 600) old = kv.Key;
            if (old != null) _seen.Remove(old);
        }
    }

    // one announcement (also the tools'): a Bambu printer's NOTIFY - its USN (the serial), Location (its IP), its model and firmware
    internal void Announce(ReadOnlySpan<byte> data, IPAddress from, double t)
    {
        if (data.IndexOf("bambu"u8) < 0) return;
        string serial = null, ip = null, model = null, fw = null;
        foreach (var raw in Encoding.ASCII.GetString(data).Split('\n'))
        {
            var line = raw.Trim();
            int c = line.IndexOf(':');
            if (c <= 0) continue;
            string k = line[..c].Trim(), v = line[(c + 1)..].Trim();
            if (v.Length == 0 || v.Length > 64) continue;
            if (k.Equals("USN", StringComparison.OrdinalIgnoreCase)) serial = v;
            else if (k.Equals("Location", StringComparison.OrdinalIgnoreCase)) ip = v;
            else if (k.Equals("DevModel.bambu.com", StringComparison.OrdinalIgnoreCase)) model = v;
            else if (k.Equals("DevVersion.bambu.com", StringComparison.OrdinalIgnoreCase)) fw = v;
        }
        if (serial == null || !IPAddress.TryParse(ip ?? "", out var addr)) addr = from;
        if (serial == null || addr == null || !Lan(addr)) return;
        foreach (char ch in serial) if (!char.IsAsciiLetterOrDigit(ch)) return;
        if (!_seen.TryGetValue(serial, out var s))
        {
            _seen[serial] = s = new Seen { Serial = serial };
            Log.Info($"printer: found {ModelName(model) ?? "a Bambu printer"} {Short(serial)} at {addr} (firmware {fw ?? "?"})");
        }
        else if (s.Ip != addr.ToString()) Log.Info($"printer: {Short(serial)} is at {addr} now");
        (s.Ip, s.Model, s.Firmware, s.At) = (addr.ToString(), model ?? s.Model, fw ?? s.Firmware, t);
    }

    // the tools': the printers heard of (only on a link not running: its thread owns them)
    internal (string serial, string ip, string model, string fw)[] FoundForTest()
    {
        var a = new (string, string, string, string)[_seen.Count];
        int i = 0;
        foreach (var s in _seen.Values) a[i++] = (s.Serial, s.Ip, s.Model, s.Firmware);
        return a;
    }

    // a printer's address: the LAN's own (and the tools' loopback)
    bool Lan(IPAddress a)
    {
        if (a.AddressFamily != AddressFamily.InterNetwork) return false;
        var b = a.GetAddressBytes();
        return b[0] == 10 || b[0] == 172 && b[1] is >= 16 and <= 31 || b[0] == 192 && b[1] == 168 || b[0] == 169 && b[1] == 254 || LoopbackOk && b[0] == 127;
    }

    // ---- the connection ----

    enum End { None, Refused, PinChanged, Offline }
    Mqtt _mq;
    double _retryAt;
    int _fails;
    bool _everConnected;
    End _end;
    Target _endFor;                         // the target the connection ended with (Refused / PinChanged: tried again only for another)
    Live _live = new();                     // (under _lock)
    string _liveFor;                        // whose it is (a serial)

    void Step(double t)
    {
        var want = Volatile.Read(ref _want);
        // the printers' announcements: listened to only to find one - none set, or the one set not answering (DHCP gave it another
        // address?). A socket listening on the LAN is what Windows' firewall asks about: with the address typed in it never asks
        if (want.Ip == null || _fails >= 2 || _ssdp != null) ReadSsdp(t);
        // the printer: the one set (its serial) - where it announces itself now; none set: the first announcing
        string serial = want.Serial, ip = want.Ip, model = want.Model, fw = null;
        Seen seen = null;
        if (serial != null) _seen.TryGetValue(serial, out seen);
        else foreach (var s in _seen.Values) if (seen == null || string.CompareOrdinal(s.Serial, seen.Serial) < 0) seen = s;
        if (seen != null) (serial, ip, model, fw) = (seen.Serial, seen.Ip, seen.Model ?? model, seen.Firmware);
        bool addrOk = ip != null && IPAddress.TryParse(ip, out var addr) && Lan(addr);
        serial ??= _mq?.Ip == ip ? _mq.Serial : null;            // (learnt from the printer's certificate)
        PrinterState conn;
        if (!addrOk) { CloseMqtt("no printer"); conn = t - _resumedAt < LookFor ? PrinterState.Unknown : PrinterState.NoPrinter; }
        else if (want.Code == null) { CloseMqtt("no access code"); conn = PrinterState.NoCode; }
        else
        {
            if (_endFor != null && !ReferenceEquals(_endFor, want)) { (_end, _endFor, _fails, _retryAt) = (End.None, null, 0, 0); }
            // another printer, address or code (not the certificate's remembering: the connection's own check says when it is not the
            // printer's - closing it here, mid-handshake, would only start the next one)
            if (_mq != null && (_mq.Ip != ip || want.Serial != null && _mq.Serial != want.Serial || _mq.For.Code != want.Code))
            {
                CloseMqtt("the printer set changed");
                _retryAt = 0;
            }
            if (_mq is { Ended: true })
            {
                var m = _mq;
                _mq = null;
                _fails++;
                _end = m.Rc is 4 or 5 ? End.Refused : m.PinBad ? End.PinChanged : End.Offline;
                if (_end != End.Offline) _endFor = want;
                _retryAt = t + (_end == End.Refused ? 600 : _end == End.PinChanged ? double.PositiveInfinity : Math.Min(60, 2 * Math.Pow(2, Math.Min(_fails - 1, 5))));
                Log.Info($"printer: {(_end == End.Refused ? $"the access code was refused (CONNACK {m.Rc})" : _end == End.PinChanged ? "the printer's certificate is not the one remembered - not connecting" : "no connection: " + m.Why)}" +
                         (_end == End.Offline ? $" - again in {_retryAt - t:0} s" : ""));
            }
            if (_mq == null && t >= _retryAt)
            {
                var code = Unprotect(want.Code);
                if (code == null) { conn = PrinterState.NoCode; goto publish; }
                if (_liveFor != (serial ?? ip))
                {
                    lock (_lock) _live = new Live();          // another printer: nothing of the last one's
                    _liveFor = serial ?? ip;
                }
                _mq = new Mqtt(this, ip, serial, want, PortMqtt);
                _mq.Start(code);                // (the thread clears the code once it has sent it)
            }
            if (_mq is { Connected: true })
            {
                _everConnected = true;
                if (_fails > 0) Log.Info($"printer: connected to {Short(serial)} at {ip}");
                (_fails, _end, _endFor) = (0, End.None, null);
                if (t - _mq.PingAt >= PingEvery) _mq.Ping(t);
                if (t - _mq.PushAt >= PushEvery) _mq.PushAll(t);
                if (t - _mq.RxAt > QuietMax) _mq.Close("nothing came for " + QuietMax + " s");
            }
            conn = _end == End.Refused || _end == End.PinChanged ? PrinterState.Refused
                : _mq is { Connected: true } ? PrinterState.Unknown              // (the printer's own state)
                : _fails >= 2 || _everConnected && _fails >= 1 ? PrinterState.Offline : PrinterState.Connecting;
        }
        publish:
        Camera(t, model);
        Publish(t, conn, serial, ip, model, fw);
    }

    void CloseMqtt(string why)
    {
        if (_mq == null) return;
        _mq.Close(why);
        _mq = null;
    }

    // ---- the camera ----

    Cam _cam;
    double _camRetryAt, _camWantAt = double.NegativeInfinity;
    PrinterCamera _camState;

    // the camera while its picture is wanted (and CameraGrace after) and the printer is connected; a camera that ended: again in 3 s
    // after frames (the last picture kept meanwhile), in 20 s when it gave none
    void Camera(double t, string model)
    {
        if (_wantCamera) _camWantAt = t;
        bool wanted = t - _camWantAt <= CameraGrace, can = _mq is { Connected: true } && CameraOn6000(model);
        if (_cam is { Ended: true })
        {
            var c = _cam;
            _cam = null;
            _camState = c.Frames > 0 ? PrinterCamera.Connecting : c.Opened ? PrinterCamera.NoPicture : PrinterCamera.Failed;
            _camRetryAt = t + (c.Frames > 0 ? 3 : 20);
            Log.Info($"printer: the camera stopped after {c.Frames} frames: {c.Why}");
            if (c.Frames == 0) DropFrame();
        }
        if (wanted && can && _cam == null && t >= _camRetryAt)
        {
            var code = Unprotect(Volatile.Read(ref _want).Code);
            if (code != null)
            {
                _cam = new Cam(this, _mq.Ip, PortCamera);
                _cam.Start(code);
            }
        }
        if ((!wanted || !can) && _cam != null) CloseCamera();
        _camState = !wanted ? PrinterCamera.Off
            : !CameraOn6000(model) ? PrinterCamera.Unsupported
            : _cam is { Frames: > 0 } ? PrinterCamera.Live
            : _camState is PrinterCamera.NoPicture or PrinterCamera.Failed ? _camState          // (till a try gives a picture)
            : PrinterCamera.Connecting;
        if (_camState == PrinterCamera.Off) { DropFrame(); _camRetryAt = 0; }
    }

    void CloseCamera()
    {
        if (_cam == null) return;
        _cam.Close("not in view");
        _cam = null;
        DropFrame();
    }

    uint[] _frame;
    int _frameW, _frameH, _frameSeq;
    // three pictures in turn: the one published, the one before it (perhaps still being copied to the GPU), the one written
    readonly uint[][] _camPx = new uint[3][];
    int _camNext;

    void DropFrame()
    {
        lock (_lock) _frame = null;
    }

    // a decoded frame (the camera's thread)
    void OnFrame(uint[] px, int w, int h)
    {
        lock (_lock) { (_frame, _frameW, _frameH) = (px, w, h); _frameSeq++; }
        _wake.Set();
    }

    // ================= the report =================

    // the printer's state merged from its reports (the MQTT thread writes it, under _lock)
    sealed class Live
    {
        public bool Any;
        public string Gcode, Job;
        public int Percent = -1, Remaining = -1, Layer = -1, Layers = -1, Stage = -1, Speed = -1, Error, Signal = int.MinValue, TrayNow = -1;
        public double Nozzle = double.NaN, NozzleT = double.NaN, Bed = double.NaN, BedT = double.NaN;
        public long StartUnix;
        public int Hms;
        public uint HmsAttr, HmsCode;
        public readonly uint[] TrayColor = new uint[17];          // 0-15 the AMS's slots, 16 the spool outside
        public readonly string[] TrayType = new string[17];
    }

    readonly record struct Key(PrinterState State, bool PinChanged, string Model, string Ip, string Serial, string Fw, string Pin, string Job,
        int Percent, int Remaining, int Layer, int Layers, int Stage, int Speed, int Error, int Hms, uint HmsAttr, uint HmsCode, int Signal,
        uint Filament, string FilamentType, int Nozzle, int NozzleT, int Bed, int BedT, PrinterCamera Camera, long Started, long Ended);
    Key _publishedKey;
    int _publishedFrame = -1;
    PrinterState _lastReal = PrinterState.Unknown;
    double _lastRealAt = double.NegativeInfinity;
    DateTime _started = DateTime.MinValue, _ended = DateTime.MinValue, _readyAt = DateTime.MinValue;
    bool _startGuessed;
    int _readyFor = -2;

    static int Deg(double v) => double.IsFinite(v) ? (int)Math.Round(v) : int.MinValue;

    void Publish(double t, PrinterState conn, string serial, string ip, string model, string fw)
    {
        PrinterState state = conn;
        string job; int percent, remaining, layer, layers, stage, speed, error, signal, hms, trayNow; uint hmsAttr, hmsCode, filament = 0; string ftype = null;
        double nozzle, nozzleT, bed, bedT; long startUnix; uint[] frame; int fw2, fh2, fseq;
        lock (_lock)
        {
            var l = _live;
            if (conn == PrinterState.Unknown && _mq is { Connected: true }) state = l.Any ? StateOf(l.Gcode, l.Error) : PrinterState.Connecting;
            (job, percent, remaining, layer, layers, stage, speed, error, signal) = (l.Job, l.Percent, l.Remaining, l.Layer, l.Layers, l.Stage, l.Speed, l.Error, l.Signal);
            (hms, hmsAttr, hmsCode, trayNow, nozzle, nozzleT, bed, bedT, startUnix) = (l.Hms, l.HmsAttr, l.HmsCode, l.TrayNow, l.Nozzle, l.NozzleT, l.Bed, l.BedT, l.StartUnix);
            // the filament loaded: the AMS's slot printing from; the spool outside (254), or no AMS: that one
            int slot = trayNow is >= 0 and < 16 ? trayNow : 16;
            if (trayNow != 255) { filament = l.TrayColor[slot]; ftype = l.TrayType[slot]; }
            (frame, fw2, fh2, fseq) = (_frame, _frameW, _frameH, _frameSeq);
        }
        bool real = state >= PrinterState.Idle;
        // a print's start, end and pause - only ones Orbit saw happen: the first report after Orbit started (or after the widget was not
        // watched, or a connection lost for more than SeenGap) is no event
        if (real)
        {
            bool wasActive = _lastReal is PrinterState.Preparing or PrinterState.Printing or PrinterState.Paused && t - _lastRealAt < SeenGap;
            bool active = state is PrinterState.Preparing or PrinterState.Printing or PrinterState.Paused;
            bool over = state is PrinterState.Finished or PrinterState.Failed or PrinterState.Cancelled;
            if (state != _lastReal)
            {
                if (active && !wasActive)
                {
                    _startGuessed = startUnix <= 0;
                    _started = startUnix > 0 ? DateTimeOffset.FromUnixTimeSeconds(startUnix).LocalDateTime : DateTime.Now;
                    _ended = DateTime.MinValue;
                    if (_lastReal != PrinterState.Unknown) Log.Info($"printer: a print started{(job != null ? "" : " (no name yet)")}");
                }
                if (over && wasActive)
                {
                    _ended = DateTime.Now;
                    var took = _started != DateTime.MinValue ? _ended - _started : TimeSpan.Zero;
                    Notes.Enqueue(new Note(state, job, took, _startGuessed, error, HmsText(hmsAttr, hmsCode, hms), stage));
                    Log.Info($"printer: the print {(state == PrinterState.Finished ? "finished" : state == PrinterState.Cancelled ? "was cancelled" : "failed (" + ErrorText(error) + ")")}" +
                             (took > TimeSpan.Zero ? $" after {took.TotalMinutes:0} min" : ""));
                }
                if (state == PrinterState.Paused && _lastReal is PrinterState.Preparing or PrinterState.Printing && wasActive)
                {
                    Notes.Enqueue(new Note(state, job, TimeSpan.Zero, false, error, HmsText(hmsAttr, hmsCode, hms), stage));
                    Log.Info($"printer: the print paused (stage {stage}{(hms > 0 ? ", HMS " + HmsText(hmsAttr, hmsCode, hms) : "")})");
                }
                if (state == PrinterState.Idle) (_started, _ended) = (DateTime.MinValue, DateTime.MinValue);
                _lastReal = state;
            }
            _lastRealAt = t;
            if (!active && !over) _readyFor = -2;
        }
        bool printing = state is PrinterState.Preparing or PrinterState.Printing or PrinterState.Paused;
        // when it will be done: now + what is left, made again only when the minutes left change
        if (!printing || remaining < 0) (_readyAt, _readyFor) = (DateTime.MinValue, -2);
        else if (remaining != _readyFor)
        {
            var now = DateTime.Now;
            _readyAt = new DateTime(now.Year, now.Month, now.Day, now.Hour, now.Minute, 0, now.Kind).AddMinutes(remaining + (now.Second >= 30 ? 1 : 0));
            _readyFor = remaining;
        }
        if (state < PrinterState.Idle)
        {
            // not talking to it: nothing of the printer's own (its last words would be stale)
            (job, percent, remaining, layer, layers, stage, error, hms) = (null, -1, -1, -1, -1, -1, 0, 0);
            (nozzle, nozzleT, bed, bedT, filament, ftype) = (double.NaN, double.NaN, double.NaN, double.NaN, 0, null);
        }
        else if (state == PrinterState.Finished && percent < 0) percent = 100;
        var camera = _camState;
        if (camera == PrinterCamera.Off || state < PrinterState.Idle) frame = null;
        var key = new Key(state, _end == End.PinChanged, ModelName(model), ip, serial, fw, _mq?.CertPin, job, percent, remaining, layer, layers, stage,
            speed, error, hms, hmsAttr, hmsCode, signal, filament, ftype, Deg(nozzle), Deg(nozzleT), Deg(bed), Deg(bedT), camera,
            _started.Ticks, _ended.Ticks);
        int frameNow = frame == null ? -1 : fseq;
        if (key == _publishedKey && frameNow == _publishedFrame && Volatile.Read(ref _pub) != null) return;
        if (key != _publishedKey) _textSeq++;
        _publishedKey = key;
        _publishedFrame = frameNow;
        Volatile.Write(ref _pub, new PrinterReport
        {
            Seq = ++_seq, TextSeq = _textSeq, State = state, PinChanged = key.PinChanged, Model = key.Model, ModelCode = model, Ip = ip, Serial = serial,
            Firmware = fw, Pin = key.Pin, Job = job, Percent = percent, Remaining = remaining, Layer = layer, Layers = layers, Stage = stage, Speed = speed,
            Error = error, Hms = hms, HmsCode = hms > 0 ? HmsText(hmsAttr, hmsCode, hms) : null, Signal = signal, Filament = filament, FilamentType = ftype,
            Nozzle = nozzle, NozzleTarget = nozzleT, Bed = bed, BedTarget = bedT, Started = _started, Ended = _ended, ReadyAt = _readyAt,
            StartGuessed = _startGuessed, Camera = camera, Frame = frame, FrameW = frame == null ? 0 : fw2, FrameH = frame == null ? 0 : fh2, FrameSeq = frameNow,
        });
    }

    static string HmsText(uint attr, uint code, int count) =>
        count <= 0 ? null : $"{attr >> 16:X4}-{attr & 0xFFFF:X4}-{code >> 16:X4}-{code & 0xFFFF:X4}";

    // the printer's gcode_state (FAILED with print_error "cancelled": the print was cancelled)
    internal static PrinterState StateOf(string gcode, int error) => gcode switch
    {
        "IDLE" => PrinterState.Idle, "PREPARE" or "SLICING" or "INIT" => PrinterState.Preparing, "RUNNING" => PrinterState.Printing,
        "PAUSE" => PrinterState.Paused, "FINISH" => PrinterState.Finished,
        "FAILED" => error == CancelledError ? PrinterState.Cancelled : PrinterState.Failed,
        _ => PrinterState.Idle,
    };

    // ---- a report's JSON: {"print": {...}} - only the fields the widget shows, merged into what came before (no allocation but a
    // name, a filament type or the AMS's part when one of them comes) ----

    internal void Merge(ReadOnlySpan<byte> json)
    {
        lock (_lock) MergeInto(_live, json);
        _wake.Set();
    }

    static void MergeInto(Live l, ReadOnlySpan<byte> json)
    {
        try
        {
            var rd = new Utf8JsonReader(json, new JsonReaderOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true, MaxDepth = 32 });
            if (!rd.Read() || rd.TokenType != JsonTokenType.StartObject) return;
            while (rd.Read() && rd.TokenType == JsonTokenType.PropertyName)
            {
                bool print = rd.ValueTextEquals("print"u8);
                if (!rd.Read()) return;
                if (print && rd.TokenType == JsonTokenType.StartObject) { Print(ref rd, l); l.Any = true; }
                else rd.Skip();
            }
        }
        catch (JsonException) { }
        catch (InvalidOperationException) { }
    }

    static void Print(ref Utf8JsonReader rd, Live l)
    {
        while (rd.Read() && rd.TokenType == JsonTokenType.PropertyName)
        {
            if (rd.ValueTextEquals("gcode_state"u8)) { rd.Read(); l.Gcode = Str(ref rd, l.Gcode); }
            else if (rd.ValueTextEquals("mc_percent"u8)) { rd.Read(); l.Percent = Int(ref rd, l.Percent); }
            else if (rd.ValueTextEquals("mc_remaining_time"u8)) { rd.Read(); l.Remaining = Int(ref rd, l.Remaining); }
            else if (rd.ValueTextEquals("layer_num"u8)) { rd.Read(); l.Layer = Int(ref rd, l.Layer); }
            else if (rd.ValueTextEquals("total_layer_num"u8)) { rd.Read(); l.Layers = Int(ref rd, l.Layers); }
            else if (rd.ValueTextEquals("stg_cur"u8)) { rd.Read(); l.Stage = Int(ref rd, l.Stage); }
            else if (rd.ValueTextEquals("spd_lvl"u8)) { rd.Read(); l.Speed = Int(ref rd, l.Speed); }
            else if (rd.ValueTextEquals("print_error"u8)) { rd.Read(); l.Error = Int(ref rd, l.Error); }
            else if (rd.ValueTextEquals("wifi_signal"u8)) { rd.Read(); l.Signal = Int(ref rd, l.Signal); }
            else if (rd.ValueTextEquals("nozzle_temper"u8)) { rd.Read(); l.Nozzle = Num(ref rd, l.Nozzle); }
            else if (rd.ValueTextEquals("nozzle_target_temper"u8)) { rd.Read(); l.NozzleT = Num(ref rd, l.NozzleT); }
            else if (rd.ValueTextEquals("bed_temper"u8)) { rd.Read(); l.Bed = Num(ref rd, l.Bed); }
            else if (rd.ValueTextEquals("bed_target_temper"u8)) { rd.Read(); l.BedT = Num(ref rd, l.BedT); }
            else if (rd.ValueTextEquals("gcode_start_time"u8)) { rd.Read(); l.StartUnix = Int(ref rd, (int)Math.Min(int.MaxValue, l.StartUnix)); }
            else if (rd.ValueTextEquals("subtask_name"u8)) { rd.Read(); l.Job = JobName(Str(ref rd, l.Job)); }
            else if (rd.ValueTextEquals("gcode_file"u8)) { rd.Read(); if (l.Job == null) l.Job = JobName(Str(ref rd, null)); else rd.Skip(); }
            else if (rd.ValueTextEquals("hms"u8)) { rd.Read(); Hms(ref rd, l); }
            else if (rd.ValueTextEquals("ams"u8)) { rd.Read(); Ams(ref rd, l); }
            else if (rd.ValueTextEquals("vt_tray"u8)) { rd.Read(); Tray(ref rd, l, 16); }
            else { rd.Read(); rd.Skip(); }
        }
    }

    // a print's name: the plate's / file's, without its folder and its .3mf / .gcode
    static string JobName(string s)
    {
        if (string.IsNullOrWhiteSpace(s)) return null;
        int slash = s.LastIndexOfAny(new[] { '/', '\\' });
        if (slash >= 0) s = s[(slash + 1)..];
        foreach (var ext in new[] { ".gcode.3mf", ".3mf", ".gcode" })
            if (s.EndsWith(ext, StringComparison.OrdinalIgnoreCase)) { s = s[..^ext.Length]; break; }
        s = s.Trim();
        return s.Length == 0 ? null : s.Length > 80 ? s[..80] : s;
    }

    // a string - the one kept when it is the same (no new string for a report that repeats it)
    static string Str(ref Utf8JsonReader rd, string kept)
    {
        if (rd.TokenType != JsonTokenType.String) { rd.Skip(); return kept; }
        if (kept != null && rd.ValueTextEquals(kept)) return kept;
        return rd.GetString();
    }

    // a number, also when it comes as a string ("-45dBm", "255")
    static int Int(ref Utf8JsonReader rd, int kept)
    {
        if (rd.TokenType == JsonTokenType.Number) return rd.TryGetInt64(out long v) ? (int)Math.Clamp(v, int.MinValue, int.MaxValue) : rd.TryGetDouble(out double d) ? (int)Math.Round(d) : kept;
        if (rd.TokenType == JsonTokenType.String && !rd.HasValueSequence && !rd.ValueIsEscaped)
        {
            var s = rd.ValueSpan;
            return Utf8Parser.TryParse(s, out long v, out int used) && used > 0 ? (int)Math.Clamp(v, int.MinValue, int.MaxValue) : kept;
        }
        rd.Skip();
        return kept;
    }

    static double Num(ref Utf8JsonReader rd, double kept)
    {
        if (rd.TokenType == JsonTokenType.Number) return rd.TryGetDouble(out double v) ? v : kept;
        if (rd.TokenType == JsonTokenType.String && !rd.HasValueSequence && !rd.ValueIsEscaped)
            return Utf8Parser.TryParse(rd.ValueSpan, out double v, out int used) && used > 0 ? v : kept;
        rd.Skip();
        return kept;
    }

    // HMS: [{"attr": .., "code": ..}, ...] - how many say more than Info (the code's top 16 bits: 1 fatal, 2 serious, 3 common, 4 info),
    // the most serious one kept
    static void Hms(ref Utf8JsonReader rd, Live l)
    {
        if (rd.TokenType != JsonTokenType.StartArray) { rd.Skip(); return; }
        int n = 0;
        uint bestAttr = 0, bestCode = 0, bestLevel = uint.MaxValue;
        while (rd.Read() && rd.TokenType != JsonTokenType.EndArray)
        {
            if (rd.TokenType != JsonTokenType.StartObject) { rd.Skip(); continue; }
            uint attr = 0, code = 0;
            while (rd.Read() && rd.TokenType == JsonTokenType.PropertyName)
            {
                bool a = rd.ValueTextEquals("attr"u8), c = rd.ValueTextEquals("code"u8);
                rd.Read();
                if ((a || c) && rd.TokenType == JsonTokenType.Number && rd.TryGetUInt32(out uint v)) { if (a) attr = v; else code = v; }
                else rd.Skip();
            }
            uint level = code >> 16;
            if (level is 0 or >= 4) continue;
            n++;
            if (level < bestLevel) (bestLevel, bestAttr, bestCode) = (level, attr, code);
        }
        (l.Hms, l.HmsAttr, l.HmsCode) = (n, bestAttr, bestCode);
    }

    // the AMS: {"ams": [{"id": "0", "tray": [{"id": "0", "tray_color": "F2A33AFF", "tray_type": "PLA"}, ...]}], "tray_now": "0"}
    static void Ams(ref Utf8JsonReader rd, Live l)
    {
        if (rd.TokenType != JsonTokenType.StartObject) { rd.Skip(); return; }
        while (rd.Read() && rd.TokenType == JsonTokenType.PropertyName)
        {
            if (rd.ValueTextEquals("tray_now"u8)) { rd.Read(); l.TrayNow = Int(ref rd, l.TrayNow); }
            else if (rd.ValueTextEquals("ams"u8))
            {
                rd.Read();
                if (rd.TokenType != JsonTokenType.StartArray) { rd.Skip(); continue; }
                while (rd.Read() && rd.TokenType != JsonTokenType.EndArray)
                {
                    if (rd.TokenType != JsonTokenType.StartObject) { rd.Skip(); continue; }
                    int unit = -1;
                    while (rd.Read() && rd.TokenType == JsonTokenType.PropertyName)
                    {
                        if (rd.ValueTextEquals("id"u8)) { rd.Read(); unit = Int(ref rd, -1); }
                        else if (rd.ValueTextEquals("tray"u8))
                        {
                            rd.Read();
                            if (rd.TokenType != JsonTokenType.StartArray) { rd.Skip(); continue; }
                            while (rd.Read() && rd.TokenType != JsonTokenType.EndArray) Tray(ref rd, l, unit is >= 0 and < 4 ? unit * 4 : -1);
                        }
                        else { rd.Read(); rd.Skip(); }
                    }
                }
            }
            else { rd.Read(); rd.Skip(); }
        }
    }

    // a slot: its colour and type (an AMS's tray: base its unit's first slot + its own id; the spool outside: 16)
    static void Tray(ref Utf8JsonReader rd, Live l, int slotBase)
    {
        if (rd.TokenType != JsonTokenType.StartObject) { rd.Skip(); return; }
        int id = -1;
        uint color = 0;
        bool hasColor = false;
        string type = null;
        bool hasType = false;
        while (rd.Read() && rd.TokenType == JsonTokenType.PropertyName)
        {
            if (rd.ValueTextEquals("id"u8)) { rd.Read(); id = Int(ref rd, -1); }
            else if (rd.ValueTextEquals("tray_color"u8))
            {
                rd.Read();
                if (rd.TokenType == JsonTokenType.String && !rd.ValueIsEscaped && rd.ValueSpan.Length == 8 &&
                    Utf8Parser.TryParse(rd.ValueSpan, out uint rgba, out _, 'X'))
                {
                    color = (rgba & 0xFF) << 24 | rgba >> 8;          // RRGGBBAA -> AARRGGBB
                    hasColor = true;
                }
                else rd.Skip();
            }
            else if (rd.ValueTextEquals("tray_type"u8))
            {
                rd.Read();
                if (rd.TokenType == JsonTokenType.String) { hasType = true; type = rd.ValueSpan.Length is > 0 and <= 16 ? rd.GetString() : null; }
                else rd.Skip();
            }
            else { rd.Read(); rd.Skip(); }
        }
        int slot = slotBase == 16 ? 16 : slotBase >= 0 && id is >= 0 and < 4 ? slotBase + id : -1;
        if (slot < 0) return;
        if (hasColor) l.TrayColor[slot] = color;
        if (hasType && l.TrayType[slot] != type) l.TrayType[slot] = string.IsNullOrEmpty(type) ? null : type;
    }

    // the tools' (PrinterTest.cs): a report merged into a state of their own, and what it gives
    internal static (PrinterState state, int percent, int remaining, int layer, int layers, double nozzle, double bed, string job, int hms, uint filament, string type, int signal)
        ParseForTest(params string[] jsons)
    {
        var l = new Live();
        foreach (var j in jsons) MergeInto(l, Encoding.UTF8.GetBytes(j));
        int slot = l.TrayNow is >= 0 and < 16 ? l.TrayNow : 16;
        return (l.Any ? StateOf(l.Gcode, l.Error) : PrinterState.Unknown, l.Percent, l.Remaining, l.Layer, l.Layers, l.Nozzle, l.Bed, l.Job, l.Hms,
            l.TrayNow == 255 ? 0 : l.TrayColor[slot], l.TrayNow == 255 ? null : l.TrayType[slot], l.Signal);
    }

    // a connection's certificate: the one remembered, or (none remembered yet) any - only on the LAN
    static string PinOf(X509Certificate cert) => cert == null ? null : Convert.ToHexString(cert.GetCertHash(HashAlgorithmName.SHA256));

    // the serial a printer's certificate is issued to (its subject's CN), when it looks like one
    static string SerialOf(X509Certificate cert)
    {
        try
        {
            using var c = new X509Certificate2(cert);
            string cn = c.GetNameInfo(X509NameType.SimpleName, false);
            if (cn is not { Length: >= 8 and <= 24 }) return null;
            foreach (char ch in cn) if (!char.IsAsciiLetterOrDigit(ch)) return null;
            return cn;
        }
        catch (CryptographicException) { return null; }
    }

    static SslStream Tls(TcpClient tcp, string host, Func<X509Certificate, bool> accept)
    {
        var ssl = new SslStream(tcp.GetStream(), false, (_, cert, _, _) => accept(cert));
        ssl.AuthenticateAsClient(new SslClientAuthenticationOptions { TargetHost = host, CertificateRevocationCheckMode = X509RevocationMode.NoCheck });
        return ssl;
    }

    static TcpClient Dial(string ip, int port, int timeoutMs)
    {
        var tcp = new TcpClient(AddressFamily.InterNetwork) { NoDelay = true, ReceiveTimeout = timeoutMs, SendTimeout = timeoutMs };
        try
        {
            using var cts = new CancellationTokenSource(timeoutMs);
            tcp.ConnectAsync(IPAddress.Parse(ip), port, cts.Token).AsTask().GetAwaiter().GetResult();
            return tcp;
        }
        catch
        {
            tcp.Dispose();
            throw;
        }
    }

    static void ReadAll(Stream s, byte[] b, int n)
    {
        int got = 0;
        while (got < n)
        {
            int k = s.Read(b, got, n - got);
            if (k <= 0) throw new EndOfStreamException("closed");
            got += k;
        }
    }

    // ================= MQTT 3.1.1, the little of it a printer needs: CONNECT, SUBSCRIBE, PUBLISH (QoS 0), PING =================

    sealed class Mqtt
    {
        readonly BambuLink _o;
        public readonly string Ip;
        public volatile string Serial;                 // the one given, else the printer certificate's (its CN)
        public readonly Target For;
        readonly int _port;
        byte[] _report, _request;
        readonly object _wl = new();
        TcpClient _tcp;
        SslStream _ssl;
        volatile bool _connected, _ended, _closed;
        public volatile int Rc = -1;
        public volatile bool PinBad;
        public string Why = "?", CertPin;
        public double PingAt, PushAt, RxAt;

        public Mqtt(BambuLink o, string ip, string serial, Target t, int port)
        {
            (_o, Ip, Serial, For, _port) = (o, ip, serial, t, port);
            PingAt = PushAt = RxAt = Clock.Now;
        }

        public bool Connected => _connected && !_ended;
        public bool Ended => _ended;

        public void Start(byte[] code) => new Thread(() => Run(code)) { IsBackground = true, Name = "printer mqtt", Priority = ThreadPriority.BelowNormal }.Start();

        void Run(byte[] code)
        {
            try
            {
                try
                {
                    _tcp = Dial(Ip, _port, 5000);
                    if (_closed) return;
                    string want = For.Pin;
                    string cn = null;
                    _ssl = Tls(_tcp, Ip, cert =>
                    {
                        CertPin = PinOf(cert);
                        if (want != null && !string.Equals(want, CertPin, StringComparison.OrdinalIgnoreCase)) { PinBad = true; return false; }
                        cn = SerialOf(cert);
                        return true;
                    });
                    // no serial given: the printer's own (a Bambu printer's certificate is issued to its serial)
                    Serial ??= cn;
                    if (Serial == null) { Why = "no serial (none given, none in the printer's certificate)"; return; }
                    _report = Encoding.ASCII.GetBytes($"device/{Serial}/report");
                    _request = Encoding.ASCII.GetBytes($"device/{Serial}/request");
                    // CONNECT: user bblp, the access code as the password (the packet cleared once sent)
                    var id = Encoding.ASCII.GetBytes($"orbit-{Environment.ProcessId:x}-{Environment.TickCount64 & 0xFFFF:x}");
                    int body = 10 + 2 + id.Length + 2 + 4 + 2 + code.Length;
                    var p = new byte[5 + body];
                    int at = 0;
                    p[at++] = 0x10;
                    at = Len(p, at, body);
                    at = Str(p, at, "MQTT"u8);
                    p[at++] = 4;                       // 3.1.1
                    p[at++] = 0xC2;                    // a user, a password, a clean session
                    p[at++] = 0; p[at++] = 60;         // keep-alive 60 s
                    at = Str(p, at, id);
                    at = Str(p, at, "bblp"u8);
                    at = Str(p, at, code);
                    try { Write(p, at); }
                    finally { Array.Clear(p); }
                }
                finally { Array.Clear(code); }
                var buf = new byte[4096];
                // CONNACK
                int type = Packet(ref buf, out int len);
                if (type != 2 || len < 2) { Why = "no CONNACK"; return; }
                Rc = buf[1];
                if (Rc != 0) { Why = "refused " + Rc; return; }
                // SUBSCRIBE to the printer's reports, then ask for a full one
                {
                    int body = 2 + 2 + _report.Length + 1;
                    var p = new byte[5 + body];
                    int at = 0;
                    p[at++] = 0x82;
                    at = Len(p, at, body);
                    p[at++] = 0; p[at++] = 1;
                    at = Str(p, at, _report);
                    p[at++] = 0;
                    Write(p, at);
                }
                type = Packet(ref buf, out len);
                while (type == 3) { OnPublish(buf, len, 0); type = Packet(ref buf, out len); }
                if (type != 9 || len < 3 || buf[2] == 0x80) { Why = "subscription refused"; Rc = type == 9 && len >= 3 ? 5 : -1; return; }
                _tcp.ReceiveTimeout = (int)(QuietMax * 1000) + 5000;
                _connected = true;
                RxAt = Clock.Now;
                PushAll(Clock.Now);
                Log.Info($"printer: connected (MQTT), reports of {Short(Serial)} subscribed");
                _o._wake.Set();
                while (!_closed)
                {
                    type = Packet(ref buf, out len);
                    RxAt = Clock.Now;
                    if (type == 3) OnPublish(buf, len, 0);
                }
            }
            catch (Exception e)       // (any: a thread of its own - nothing may get past here)
            {
                Why = PinBad ? "another certificate" : e is OperationCanceledException ? "no answer" : e.GetType().Name + ": " + e.Message;
            }
            finally
            {
                _ended = true;
                Dispose();
                _o._wake.Set();
            }
        }

        // a packet: its type (the fixed header's top 4 bits), its body in buf (grown when it must, up to 4 MB)
        int Packet(ref byte[] buf, out int len)
        {
            var one = buf;
            ReadAll(_ssl, one, 1);
            int b0 = one[0];
            len = 0;
            int mul = 1;
            for (int i = 0; ; i++)
            {
                ReadAll(_ssl, one, 1);
                len += (one[0] & 127) * mul;
                if ((one[0] & 128) == 0) break;
                mul *= 128;
                if (i == 3) throw new IOException("a bad length");
            }
            if (len > 4 << 20) throw new IOException("a packet of " + len + " bytes");
            if (len > buf.Length) buf = new byte[Math.Max(len, buf.Length * 2)];
            if (len > 0) ReadAll(_ssl, buf, len);
            int type = b0 >> 4;
            if (type == 3)
            {
                // QoS 1 (not asked for, answered all the same): its id after the topic, a PUBACK
                int qos = (b0 >> 1) & 3;
                if (qos > 0 && len >= 4)
                {
                    int tl = buf[0] << 8 | buf[1];
                    if (2 + tl + 2 <= len) Write(new byte[] { 0x40, 2, buf[2 + tl], buf[3 + tl] }, 4);
                }
                _qos = qos;
            }
            return type;
        }

        int _qos;

        void OnPublish(byte[] b, int len, int _)
        {
            if (len < 2) return;
            int tl = b[0] << 8 | b[1], at = 2 + tl + (_qos > 0 ? 2 : 0);
            if (at > len) return;
            _o.Merge(b.AsSpan(at, len - at));
        }

        public void Ping(double t)
        {
            PingAt = t;
            Send(new byte[] { 0xC0, 0 }, 2);
        }

        public void PushAll(double t)
        {
            PushAt = t;
            var msg = "{\"pushing\":{\"sequence_id\":\"0\",\"command\":\"pushall\",\"version\":1,\"push_target\":1}}"u8;
            int body = 2 + _request.Length + msg.Length;
            var p = new byte[5 + body];
            int at = 0;
            p[at++] = 0x30;
            at = Len(p, at, body);
            at = Str(p, at, _request);
            msg.CopyTo(p.AsSpan(at));
            Send(p, at + msg.Length);
        }

        void Send(byte[] p, int n)
        {
            try { Write(p, n); }
            catch (Exception e) when (e is IOException or ObjectDisposedException or InvalidOperationException or NotSupportedException) { Close("a write: " + e.GetType().Name); }
        }

        void Write(byte[] p, int n)
        {
            lock (_wl) { _ssl.Write(p, 0, n); _ssl.Flush(); }
        }

        public void Close(string why)
        {
            if (_closed) return;
            _closed = true;
            if (!_ended) Why = why;
            try { if (_connected) lock (_wl) _ssl?.Write(new byte[] { 0xE0, 0 }, 0, 2); }       // DISCONNECT
            catch (Exception) { }
            Dispose();
        }

        void Dispose()
        {
            try { _ssl?.Dispose(); } catch (Exception) { }
            try { _tcp?.Dispose(); } catch (Exception) { }
        }

        static int Len(byte[] b, int at, int len)
        {
            do
            {
                byte d = (byte)(len % 128);
                len /= 128;
                if (len > 0) d |= 0x80;
                b[at++] = d;
            } while (len > 0);
            return at;
        }

        static int Str(byte[] b, int at, ReadOnlySpan<byte> s)
        {
            b[at++] = (byte)(s.Length >> 8);
            b[at++] = (byte)s.Length;
            s.CopyTo(b.AsSpan(at));
            return at + s.Length;
        }
    }

    // ================= the camera (A1, A1 mini, P1): TLS on 6000, an 80-byte hello, then [16-byte header + JPEG] frames =================

    sealed class Cam
    {
        readonly BambuLink _o;
        readonly string _ip;
        readonly int _port;
        TcpClient _tcp;
        SslStream _ssl;
        volatile bool _ended, _closed;
        public volatile int Frames;
        public volatile bool Opened;
        public string Why = "?";
        uint[][] _px => _o._camPx;          // (the link's: kept from one camera to the next - no 3 x 0.9 MB each time the view opens)
        Bitmap _dst;
        Graphics _g;

        public Cam(BambuLink o, string ip, int port) => (_o, _ip, _port) = (o, ip, port);

        public bool Ended => _ended;

        public void Start(byte[] code) => new Thread(() => Run(code)) { IsBackground = true, Name = "printer camera", Priority = ThreadPriority.BelowNormal }.Start();

        void Run(byte[] code)
        {
            try
            {
                try
                {
                    _tcp = Dial(_ip, _port, 5000);
                    if (_closed) return;
                    _tcp.ReceiveTimeout = 10000;          // no frame for 10 s: none coming
                    _ssl = Tls(_tcp, _ip, _ => true);
                    var hello = new byte[80];
                    BinaryPrimitives.WriteUInt32LittleEndian(hello, 0x40);
                    BinaryPrimitives.WriteUInt32LittleEndian(hello.AsSpan(4), 0x3000);
                    "bblp"u8.CopyTo(hello.AsSpan(16));
                    code.AsSpan(0, Math.Min(32, code.Length)).CopyTo(hello.AsSpan(48));
                    try { _ssl.Write(hello); _ssl.Flush(); }
                    finally { Array.Clear(hello); }
                    Opened = true;
                }
                finally { Array.Clear(code); }
                var head = new byte[16];
                var jpg = new byte[256 << 10];
                double last = double.NegativeInfinity;
                while (!_closed)
                {
                    ReadAll(_ssl, head, 16);
                    int n = (int)BinaryPrimitives.ReadUInt32LittleEndian(head);
                    if (n < 64 || n > 8 << 20) throw new IOException("a frame of " + n + " bytes");
                    if (n > jpg.Length) jpg = new byte[Math.Max(n, jpg.Length * 2)];
                    ReadAll(_ssl, jpg, n);
                    if (jpg[0] != 0xFF || jpg[1] != 0xD8) continue;
                    double t = Clock.Now;
                    if (t - last < DecodeEvery) continue;
                    last = t;
                    if (Decode(jpg, n)) Frames++;
                }
            }
            catch (Exception e)       // (any: a thread of its own)
            {
                Why = e is OperationCanceledException ? "no answer" : e.GetType().Name + ": " + e.Message;
            }
            finally
            {
                _ended = true;
                Dispose();
                _o._wake.Set();
            }
        }

        // the JPEG into the next picture (at most FrameW x FrameH, high-quality bicubic), published
        bool Decode(byte[] jpg, int n)
        {
            try
            {
                using var ms = new MemoryStream(jpg, 0, n, false);
                using var img = Image.FromStream(ms, false, false);
                int W = img.Width, H = img.Height;
                if (W <= 0 || H <= 0) return false;
                float s = MathF.Min(1, MathF.Min((float)FrameW / W, (float)FrameH / H));
                int w = Math.Max(1, (int)MathF.Round(W * s)), h = Math.Max(1, (int)MathF.Round(H * s));
                if (_dst == null || _dst.Width != w || _dst.Height != h)
                {
                    _g?.Dispose();
                    _dst?.Dispose();
                    _dst = new Bitmap(w, h, PixelFormat.Format32bppPArgb);
                    _g = Graphics.FromImage(_dst);
                    _g.CompositingMode = CompositingMode.SourceCopy;
                    _g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                    _g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                    for (int i = 0; i < _px.Length; i++) _px[i] = null;
                }
                _g.DrawImage(img, new Rectangle(0, 0, w, h), 0, 0, W, H, GraphicsUnit.Pixel);
                var px = _px[_o._camNext] ??= new uint[w * h];
                var bd = _dst.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.ReadOnly, PixelFormat.Format32bppPArgb);
                try
                {
                    for (int y = 0; y < h; y++) Marshal.Copy(bd.Scan0 + y * bd.Stride, (int[])(object)px, y * w, w);
                }
                finally { _dst.UnlockBits(bd); }
                _o._camNext = (_o._camNext + 1) % _px.Length;
                _o.OnFrame(px, w, h);
                return true;
            }
            catch (Exception e) when (e is ArgumentException or ExternalException or OutOfMemoryException)
            {
                return false;                     // a broken frame: the next one
            }
        }

        public void Close(string why)
        {
            if (_closed) return;
            _closed = true;
            if (!_ended) Why = why;
            Dispose();
        }

        void Dispose()
        {
            try { _ssl?.Dispose(); } catch (Exception) { }
            try { _tcp?.Dispose(); } catch (Exception) { }
            if (_ended)
            {
                _g?.Dispose();
                _dst?.Dispose();
                (_g, _dst) = (null, null);
            }
        }
    }

    public void Dispose()
    {
        _stop = true;
        _wake.Set();
    }
}

public sealed class PrinterConfig
{
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string Ip { get; set; }           // the printer's address (followed when it announces another one)
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string Serial { get; set; }       // its serial: the MQTT topic's
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string Model { get; set; }        // its model's code ("N1": an A1 mini)
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string Code { get; set; }         // the access code, DPAPI-protected for this Windows user (null: none)
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string Pin { get; set; }          // its TLS certificate's SHA-256, remembered at the first connection
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public bool? Alerts { get; set; }        // the cards (null = never switched: on)
}
