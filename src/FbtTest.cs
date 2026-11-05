using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.IO.MemoryMappedFiles;
using System.Text.Json;
using System.Threading;

namespace Orbit;

// --snapshot's part for the FBTcal widget (Sys/FbtWatch.cs, WristFbt.cs, OrbitApp.Fbt.cs): VRChat's calibrations and FBTcal's holds put
// together from made-up probes; VRChat's IK lines from made-up log lines; the real probe on a memory, a mutex and a settings folder of
// the test's own (never FBTcal's: its names and %APPDATA%\fbtcal are not touched); the card's words; the widget and opened in every
// style on made-up reports.
static class FbtViewTools
{
    static bool Want(string line, bool ok) => Tools.Want(line, ok);

    static readonly DateTime Evening = DateTime.Today.AddHours(21).AddMinutes(5);

    // a made-up evening: ready (the captured pose, feet 32 cm apart, 6 cm back, toes out 13°); two calibrations - the last one FBTcal held,
    // one before it without FBTcal
    public static FbtReport Fake() => FbtReport.Fake(FbtState.Ready, 0, "capture",
        new FbtCalibration { At = Evening, Held = true, Trackers = 6 }, new FbtCalibration { At = Evening.AddMinutes(-47), Held = false });
    public static FbtReport Holding() => FbtReport.Fake(FbtState.Calibrating, 6, "capture", new FbtCalibration { At = Evening.AddMinutes(-47), Held = false });
    public static FbtReport NotHeld() => FbtReport.Fake(FbtState.NotHeld, 0, "slimevr");
    public static FbtReport Off() => FbtReport.Fake(FbtState.Off);
    public static FbtReport NoDriver() => FbtReport.Fake(FbtState.NoDriver);
    public static FbtReport NoPose() => FbtReport.Fake(FbtState.NoPose);
    // FBTcal 1.2's: the capture counting down; sampling; a capture with problems waiting; its test running; an older FBTcal (no buttons)
    public static FbtReport Capturing()
    {
        var r = FbtReport.Fake(FbtState.Capturing);
        r.Countdown = 7;
        return r;
    }
    public static FbtReport Sampling() => FbtReport.Fake(FbtState.Sampling);
    public const string Problems = "left knee: moved during the capture (3.4 cm, 7°); your head was tilted +24° (look straight ahead)";
    public static FbtReport Check()
    {
        var r = FbtReport.Fake(FbtState.CheckCapture);
        (r.Pending, r.Problems) = (true, Problems);
        return r;
    }
    public static FbtReport Testing()
    {
        var r = FbtReport.Fake(FbtState.Testing, 6);
        r.TestLeft = 14;
        return r;
    }
    public static FbtReport Old()
    {
        var r = Fake();
        r.Remote = false;
        return r;
    }
    public static FbtReport NotInstalled()
    {
        var r = FbtReport.Fake(FbtState.NotInstalled, 0, null);
        r.Exe = null;
        return r;
    }

    public static void DataChecks(string dir)
    {
        bool en = Lang.English;
        // ---- VRChat's calibrations and the holds ----
        var tr = new FbtTrack();
        var wall = DateTime.Now;
        double t = 1000;
        var says = new List<FbtTrack.Say>();
        FbtCalibration done = null;
        void F(int held, double dt = 0.25)
        {
            var s = tr.Feed(t, held, out var d);
            if (s != FbtTrack.Say.Nothing) says.Add(s);
            if (d != null) done = d;
            t += dt;
        }
        tr.Vrc(false, t, wall);                                      // an avatar loaded ("Applying calibration to avatar"): no calibration
        F(0);
        bool avatar = says.Count == 0 && done == null && !tr.Open;
        tr.Vrc(true, t, wall);
        F(0); F(6); F(6, 5);
        tr.Vrc(false, t, wall);
        F(6);
        bool held = says.Count == 1 && says[0] == FbtTrack.Say.Done && done is { Held: true, Trackers: 6 } && !tr.Open;
        bool glow = tr.Calibrating(t + 1) && !tr.Calibrating(t + 4);
        Want($"fbtcal: an avatar's own 'Applying calibration' no event {avatar}; VRChat calibrating, FBTcal holding 6: done, held {done?.Held} with {done?.Trackers} " +
             $"(want true, 6); a hold just after it still the calibration's {glow} -", avatar && held && glow);
        says.Clear(); done = null;
        tr.Vrc(true, t, wall);
        F(0, 1); F(0, 1); F(0, 0.9); F(0, 0.2);                      // (probes 0, 1, 2 and 2.9 s into it)
        bool early = says.Count == 0;
        F(0, 1);
        bool noted = says.Count == 1 && says[0] == FbtTrack.Say.NotHeld && tr.Missing;
        tr.Vrc(false, t, wall);
        tr.Vrc(false, t, wall);                                      // ("Applying calibration to avatar" right after "Calibrating trackers")
        F(0, 1); F(0, 1);
        bool waits = done == null;
        F(0, 1);
        bool without = done is { Held: false } && says.Count == 2 && says[1] == FbtTrack.Say.Done;
        F(0, 1);
        bool once = says.Count == 2;
        Want($"fbtcal: nothing held 2.9 s into a calibration no card {early}, at 3 s the card once {noted}; done, a grace for a late hold {waits}, then 'without' " +
             $"{without}; VRChat's second end line no second event {once} -", early && noted && waits && without && once);
        tr.Vrc(true, t, wall);
        F(0, FbtTrack.OpenMax + 1);
        F(0);
        bool left = !tr.Open && says.Count == 2;                      // (no card either: VRChat's calibration left before the probe after it)
        Want($"fbtcal: a calibration never taken is forgotten after {FbtTrack.OpenMax:0} s {left} -", left);
        // review 10-29: a hold that lapsed before the calibration's end is not the calibration's - and 3 s after it lapsed, the card
        says.Clear(); done = null;
        tr.Vrc(true, t, wall);
        F(6, 1); F(0, 1); F(0, 1); F(0, 1.1); F(0, 1);
        bool lapseCard = says.Count == 1 && says[0] == FbtTrack.Say.NotHeld && tr.Missing;
        tr.Vrc(false, t, wall);
        F(0, 1); F(0, 1); F(0, 1);
        Want($"fbtcal: a hold that lapsed 3 s into a calibration - the card {lapseCard}; done 5 s after it lapsed: held {done?.Held} (want false) -",
             lapseCard && done is { Held: false });
        // ---- the state's order ----
        var S = FbtTrack.StateOf;
        bool order = S(true, true, true, false, 6, true, false) == FbtState.Calibrating && S(true, true, true, false, 6, false, false) == FbtState.Testing &&
                     S(true, false, false, true, 0, true, true) == FbtState.NotHeld && S(false, false, false, false, 0, false, false) == FbtState.NotInstalled &&
                     S(true, false, true, false, 0, false, false) == FbtState.Off && S(false, true, false, false, 0, false, false) == FbtState.NoDriver &&
                     S(true, true, true, true, 0, false, false) == FbtState.NoPose && S(true, true, true, false, 0, false, false) == FbtState.Ready;
        Want($"fbtcal: the states' order (holding, not held, not installed, off, no driver, no pose, ready) {order} -", order);
        var rep = new FbtReport();
        tr.Today(rep, DateTime.Now);
        var tomorrow = new FbtReport();
        tr.Today(tomorrow, TodayLog.Start(PhotoWatcher.DayOf(DateTime.Now)).AddDays(1).AddMinutes(1));
        Want($"fbtcal: today {rep.Calibrations} calibrations, {rep.WithFbt} with FBTcal, the newest first (without) {rep.Today.Length > 0 && !rep.Today[0].Held} (want 3, 1: the lapsed hold's too); " +
             $"the next day from 5 AM {tomorrow.Calibrations} (want 0) -",
             rep.Calibrations == 3 && rep.WithFbt == 1 && !rep.Today[0].Held && tomorrow.Calibrations == 0);
        // ---- VRChat's log: its IK lines ----
        using (var rw = new RoomWatcher())
        {
            const string P = "2026.10.28 21:57:47 Debug      -  [VRCTrackingManager] [IK Debug Log] ";
            rw.LineForTest(P + "Setting controller visibility: True", 100);
            rw.LineForTest(P + "Applying calibration to avatar... type: 8", 100);
            rw.LineForTest(P + "Calibrate FBT and reload avatar...", 101);
            rw.LineForTest(P + "Preparing for calibration...", 102);
            rw.LineForTest(P + "Calibration alignment... Position:(-1.44, 1.49, 0.45) yaw:154.2778", 113);
            rw.LineForTest(P + "Calibrating trackers...", 113);
            rw.LineForTest(P + "Applying calibration to avatar... type: 8", 113);
            var kinds = new List<RoomWatcher.Kind>();
            while (rw.Events.TryDequeue(out var ev)) kinds.Add(ev.Kind);
            string got = string.Join(",", kinds);
            Want($"fbtcal: VRChat's IK lines '{got}' (want CalDone,CalStart,CalDone,CalDone: the avatar's, the calibration's start and its two end lines) -",
                 got == "CalDone,CalStart,CalDone,CalDone");
        }
        // ---- the real probe: a memory, a mutex and a settings folder of the test's own ----
        string folder = Path.Combine(dir, "fbt_test");
        int pid = Environment.ProcessId;
        string shm = $@"Local\orbit_fbtcal_test_{pid}", mtx = $@"Local\orbit_fbtcal_test_mutex_{pid}";
        string stName = $@"Local\orbit_fbtcal_status_test_{pid}", cmdPrefix = $@"Local\orbit_fbtcal_cmd_test_{pid}_";
        Mutex mutex = null;
        MemoryMappedFile map = null;
        try
        {
            if (Directory.Exists(folder)) Directory.Delete(folder, true);
            Directory.CreateDirectory(folder);
            File.WriteAllText(Path.Combine(folder, "settings.json"), "{\"autostart\":true,\"pose_source\":\"capture\",\"stance_cm\":32,\"feet_forward_cm\":-6,\"toe_out_deg\":13}");
            File.WriteAllText(Path.Combine(folder, "profile.json"), "{\"version\":1,\"captured\":\"2026-10-28T21:56:16\",\"trackers\":{\"human://CHEST\":{},\"human://WAIST\":{}," +
                "\"human://LEFT_KNEE\":{},\"human://RIGHT_KNEE\":{},\"human://LEFT_FOOT\":{},\"human://RIGHT_FOOT\":{}}}");
            var w = new FbtWatch
            {
                Dir = folder, MutexOf = mtx, ShmOf = shm, StatusOf = stName, CmdOf = cmdPrefix, UninstallKey = @"Software\Orbit\test-none",
                DefaultExe = Path.Combine(folder, "fbtcal.exe"),
            };
            double pt = 5000;
            FbtReport P(double dt = 0.25) { var r = w.ProbeForTest(pt); pt += dt; return r; }
            var r1 = P(2.1);
            bool off = r1 is { State: FbtState.Off, Installed: true, Running: false, Exe: null };
            mutex = new Mutex(false, mtx);
            var r2 = P(2.1);
            bool noDriver = r2.State == FbtState.NoDriver && r2.Running;
            map = MemoryMappedFile.CreateNew(shm, 24 + 16 * 64);
            using var view = map.CreateViewAccessor(0, 24 + 16 * 64);
            void Hold(uint count, long hb, uint seq = 2)
            {
                view.Write(0, 0x4C414346u);
                view.Write(4, 1u);
                view.Write(8, seq);
                view.Write(12, count);
                view.Write(16, hb);
            }
            Hold(0, 0);
            var r3 = P(2.1);
            var r3b = P(0.25);
            bool ready = r3 is { State: FbtState.Ready, Driver: true, Source: "capture", Trackers: 6, Stance: 32, Forward: -6, ToeOut: 13 } &&
                         r3.Captured == new DateTime(2026, 10, 28, 21, 56, 16) && r3b.Seq == r3.Seq;
            Want($"fbtcal probe: its settings folder alone is installed, not running {off}; its mutex there: no driver yet {noDriver}; its memory there: ready {r3.State}, the " +
                 $"capture of {r3.Captured:MM-dd HH:mm} with {r3.Trackers} trackers, {r3.Stance} cm apart, {r3.Forward} cm, toes {r3.ToeOut}° (want Ready, 10-28 21:56, 6, 32, -6, 13); " +
                 $"no new report without a change {r3b.Seq == r3.Seq} -", off && noDriver && ready);
            // a hold: fresh, old, mid-write
            Hold(6, Environment.TickCount64);
            var r4 = P();
            Hold(6, Environment.TickCount64 - 2000);
            var r5 = P();
            Hold(6, Environment.TickCount64, 3);
            int mid = FbtWatch.ReadHold(shm, Environment.TickCount64, out bool mapped);
            Want($"fbtcal probe: FBTcal holding 6 (a fresh heartbeat) is its test {r4.State} with {r4.Held} (want Testing, 6); a heartbeat 2 s old is none {r5.State} " +
                 $"(want Ready); mid-write {mid} (want 0, the memory there {mapped}) -", r4 is { State: FbtState.Testing, Held: 6 } && r5.State == FbtState.Ready && mid == 0 && mapped);
            // VRChat calibrating: nothing held for 3 s - the card, ready the reason; then held, done
            w.VrcForTest(true, DateTime.Now);
            Hold(0, 0);
            P(1); P(1); P(1.1);
            var r6 = P();
            bool card = w.Notes.TryDequeue(out var note) && note is { Say: FbtTrack.Say.NotHeld, Why: FbtState.Ready } && r6.State == FbtState.NotHeld;
            Hold(6, Environment.TickCount64);
            var r7 = P();
            w.VrcForTest(false, DateTime.Now);
            Hold(6, Environment.TickCount64);
            var r8 = P();
            bool doneNote = w.Notes.TryDequeue(out var dn) && dn.Say == FbtTrack.Say.Done && dn.Done is { Held: true, Trackers: 6 };
            Want($"fbtcal probe: VRChat calibrating with nothing held - after 3 s the card (why: {note.Why}) and '{r6.State}' {card}; then held: '{r7.State}' " +
                 $"(want Calibrating); done: held {dn.Done?.Held}, today {r8.Calibrations} with FBTcal {r8.WithFbt} (want 1, 1) -",
                 card && r7.State == FbtState.Calibrating && doneNote && r8.Calibrations == 1 && r8.WithFbt == 1);
            // FBTcal 1.2's status memory: its capture counting down, sampling, its problems waiting, a capture's end as a note, its test
            Hold(0, 0);
            P();
            while (w.Notes.TryDequeue(out _)) { }
            using (var stMap = MemoryMappedFile.CreateNew(stName, 576))
            using (var sv = stMap.CreateViewAccessor(0, 576))
            {
                void St(int state, int countdown, int testLeft, int flags, int captures, int end, int trackers, string text = "")
                {
                    sv.Write(8, 1u);                                        // (odd: being written)
                    sv.Write(0, 0x41545346u);
                    sv.Write(4, 1u);
                    int[] f = { state, countdown, testLeft, flags, 6, 6, captures, end, trackers, text.Length };
                    for (int i = 0; i < f.Length; i++) sv.Write(12 + 4 * i, f[i]);
                    for (int i = 0; i < text.Length; i++) sv.Write(64 + 2 * i, text[i]);
                    sv.Write(8, 2u);
                }
                St(1, -1, -1, 5, 3, 1, 6);
                var s1 = P();
                bool quiet = w.Notes.IsEmpty;                               // (an FBTcal seen for the first time: its old captures are no news)
                St(3, 7, -1, 5, 3, 1, 6);
                var s2 = P();
                St(3, -1, -1, 5, 3, 1, 6);
                var s3 = P();
                const string probs = "left knee: moved during the capture (3.4 cm, 7°)";
                St(1, -1, -1, 7, 4, 2, 6, probs);
                var s4 = P();
                bool noteP = w.Notes.TryDequeue(out var np) && np is { Say: FbtTrack.Say.Capture, End: FbtCaptureEnd.Problems, Trackers: 6 } && np.Problems == probs;
                St(1, -1, -1, 5, 5, 1, 6);
                var s5 = P();
                bool noteS = w.Notes.TryDequeue(out var ns) && ns.End == FbtCaptureEnd.Saved && ns.Problems == null;
                St(4, -1, 14, 5, 5, 1, 6);
                var s6 = P();
                St(1, -1, -1, 1, 5, 1, 6);
                var s7 = P();
                // FBTcal calibrating by its own word, the log's line not read yet: its hold is the calibration's (not a test); FBTcal saying its
                // driver is not loaded: no driver, whatever is in the memory (FBTcal's own once it held a pose)
                P(5);
                St(2, -1, -1, 5, 5, 1, 6);
                Hold(6, Environment.TickCount64);
                var s9 = P();
                St(1, -1, -1, 4, 5, 1, 6);
                Hold(6, Environment.TickCount64);
                var s10 = P();
                Hold(0, 0);
                Want($"fbtcal status: holding while FBTcal says it calibrates - '{s9.State}' (want Calibrating); its driver not loaded in its word - '{s10.State}' " +
                     $"held {s10.Held} (want NoDriver, 0) -", s9.State == FbtState.Calibrating && s10 is { State: FbtState.NoDriver, Held: 0 });
                Want($"fbtcal status: ready {s1.State} from FBTcal's memory {s1.Remote}, {s1.Found}/{s1.InPose} trackers, its old captures quiet {quiet}; counting down " +
                     $"{s2.State} {s2.Countdown} s; sampling {s3.State}; problems waiting {s4.State} '{s4.Problems}' with their note {noteP}; saved: {s5.State}, its " +
                     $"note {noteS}; its test {s6.State} {s6.TestLeft} s; no pose in its word {s7.State} (want Ready, Capturing 7, Sampling, CheckCapture, Ready, " +
                     $"Testing 14, NoPose) -",
                     s1 is { State: FbtState.Ready, Remote: true, Found: 6, InPose: 6 } && quiet && s2 is { State: FbtState.Capturing, Countdown: 7 } &&
                     s3.State == FbtState.Sampling && s4 is { State: FbtState.CheckCapture, Pending: true } && s4.Problems == probs && noteP &&
                     s5.State == FbtState.Ready && s5.Problems == null && noteS && s6 is { State: FbtState.Testing, TestLeft: 14 } && s7.State == FbtState.NoPose);
            }
            var s8 = P();
            // its commands: an event set (the test's own); none there: not sent
            using (var ev = new EventWaitHandle(false, EventResetMode.AutoReset, cmdPrefix + "capture"))
            {
                bool sent = w.Send("capture"), got = ev.WaitOne(0), other = w.Send("test");
                Want($"fbtcal commands: its memory gone - an older FBTcal {!s8.Remote}; 'capture' sent {sent} and its event set {got}; 'test' with no such event not sent " +
                     $"{!other} -", !s8.Remote && sent && got && !other);
            }
            // no capture: no pose; SlimeVR's proportions set: ready again
            Hold(0, 0);
            File.Delete(Path.Combine(folder, "profile.json"));
            P(2.1);
            var r9 = P(2.1);
            File.WriteAllText(Path.Combine(folder, "settings.json"), "{\"pose_source\":\"slimevr\"}");
            File.SetLastWriteTimeUtc(Path.Combine(folder, "settings.json"), DateTime.UtcNow.AddSeconds(5));
            P(2.1);
            var r10 = P(2.1);
            mutex.Dispose(); mutex = null;
            P(2.1);
            var r11 = P(2.1);
            bool exists = FbtWatch.MutexExists(mtx);
            Want($"fbtcal probe: its capture gone - '{r9.State}' (want NoPose); SlimeVR's proportions set - '{r10.State}' from '{r10.Source}', feet '{r10.Stance}' (want Ready, " +
                 $"slimevr, NaN); FBTcal closed - '{r11.State}' (want Off), its mutex gone {!exists} -",
                 r9.State == FbtState.NoPose && r10.State == FbtState.Ready && r10.Source == "slimevr" && double.IsNaN(r10.Stance) && r11.State == FbtState.Off && !exists);
        }
        catch (Exception e) { Log.Error("fbtcal probe: " + e); Want("fbtcal probe: ran to the end", false); }
        finally
        {
            mutex?.Dispose();
            map?.Dispose();
            try { if (Directory.Exists(folder)) Directory.Delete(folder, true); } catch { }
        }
        int none = FbtWatch.ReadHold(shm, Environment.TickCount64, out bool gone);
        Want($"fbtcal probe: no such memory - nothing held {none == 0}, not there {!gone} -", none == 0 && !gone);
        // ---- the card's words ----
        string Card(FbtState why) { var c = FbtCards.Card(new FbtWatch.Note(FbtTrack.Say.NotHeld, why, null)); return c.Title + " | " + c.Content; }
        var cards = new[] { Card(FbtState.Off), Card(FbtState.NoDriver), Card(FbtState.NoPose), Card(FbtState.NotInstalled), Card(FbtState.Ready) };
        foreach (var c in cards) Log.Info("fbtcal card: " + c);
        bool words = !en || (cards[0] == "FBTcal is not holding the pose | FBTcal is not running - stand for this one, or start it on the watch." &&
                             cards[4] == "FBTcal is not holding the pose | VRChat is calibrating, but FBTcal did not take over - look at its panel.");
        bool distinct = new HashSet<string>(cards).Count == cards.Length;
        Want($"fbtcal card: every reason its own words {distinct}{(en ? $", as meant {words}" : "")} -", distinct && words);
        string Cap(FbtCaptureEnd e) { var c = FbtCards.Capture(new FbtWatch.Note(FbtTrack.Say.Capture, FbtState.Unknown, null, e, 6, e == FbtCaptureEnd.Problems ? Problems : null)); return c == null ? "null" : c.Title + " | " + c.Content; }
        var caps = new[] { Cap(FbtCaptureEnd.Saved), Cap(FbtCaptureEnd.Problems), Cap(FbtCaptureEnd.Discarded), Cap(FbtCaptureEnd.Cancelled), Cap(FbtCaptureEnd.NoTrackers), Cap(FbtCaptureEnd.SaveFailed) };
        foreach (var c in caps) Log.Info("fbtcal capture card: " + c);
        bool capWords = !en || (caps[0] == "Standing pose saved | 6 trackers - FBTcal uses it from now on." &&
                                caps[1] == "The capture has a problem | " + Problems + " - save it anyway or discard it on the watch.");
        Want($"fbtcal capture cards: every end its words {Array.IndexOf(caps, "null") < 0}{(en ? $", as meant {capWords}" : "")}; none for 'none' " +
             $"{FbtCards.Capture(new FbtWatch.Note(FbtTrack.Say.Capture, FbtState.Unknown, null)) == null} -",
             Array.IndexOf(caps, "null") < 0 && capWords && FbtCards.Capture(new FbtWatch.Note(FbtTrack.Say.Capture, FbtState.Unknown, null)) == null);
        // ---- the setting: not written until switched ----
        var opts = new JsonSerializerOptions { WriteIndented = true };
        string cfgJson = JsonSerializer.Serialize(new Config(), opts);
        var offCfg = JsonSerializer.Deserialize<Config>(JsonSerializer.Serialize(new Config { Fbt = new FbtConfig { Alerts = false } }, opts), opts);
        Want($"fbtcal setting: a new config writes none {!cfgJson.Contains("\"Fbt\"")}, its card on {FbtWatch.AlertsOn(new Config())}; switched off reads back off " +
             $"{!FbtWatch.AlertsOn(offCfg)} -", !cfgJson.Contains("\"Fbt\"") && FbtWatch.AlertsOn(new Config()) && !FbtWatch.AlertsOn(offCfg));
    }

    // per style: the face ready, the face holding, opened with Capture asking, opened with a capture's problems, opened with nothing held
    public static readonly List<(string tag, string[] shots)> Preview = new();

    static List<WatchWidget> Face() => new()
    {
        new() { Type = "fbtcal", X = 0, Y = 0, W = 2, H = 2 }, new() { Type = "fbtcal", X = 2, Y = 0, W = 2, H = 1 }, new() { Type = "fbtcal", X = 4, Y = 0, W = 1, H = 1 },
        new() { Type = "slimevr", X = 5, Y = 0 }, new() { Type = "time", X = 2, Y = 1, W = 2, H = 1 }, new() { Type = "battery", X = 4, Y = 1, W = 2, H = 1 },
        new() { Type = "net", X = 0, Y = 2, W = 2, H = 1 }, new() { Type = "room", X = 2, Y = 2, W = 2, H = 1 }, new() { Type = "volume", X = 4, Y = 2 }, new() { Type = "mic", X = 5, Y = 2 },
        new() { Type = "keyboard", X = 0, Y = 3 }, new() { Type = "desktops", X = 1, Y = 3 }, new() { Type = "recenter", X = 2, Y = 3 },
        new() { Type = "layout", X = 3, Y = 3 }, new() { Type = "night", X = 4, Y = 3 }, new() { Type = "settings", X = 5, Y = 3 },
    };

    public static void Run(WristPanel wrist, PanelData data, ConfigStore cfg, Gpu gpu, string dir, string tag)
    {
        var wcfg = cfg.Data.Wrist;
        var keep = (wcfg.Face, wcfg.Widgets, wcfg.Grid, wcfg.Pages, wcfg.Page, wcfg.Background);
        var (f0, fc0, n0) = (data.Fbt, cfg.Data.Fbt, data.Net);
        try
        {
            wcfg.Face = "custom";
            wcfg.Background = "panel";
            wcfg.Grid = null;
            wcfg.Pages = null;
            wcfg.Page = 0;
            wcfg.Widgets = Face();
            cfg.Data.Fbt = null;
            data.Net ??= NetViewTools.Fake();
            data.Fbt = Fake();
            wrist.Settle();
            wrist.Draw(data); wrist.Draw(data);
            string face = Path.Combine(dir, $"wrist_fbt{tag}.png");
            wrist.Surf.SavePng(gpu, face);
            string shown = wrist.FbtShown(data);
            wrist.OpenForTest("fbtcal");
            wrist.Draw(data); wrist.Draw(data);
            string open = Path.Combine(dir, $"wrist_open_fbt{tag}.png");
            wrist.Surf.SavePng(gpu, open);
            string row = wrist.FbtRowsShown(data);
            bool rowOk = row.StartsWith(Evening.ToString("t", System.Globalization.CultureInfo.CurrentCulture), StringComparison.Ordinal);
            void Tap(string id)
            {
                var p = wrist.ControlPoint(data, id);
                if (p is not { } pp) return;
                wrist.PointerMove(Hand.Left, pp); wrist.Draw(data);
                wrist.PointerButton(Hand.Left, PtrButton.Primary, true, pp); wrist.Draw(data);
                wrist.PointerButton(Hand.Left, PtrButton.Primary, false, pp); wrist.Draw(data);
                wrist.PointerLeave(Hand.Left); wrist.Draw(data);
            }
            // the cards' switch: off, then on again (the snapshot's own config); the button (no app: counted)
            bool OnNow() => FbtWatch.AlertsOn(cfg.Data);
            bool on0 = OnNow();
            Tap(Theme.Classic ? "wdf95al" : "wdfal");
            bool off = !OnNow();
            Tap(Theme.Classic ? "wdf95al" : "wdfal");
            bool on1 = OnNow();
            int opens = wrist.FbtOpens;
            Tap(Theme.Classic ? "wdf95op" : "wdfbo");
            bool button = wrist.FbtOpens == opens + 1;
            // FBTcal's own buttons (1.2+): Capture asks first (its picture), the second tap sends it; Test at once
            string Id(string modern) => Theme.Classic ? "wdf95" + modern[3..] : modern;
            wrist.FbtTestReset();
            Tap(Id("wdfcap"));
            bool asked = wrist.LastFbtCommand == null;
            wrist.Draw(data); wrist.Draw(data);
            string ask = Path.Combine(dir, $"wrist_open_fbt_ask{tag}.png");
            wrist.Surf.SavePng(gpu, ask);
            Tap(Id("wdfcap"));
            bool capture = wrist.LastFbtCommand == "capture";
            Tap(Id("wdftest"));
            bool test = wrist.LastFbtCommand == "test";
            wrist.CloseForTest();
            // a capture with problems: Save anyway, Discard
            data.Fbt = Check();
            wrist.Settle();
            wrist.OpenForTest("fbtcal");
            wrist.Draw(data); wrist.Draw(data);
            string check = Path.Combine(dir, $"wrist_open_fbt_check{tag}.png");
            wrist.Surf.SavePng(gpu, check);
            Tap(Id("wdfsave"));
            bool saveB = wrist.LastFbtCommand == "save";
            Tap(Id("wdfdis"));
            bool discard = wrist.LastFbtCommand == "discard";
            wrist.CloseForTest();
            // counting down: the face shows the seconds; opened, Cancel; an older FBTcal: no buttons of its own
            data.Fbt = Capturing();
            wrist.Settle();
            wrist.Draw(data); wrist.Draw(data);
            string countShown = wrist.FbtShown(data);
            wrist.Surf.SavePng(gpu, Path.Combine(dir, $"wrist_fbt_capture{tag}.png"));
            wrist.OpenForTest("fbtcal");
            wrist.Draw(data); wrist.Draw(data);
            Tap(Id("wdfcan"));
            bool cancel = wrist.LastFbtCommand == "cancel";
            wrist.CloseForTest();
            data.Fbt = Old();
            wrist.Settle();
            wrist.OpenForTest("fbtcal");
            wrist.Draw(data); wrist.Draw(data);
            bool oldNone = wrist.ControlPoint(data, Id("wdfcap")) == null && wrist.ControlPoint(data, Theme.Classic ? "wdf95op" : "wdfbo") != null;
            wrist.CloseForTest();
            Want($"fbtcal buttons{tag}: Capture asks first {asked}, the second tap sends it {capture}; Test {test}; a capture's problems: Save {saveB}, Discard " +
                 $"{discard}; counting down the face shows '{countShown}' (want '7'), Cancel {cancel}; an older FBTcal: only its tab's button {oldNone} -",
                 asked && capture && test && saveB && discard && countShown == "7" && cancel && oldNone);
            // holding: the face
            data.Fbt = Holding();
            wrist.Settle();
            wrist.Draw(data); wrist.Draw(data);
            string hold = Path.Combine(dir, $"wrist_fbt_hold{tag}.png");
            wrist.Surf.SavePng(gpu, hold);
            string holdShown = wrist.FbtShown(data);
            // nothing held while VRChat calibrates: opened
            data.Fbt = NotHeld();
            wrist.Settle();
            wrist.OpenForTest("fbtcal");
            wrist.Draw(data); wrist.Draw(data);
            string bad = Path.Combine(dir, $"wrist_open_fbt_notheld{tag}.png");
            wrist.Surf.SavePng(gpu, bad);
            wrist.CloseForTest();
            // off, nothing yet
            data.Fbt = Off();
            wrist.Settle();
            wrist.Draw(data); wrist.Draw(data);
            string offShown = wrist.FbtShown(data);
            wrist.Surf.SavePng(gpu, Path.Combine(dir, $"wrist_fbt_off{tag}.png"));
            data.Fbt = null;
            wrist.Settle();
            wrist.Draw(data); wrist.Draw(data);
            string none = wrist.FbtShown(data);
            // what a frame allocates at rest with only these widgets on the face (want 0)
            data.Fbt = Fake();
            wcfg.Widgets = Face().FindAll(x => x.Type == "fbtcal");
            wrist.Settle();
            var miss = Lang.Miss;
            Lang.Miss = null;
            for (int i = 0; i < 6; i++) wrist.Draw(data);
            long a0 = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 20; i++) wrist.Draw(data);
            long perFrame = (GC.GetAllocatedBytesForCurrentThread() - a0) / 20;
            if (Environment.GetEnvironmentVariable("ORBIT_PERF_TYPES") == "1") Tools.OnThisDayAllocTypes("fbt" + tag, () => wrist.Draw(data));
            Lang.Miss = miss;
            Want($"fbtcal view{tag}: the word '{shown}' (want '{Lang.C("fbtcal", "Ready")}'), holding '{holdShown}' (want '{Lang.T("Holding")}'), off '{offShown}' (want '{Lang.T("Off")}'), " +
                 $"nothing yet '{none}' (want '–'); opened, the newest calibration first {rowOk} ('{row}'); its card's switch on {on0}, a tap off {off}, again on {on1}; " +
                 $"its button taps {button} -",
                 shown == Lang.C("fbtcal", "Ready") && holdShown == Lang.T("Holding") && offShown == Lang.T("Off") && none == "–" && rowOk && on0 && off && on1 && button);
            Want($"fbtcal view{tag}: a frame at rest with only these widgets on the face {perFrame} B (want 0)", perFrame == 0);
            Preview.RemoveAll(p => p.tag == tag);
            Preview.Add((tag, new[] { face, hold, ask, check, bad }));
        }
        catch (Exception e) { Log.Error("fbtcal view: " + e); Want($"fbtcal view{tag}: ran to the end", false); }
        finally
        {
            wrist.CloseForTest();
            wrist.PointerLeave(Hand.Left);
            (data.Fbt, cfg.Data.Fbt, data.Net) = (f0, fc0, n0);
            (wcfg.Face, wcfg.Widgets, wcfg.Grid, wcfg.Pages, wcfg.Page, wcfg.Background) = keep;
        }
    }

    // the layout check's other states of the opened view
    static void States()
    {
        Tools.LayoutOpenStates["fbtcal"] = (new List<(string, Action<WristPanel, PanelData>)>
        {
            ("holding", (w, d) => d.Fbt = Holding()), ("notheld", (w, d) => d.Fbt = NotHeld()), ("off", (w, d) => d.Fbt = Off()),
            ("nodriver", (w, d) => d.Fbt = NoDriver()), ("nopose", (w, d) => d.Fbt = NoPose()), ("notinstalled", (w, d) => d.Fbt = NotInstalled()),
            ("none", (w, d) => d.Fbt = null), ("capturing", (w, d) => d.Fbt = Capturing()), ("sampling", (w, d) => d.Fbt = Sampling()),
            ("check", (w, d) => d.Fbt = Check()), ("testing", (w, d) => d.Fbt = Testing()), ("old", (w, d) => d.Fbt = Old()),
            ("asking", (w, d) => { d.Fbt = Fake(); w.FbtArmForTest(); }),
        }, (w, d) => d.Fbt = Fake());
    }

    // ORBIT_SNAP_ONLY=fbtcal: the data checks, the widget in every style with the layout check, the preview sheet - in seconds
    public static int Only(WristPanel wrist, PanelData data, ConfigStore cfg, Painter painter, Gpu gpu, string dir)
    {
        int failed0 = Tools.WantsFailed, layout = 0;
        var culture = System.Globalization.CultureInfo.CurrentCulture;
        System.Globalization.CultureInfo.CurrentCulture = Tools.SnapCulture;
        DataChecks(dir);
        States();
        foreach (var (style, tag) in new[] { ("modern", ""), ("classic", "_95"), ("xp", "_xp"), ("aero", "_aero"), ("mac", "_mac"), ("terminal", "_term"), (CyberHud.Id, "_cyber") })
        {
            cfg.Data.Appearance = new AppearanceConfig { Style = style, Clock24h = true };
            Theme.Apply(cfg.Data.Appearance);
            Run(wrist, data, cfg, gpu, dir, tag);
            data.Fbt = Fake();
            string f0 = cfg.Data.Wrist.Face;
            layout += Tools.LayoutCheckFor(wrist, data, cfg, painter, gpu, dir, tag.Length > 0 ? tag[1..] : "modern", "fbtcal");
            cfg.Data.Wrist.Face = f0;
            cfg.Data.Wrist.Widgets = null;
        }
        Tools.LayoutOpenStates.Remove("fbtcal");
        cfg.Data.Appearance = new AppearanceConfig { Clock24h = true };
        Theme.Apply(cfg.Data.Appearance);
        PreviewSheet(dir);
        System.Globalization.CultureInfo.CurrentCulture = culture;
        Log.Info($"layout fbtcal: {layout} problem(s) in every style");
        Log.Info("snapshot (fbtcal only) written to " + dir);
        return layout > 0 ? 1 : Tools.WantsExit(failed0);
    }

    // every style: the face ready, the face holding, opened with Capture asking, opened with a capture's problems, opened with nothing held -
    // one row a style
    public static void PreviewSheet(string dir)
    {
        if (Preview.Count == 0) return;
        const int W = 640, H = 440, Gap = 12, Label = 26;
        using var sheet = new Bitmap(5 * W + 6 * Gap, Preview.Count * (H + Label + Gap) + Gap);
        using (var g = Graphics.FromImage(sheet))
        {
            g.Clear(Color.FromArgb(255, 32, 34, 40));
            using var font = new Font("Segoe UI", 12, FontStyle.Bold, GraphicsUnit.Pixel);
            for (int i = 0; i < Preview.Count; i++)
            {
                var (t, shots) = Preview[i];
                float y = Gap + i * (H + Label + Gap);
                g.DrawString($"{(t.Length == 0 ? "modern" : t[1..])}: ready, holding the pose, opened - Capture asking, a capture's problems, nothing held while " +
                             "VRChat calibrates (made-up reports)", font, Brushes.White, Gap, y + 4);
                int k = 0;
                foreach (var f in shots)
                {
                    using (var b = new Bitmap(f)) g.DrawImage(b, Gap + k * (W + Gap), y + Label, W, H);
                    k++;
                }
            }
        }
        string path = Path.Combine(dir, "fbt_preview.png");
        sheet.Save(path, ImageFormat.Png);
        Log.Info("fbtcal: every style side by side: " + path);
    }
}
