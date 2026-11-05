using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Threading;
using Microsoft.Win32;

namespace Orbit;

// FBTcal (Erik's own app: VRChat's full-body calibration without standing in the pose - github.com/Erik1028/fbtcal; Erik 10-29:
// "FBTcal support"): what the FBTcal widget shows. Orbit never writes anything of FBTcal's; it looks at:
//  - installed: its uninstall entry (HKCU ...\Uninstall\fbtcal, InstallLocation) or its settings folder (%APPDATA%\fbtcal)
//  - running: its single-instance mutex (Local\fbtcal_single_instance) opened for a moment and closed - never made
//  - its SteamVR driver loaded / holding the pose: the shared memory the driver makes and reads (Local\fbtcal_pose_override_v1,
//    fbtcal's driver/src/shared_pose.h) - its 24-byte header only, mapped read-only for a moment: no such memory while SteamVR runs =
//    the driver is not loaded (FBTcal makes it too, the first time it holds a pose - FBTcal 1.2+ says itself whether its driver is
//    loaded: that is taken when there); entries and a heartbeat younger than HoldMs = the trackers are held in FBTcal's pose right now
//  - the pose: settings.json (pose_source, stance_cm, feet_forward_cm, toe_out_deg), profile.json (captured, trackers) - read again
//    when they change
//  - VRChat's calibrations: its log's IK lines (RoomWatcher; FBTcal itself needs --enable-ik-debug-logging), each one and whether
//    FBTcal held the pose for it (FbtTrack); kept in memory only
// FBTcal 1.2 and later (its Remote.cs; Erik 10-29 "a widget tud pózt rögzíteni?" - now it can): what it is doing, in its own words - the
// shared memory Local\fbtcal_status_v1 (its state, the capture's countdown, the test's seconds, a capture waiting for save / discard and
// its problems, how the last capture ended, the trackers it sees) - and its commands: named events Local\fbtcal_cmd_<name> (capture,
// test, cancel, save, discard) that Orbit sets (Send), as its own SteamVR tab's buttons would. An older FBTcal has neither: the widget
// only looks then, and its button opens FBTcal's tab.
public enum FbtState { Unknown, NotInstalled, Off, NoDriver, NoPose, Ready, Testing, Calibrating, NotHeld, Capturing, Sampling, CheckCapture }

// how FBTcal's last capture ended (its Remote.cs CaptureEnd: the same numbers)
public enum FbtCaptureEnd { None, Saved, Problems, Discarded, Cancelled, NoTrackers, SaveFailed }

public sealed class FbtCalibration
{
    public DateTime At;                     // VRChat's "Calibrating trackers"
    public bool Held;                       // FBTcal held the pose for it
    public int Trackers;                    // how many it held
}

public sealed class FbtReport
{
    public int Seq;
    public FbtState State;
    public bool Installed, Running, Driver;
    public int Held;                        // trackers held now (0: none)
    public string Source;                   // the pose in use: "capture" / "slimevr" (null: FBTcal never saved its settings)
    public DateTime Captured;               // the standing pose's capture (MinValue: none)
    public int Trackers;                    // in the capture
    public double Stance = double.NaN, Forward = double.NaN, ToeOut = double.NaN;     // cm apart, cm forward (- back), degrees (NaN: as captured)
    public string Exe;                      // the installed fbtcal.exe (null: not found)
    public FbtCalibration[] Today = Array.Empty<FbtCalibration>();                    // newest first (at most FbtTrack.Keep)
    public int Calibrations, WithFbt;       // today's
    // FBTcal 1.2+ (its status memory; Remote false: an older one, or not running - no commands)
    public bool Remote;
    public int Countdown = -1, TestLeft = -1;   // the capture's countdown, s; the test's seconds left (-1: none)
    public bool Pending;                    // a capture waits for save / discard
    public string Problems;                 // its problems, FBTcal's words (English; null: none)
    public int Found = -1, InPose;          // the pose's trackers seen in SteamVR, in the pose (-1: not known)

    // the tools' (FbtTest.cs): a made-up report, nothing read
    public static FbtReport Fake(FbtState state, int held = 0, string source = "capture", params FbtCalibration[] today)
    {
        var r = new FbtReport
        {
            Seq = 1, State = state, Installed = state != FbtState.NotInstalled, Running = state is not (FbtState.NotInstalled or FbtState.Off),
            Driver = state != FbtState.NoDriver, Held = held, Source = source, Exe = @"C:\fbtcal\fbtcal.exe",
            Captured = state == FbtState.NoPose ? DateTime.MinValue : new DateTime(2026, 10, 28, 21, 56, 16), Trackers = state == FbtState.NoPose ? 0 : 6,
            Stance = 32, Forward = -6, ToeOut = 13, Today = today,
            Remote = state is not (FbtState.NotInstalled or FbtState.Off), Found = 6, InPose = 6,
        };
        r.Calibrations = today.Length;
        foreach (var c in today) if (c.Held) r.WithFbt++;
        return r;
    }
}

// VRChat's calibrations and FBTcal's holds put together (no I/O: FbtWatch feeds it, the tools too). A calibration opens with VRChat's
// "Preparing for calibration" and is done with "Calibrating trackers" (or "Applying calibration to avatar"); FBTcal held the pose for it
// when any probe in between (or Grace after) saw a hold. Nothing held NoteAfter seconds into one: the card, once.
public sealed class FbtTrack
{
    public const double NoteAfter = 3, Grace = 1.5, OpenMax = 300, AfterGlow = 3;
    public const int Keep = 40;
    public enum Say { Nothing, NotHeld, Done, Capture }

    double _start = -1, _end = -1, _lastDone = double.NegativeInfinity, _heldAt = double.NegativeInfinity;
    DateTime _endWall;
    bool _held, _noted, _lapsed;
    int _most;
    readonly List<FbtCalibration> _list = new();     // oldest first
    public bool Changed;

    // VRChat's lines (start: true = preparing, false = calibrating the trackers); a done without its start (Orbit came after it) is no event
    public void Vrc(bool start, double t, DateTime wall)
    {
        if (start)
        {
            (_start, _end, _held, _noted, _most, _heldAt, _lapsed) = (t, -1, false, false, 0, double.NegativeInfinity, false);
            Changed = true;
        }
        else if (_start >= 0 && _end < 0) (_end, _endWall) = (t, wall);
    }

    // every probe: held = the trackers held now (0: none). The calibration was FBTcal's only if a hold was there at its end (one that
    // lapsed before - FBTcal closed, its test over - is none: review 10-29); nothing held for NoteAfter, at its start or since a hold
    // lapsed: the card (again after a hold came and went)
    public Say Feed(double t, int held, out FbtCalibration done)
    {
        done = null;
        if (_start < 0) return Say.Nothing;
        if (held > 0) { _held = true; _most = Math.Max(_most, held); _heldAt = t; _noted = false; }
        if (_end >= 0)
        {
            bool atEnd = _held && _end - _heldAt <= Grace + 1;            // (+1: the log's line reaches Orbit ~0.4 s late, FBTcal lets go 0.3 s after it)
            if (!atEnd && t - _end < Grace) return Say.Nothing;
            done = new FbtCalibration { At = _endWall, Held = atEnd, Trackers = _most };
            _list.Add(done);
            if (_list.Count > Keep) _list.RemoveAt(0);
            (_start, _end, _lastDone) = (-1, -1, t);
            Changed = true;
            return Say.Done;
        }
        if (t - _start > OpenMax) { _start = -1; Changed = true; return Say.Nothing; }      // VRChat's calibration left without one
        _lapsed = held <= 0 && t - Math.Max(_start, _heldAt) >= NoteAfter;
        if (_lapsed && !_noted) { _noted = true; Changed = true; return Say.NotHeld; }
        return Say.Nothing;
    }

    public bool Open => _start >= 0;
    public bool Missing => _start >= 0 && _end < 0 && _noted && _lapsed;
    // a hold during a calibration or just after it (FBTcal lets go a moment after VRChat's line) is the calibration's, else FBTcal's Test
    public bool Calibrating(double t) => _start >= 0 || t - _lastDone < AfterGlow;

    // capture: FBTcal's capture (0 none, 1 counting down, 2 sampling); testing: its test (both from its status memory); pending: a capture
    // waiting for save / discard
    public static FbtState StateOf(bool installed, bool running, bool driver, bool poseMissing, int held, bool calibrating, bool missing,
        int capture = 0, bool testing = false, bool pending = false) =>
        held > 0 ? (calibrating ? FbtState.Calibrating : FbtState.Testing)
        : capture == 1 ? FbtState.Capturing
        : capture == 2 ? FbtState.Sampling
        : testing ? FbtState.Testing
        : missing ? FbtState.NotHeld
        : pending ? FbtState.CheckCapture
        : !installed && !running ? FbtState.NotInstalled
        : !running ? FbtState.Off
        : !driver ? FbtState.NoDriver
        : poseMissing ? FbtState.NoPose
        : FbtState.Ready;

    // today's (from 5 in the morning: TodayLog's day), newest first
    public void Today(FbtReport r, DateTime now)
    {
        var from = TodayLog.Start(PhotoWatcher.DayOf(now));
        int n = 0;
        for (int i = _list.Count - 1; i >= 0 && _list[i].At >= from; i--) n++;
        var a = new FbtCalibration[n];
        for (int i = 0; i < n; i++) a[i] = _list[_list.Count - 1 - i];
        r.Today = a;
        r.Calibrations = n;
        r.WithFbt = 0;
        foreach (var c in a) if (c.Held) r.WithFbt++;
    }
}

public sealed class FbtWatch : IDisposable
{
    public const string Kind = "fbtcal";
    public const string Panel = "erik.fbtcal.panel";              // FBTcal's tab in the SteamVR dashboard (its DashboardPanel.cs)
    public const string Website = "erik1028.github.io/fbtcal";
    public const long HoldMs = 400;                                // FBTcal writes its heartbeat continuously while it holds (its driver: 250 ms)
    const string ShmName = @"Local\fbtcal_pose_override_v1", MutexName = @"Local\fbtcal_single_instance";
    const string StatusName = @"Local\fbtcal_status_v1", CmdPrefix = @"Local\fbtcal_cmd_";
    const uint Magic = 0x4C414346;                                 // "FCAL"
    const uint StatusMagic = 0x41545346;                           // "FSTA"
    const int StatusText = 64, StatusTextMax = 256;
    const int FlagDriver = 1, FlagPending = 2, FlagPose = 4;

    // the cards: on with an FBTcal widget on a page unless switched off in its opened view (null = never switched)
    public static bool AlertsOn(Config c) => c.Fbt?.Alerts ?? true;

    // what the app turns into a card (made on the watch's thread, shown on the app's): Why = what was wrong when nothing was held; a
    // capture's end (Say.Capture): how, its trackers, its problems
    public readonly record struct Note(FbtTrack.Say Say, FbtState Why, FbtCalibration Done, FbtCaptureEnd End = FbtCaptureEnd.None, int Trackers = 0,
        string Problems = null);
    public readonly ConcurrentQueue<Note> Notes = new();

    public string Dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "fbtcal");
    public string MutexOf = MutexName, ShmOf = ShmName, StatusOf = StatusName, CmdOf = CmdPrefix;      // (the tools point them elsewhere)
    public string UninstallKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\fbtcal",
        DefaultExe = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "fbtcal", "fbtcal.exe");

    readonly AutoResetEvent _wake = new(false);
    readonly ConcurrentQueue<(bool start, DateTime wall)> _vrc = new();
    readonly FbtTrack _track = new();
    Thread _thread;
    volatile bool _stop, _active;
    FbtReport _pub;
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
                _thread = new Thread(Run) { IsBackground = true, Name = "fbtcal", Priority = ThreadPriority.BelowNormal };
                _thread.Start();
            }
            _wake.Set();
        }
    }

    // the newest report (null: none yet, or switched off); a new one only when something changed
    public FbtReport Report => Volatile.Read(ref _pub);

    // VRChat's calibration lines (RoomWatcher's events; the app's thread): handled with the next probe
    public void Vrc(bool start)
    {
        if (_active) { _vrc.Enqueue((start, DateTime.Now)); _wake.Set(); }
    }

    // --fbttest: one look at the real FBTcal (read only: its uninstall entry, its settings folder, its mutex and memory), into the log
    public static int Look()
    {
        var r = new FbtWatch().ProbeForTest(Clock.Now);
        Log.Info($"fbtcal test: {r.State} - installed {r.Installed} ({r.Exe ?? "no exe"}), running {r.Running}, driver {r.Driver}, held {r.Held}; the pose " +
                 $"{r.Source ?? "-"}, captured {(r.Captured == DateTime.MinValue ? "-" : r.Captured.ToString("yyyy-MM-dd HH:mm"))} with {r.Trackers} trackers; " +
                 $"stance {r.Stance} cm, forward {r.Forward} cm, toes out {r.ToeOut}°; its status {(r.Remote ? $"there (trackers {r.Found}/{r.InPose}, " +
                 $"a capture waiting {r.Pending})" : "not there (not running, or older than 1.2: no commands)")}");
        return 0;
    }

    // --snapshot (FbtTest.cs): a probe at t on this thread (never Active: no thread of its own); VRChat's line queued as the app does
    internal FbtReport ProbeForTest(double t) { Probe(t); return Volatile.Read(ref _pub); }
    internal void VrcForTest(bool start, DateTime wall) => _vrc.Enqueue((start, wall));

    // ---- the thread: a probe 4 times a second ----

    bool _running, _driver, _installed;
    int _held;
    string _exe;
    double _runAt = -1, _filesAt = -1, _regAt = -1;
    DateTime _setStamp = DateTime.MinValue, _profStamp = DateTime.MinValue;
    string _source, _sourceSet;
    DateTime _captured = DateTime.MinValue;
    int _trackers;
    double _stance = double.NaN, _forward = double.NaN, _toe = double.NaN;
    bool _poseFile;
    readonly char[] _txt = new char[StatusTextMax];
    string _problems;
    int _capturesSeen = -1;

    void Run()
    {
        bool paused = true;
        while (!_stop)
        {
            if (!_active)
            {
                if (!paused) { Volatile.Write(ref _pub, null); paused = true; }
                _wake.WaitOne();
                continue;
            }
            if (paused) { paused = false; _runAt = _filesAt = _regAt = -1; _publishedKey = default; Log.Info("fbtcal: watching"); }
            try { Probe(Clock.Now); }
            catch (Exception e) { Log.Info("fbtcal: " + e.GetType().Name + ": " + e.Message); }
            _wake.WaitOne(250);
        }
    }

    readonly record struct Key(FbtState State, bool Installed, bool Running, bool Driver, int Held, string Source, DateTime Captured, int Trackers,
        double Stance, double Forward, double ToeOut, string Exe, int Day, bool Remote, int Countdown, int TestLeft, bool Pending, string Problems,
        int Found, int InPose);
    Key _publishedKey;

    void Probe(double t)
    {
        var wall = DateTime.Now;
        if (_regAt < 0 || t >= _regAt) { _regAt = t + 15; FindExe(); }
        if (_runAt < 0 || t >= _runAt) { _runAt = t + 1; _running = MutexExists(MutexOf); }
        if (_filesAt < 0 || t >= _filesAt) { _filesAt = t + 2; ReadFiles(); }
        // FBTcal's own word (1.2+): its pose, its capture, its test; a capture's end since the last probe
        bool remote = ReadStatus(StatusOf, out var st, _txt);
        int held = ReadHold(ShmOf, Environment.TickCount64, out bool mapped);
        // its driver: FBTcal's word once it has met SteamVR (the memory alone: FBTcal makes it itself the first time it holds a pose)
        _driver = remote && st.State != 0 ? (st.Flags & FlagDriver) != 0 : mapped;
        if (!_driver) held = 0;
        _held = held;
        while (_vrc.TryDequeue(out var v))
        {
            _track.Vrc(v.start, t, v.wall);
            Log.Info(v.start ? "fbtcal: VRChat is calibrating" + (held > 0 ? $" (FBTcal holds {held} trackers)" : "") : "fbtcal: VRChat calibrated the trackers");
        }
        if (remote && st.TextLen > 0)
        {
            if (_problems == null || !_txt.AsSpan(0, st.TextLen).SequenceEqual(_problems)) _problems = new string(_txt, 0, st.TextLen);
        }
        else _problems = null;
        bool pending = remote && (st.Flags & FlagPending) != 0;
        if (!remote) _capturesSeen = -1;                           // (not running: its count starts at 0 again)
        else if (st.Captures != _capturesSeen)
        {
            if (_capturesSeen >= 0)
            {
                var end = (FbtCaptureEnd)st.End;
                Notes.Enqueue(new Note(FbtTrack.Say.Capture, FbtState.Unknown, null, end, st.EndTrackers, end == FbtCaptureEnd.Problems ? _problems : null));
                Log.Info($"fbtcal: a capture ended: {end}" + (st.EndTrackers > 0 ? $" ({st.EndTrackers} trackers)" : ""));
            }
            _capturesSeen = st.Captures;
        }
        int capture = remote && st.State == 3 ? (st.Countdown >= 0 ? 1 : 2) : 0;
        bool poseMissing = remote ? (st.Flags & FlagPose) == 0 : _source == "capture" && !_poseFile;
        var say = _track.Feed(t, held, out var done);
        // (FBTcal calibrating by its own word too: a hold the log has not told us about yet is the calibration's, not a test)
        bool calibrating = _track.Calibrating(t) || remote && st.State == 2;
        var state = FbtTrack.StateOf(_installed, _running, _driver, poseMissing, held, calibrating, _track.Missing, capture,
            remote && st.State == 4, pending);
        if (say == FbtTrack.Say.NotHeld)
        {
            var why = FbtTrack.StateOf(_installed, _running, _driver, poseMissing, 0, false, false);
            Notes.Enqueue(new Note(say, why, null));
            Log.Info($"fbtcal: VRChat is calibrating, nothing held after {FbtTrack.NoteAfter:0} s ({why})");
        }
        if (done != null)
        {
            Notes.Enqueue(new Note(say, state, done));
            Log.Info(done.Held ? $"fbtcal: calibrated, FBTcal held {done.Trackers} trackers" : "fbtcal: calibrated without FBTcal holding the pose");
        }
        var key = new Key(state, _installed, _running, _driver, held, _source, _captured, _trackers, _stance, _forward, _toe, _exe, PhotoWatcher.DayOf(wall).DayOfYear,
            remote, remote ? st.Countdown : -1, remote ? st.TestLeft : -1, pending, _problems, remote ? st.Found : -1, remote ? st.InPose : 0);
        if (!_track.Changed && key == _publishedKey && Volatile.Read(ref _pub) != null) return;
        _track.Changed = false;
        _publishedKey = key;
        var r = new FbtReport
        {
            Seq = ++_seq, State = state, Installed = _installed, Running = _running, Driver = _driver, Held = held, Source = _source,
            Captured = _captured, Trackers = _trackers, Stance = _stance, Forward = _forward, ToeOut = _toe, Exe = _exe,
            Remote = remote, Countdown = key.Countdown, TestLeft = key.TestLeft, Pending = pending, Problems = _problems, Found = key.Found, InPose = key.InPose,
        };
        _track.Today(r, wall);
        Volatile.Write(ref _pub, r);
    }

    // the installed exe (its uninstall entry's folder; else the default one) - installed also when only its settings are there (a copy
    // run from elsewhere)
    void FindExe()
    {
        string exe = null;
        try
        {
            using var k = Registry.CurrentUser.OpenSubKey(UninstallKey);
            if (k?.GetValue("InstallLocation") is string dir && dir.Length > 0) exe = Path.Combine(dir, "fbtcal.exe");
        }
        catch (Exception) { }
        if (exe == null || !File.Exists(exe)) exe = File.Exists(DefaultExe) ? DefaultExe : null;
        _exe = exe;
        _installed = exe != null || Directory.Exists(Dir);
    }

    // settings.json and profile.json, again when either changed (FBTcal saves them whole: a half-written one is read again next time)
    void ReadFiles()
    {
        string sp = Path.Combine(Dir, "settings.json"), pp = Path.Combine(Dir, "profile.json");
        var ss = File.Exists(sp) ? File.GetLastWriteTimeUtc(sp) : DateTime.MinValue;
        var ps = File.Exists(pp) ? File.GetLastWriteTimeUtc(pp) : DateTime.MinValue;
        if (ss != _setStamp)
        {
            _setStamp = ss;
            (_sourceSet, _stance, _forward, _toe) = (null, double.NaN, double.NaN, double.NaN);
            if (ss != DateTime.MinValue)
                try
                {
                    using var doc = JsonDocument.Parse(File.ReadAllBytes(sp));
                    var root = doc.RootElement;
                    if (root.TryGetProperty("pose_source", out var s) && s.ValueKind == JsonValueKind.String) _sourceSet = s.GetString();
                    _stance = Num(root, "stance_cm");
                    _forward = Num(root, "feet_forward_cm");
                    _toe = Num(root, "toe_out_deg");
                }
                catch (Exception e) { _setStamp = DateTime.MinValue; Log.Info("fbtcal: settings.json: " + e.Message); }
        }
        if (ps != _profStamp)
        {
            _profStamp = ps;
            (_poseFile, _captured, _trackers) = (ps != DateTime.MinValue, DateTime.MinValue, 0);
            if (_poseFile)
                try
                {
                    using var doc = JsonDocument.Parse(File.ReadAllBytes(pp));
                    var root = doc.RootElement;
                    if (root.TryGetProperty("captured", out var c) && c.ValueKind == JsonValueKind.String && DateTime.TryParse(c.GetString(),
                            System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.AssumeLocal, out var at)) _captured = at;
                    if (root.TryGetProperty("trackers", out var tr) && tr.ValueKind == JsonValueKind.Object)
                        foreach (var _ in tr.EnumerateObject()) _trackers++;
                }
                catch (Exception e) { _profStamp = DateTime.MinValue; Log.Info("fbtcal: profile.json: " + e.Message); }
        }
        // the pose in use: as set; never set = the capture when there is one, else SlimeVR's proportions (FBTcal's own rule)
        _source = _sourceSet is "capture" or "slimevr" ? _sourceSet : Directory.Exists(Dir) || _poseFile ? (_poseFile ? "capture" : "slimevr") : null;
    }

    static double Num(JsonElement root, string name) =>
        root.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetDouble() : double.NaN;

    // ---- FBTcal's memory and mutex, each open only for a moment ----

    [DllImport("kernel32", CharSet = CharSet.Unicode)] static extern IntPtr OpenFileMappingW(uint access, bool inherit, string name);
    [DllImport("kernel32")] static extern IntPtr MapViewOfFile(IntPtr map, uint access, uint offHigh, uint offLow, UIntPtr bytes);
    [DllImport("kernel32")] static extern bool UnmapViewOfFile(IntPtr view);
    [DllImport("kernel32", CharSet = CharSet.Unicode)] static extern IntPtr OpenMutexW(uint access, bool inherit, string name);
    [DllImport("kernel32", CharSet = CharSet.Unicode)] static extern IntPtr OpenEventW(uint access, bool inherit, string name);
    [DllImport("kernel32")] static extern bool SetEvent(IntPtr h);
    [DllImport("kernel32")] static extern bool CloseHandle(IntPtr h);
    const uint FileMapRead = 4, Synchronize = 0x00100000, EventModifyState = 0x0002;

    // A command for FBTcal 1.2+ (capture, test, cancel, save, discard): its event set, as its SteamVR tab's button would. False: no such
    // event (FBTcal not running, or older).
    public bool Send(string command)
    {
        var h = OpenEventW(EventModifyState, false, CmdOf + command);
        if (h == IntPtr.Zero)
        {
            Log.Info($"fbtcal: '{command}' not sent - no FBTcal 1.2 or later running");
            return false;
        }
        bool ok = SetEvent(h);
        CloseHandle(h);
        Log.Info($"fbtcal: '{command}' sent");
        return ok;
    }

    // FBTcal's status (its Remote.cs StatusWriter; the same seqlock as the pose's memory), the waiting capture's problems into text
    public struct Status { public int State, Countdown, TestLeft, Flags, Found, InPose, Captures, End, EndTrackers, TextLen; }

    public static bool ReadStatus(string name, out Status s, char[] text)
    {
        s = default;
        var h = OpenFileMappingW(FileMapRead, false, name);
        if (h == IntPtr.Zero) return false;
        try
        {
            var v = MapViewOfFile(h, FileMapRead, 0, 0, (UIntPtr)(uint)(StatusText + 2 * StatusTextMax));
            if (v == IntPtr.Zero) return false;
            try
            {
                for (int i = 0; i < 5; i++)
                {
                    int s1 = Marshal.ReadInt32(v, 8);
                    if ((s1 & 1) != 0) { Thread.SpinWait(50); continue; }
                    Thread.MemoryBarrier();
                    if ((uint)Marshal.ReadInt32(v, 0) != StatusMagic || Marshal.ReadInt32(v, 4) != 1) return false;
                    s.State = Marshal.ReadInt32(v, 12);
                    s.Countdown = Marshal.ReadInt32(v, 16);
                    s.TestLeft = Marshal.ReadInt32(v, 20);
                    s.Flags = Marshal.ReadInt32(v, 24);
                    s.Found = Marshal.ReadInt32(v, 28);
                    s.InPose = Marshal.ReadInt32(v, 32);
                    s.Captures = Marshal.ReadInt32(v, 36);
                    s.End = Marshal.ReadInt32(v, 40);
                    s.EndTrackers = Marshal.ReadInt32(v, 44);
                    s.TextLen = Math.Clamp(Marshal.ReadInt32(v, 48), 0, Math.Min(StatusTextMax, text.Length));
                    for (int k = 0; k < s.TextLen; k++) text[k] = (char)Marshal.ReadInt16(v, StatusText + 2 * k);
                    Thread.MemoryBarrier();
                    if (Marshal.ReadInt32(v, 8) == s1) return true;
                }
                return false;
            }
            finally { UnmapViewOfFile(v); }
        }
        finally { CloseHandle(h); }
    }

    public static bool MutexExists(string name)
    {
        var h = OpenMutexW(Synchronize, false, name);
        if (h == IntPtr.Zero) return false;
        CloseHandle(h);
        return true;
    }

    // the trackers held now (0: none); mapped: the memory is there (the driver made it)
    public static int ReadHold(string name, long nowMs, out bool mapped)
    {
        mapped = false;
        var h = OpenFileMappingW(FileMapRead, false, name);
        if (h == IntPtr.Zero) return 0;
        mapped = true;
        try
        {
            var v = MapViewOfFile(h, FileMapRead, 0, 0, (UIntPtr)24);
            if (v == IntPtr.Zero) return 0;
            try
            {
                // its seqlock: an odd sequence or one that moved while reading = mid-write, read again
                for (int i = 0; i < 3; i++)
                {
                    int s1 = Marshal.ReadInt32(v, 8);
                    if ((s1 & 1) != 0) { Thread.SpinWait(50); continue; }
                    Thread.MemoryBarrier();
                    uint magic = (uint)Marshal.ReadInt32(v, 0), count = (uint)Marshal.ReadInt32(v, 12);
                    long hb = Marshal.ReadInt64(v, 16);
                    Thread.MemoryBarrier();
                    if (Marshal.ReadInt32(v, 8) != s1) continue;
                    if (magic != Magic || count == 0 || hb == 0) return 0;
                    return nowMs - hb <= HoldMs ? (int)Math.Min(count, 16u) : 0;
                }
                return 0;
            }
            finally { UnmapViewOfFile(v); }
        }
        finally { CloseHandle(h); }
    }

    public void Dispose()
    {
        _stop = true;
        _wake.Set();
    }
}

public sealed class FbtConfig
{
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public bool? Alerts { get; set; }        // the cards (null = never switched: on)
}
