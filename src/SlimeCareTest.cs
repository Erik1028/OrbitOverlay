using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;

namespace Orbit;

// --snapshot's part for the SlimeVR widget's put-on helper and charge plan (Sys/SlimePutOn.cs, Sys/SlimeCharge.cs, WristSlimeVr.cs,
// WristSlimeCharge.cs): the two on made-up minutes and snapshots - trackers coming on, Orbit started mid-session, SlimeVR v22's guard,
// trackers on their chargers, a manual mounting, a blip; sessions and drain learned, who is short in a session and between them - then the
// widget in every style: the face's strip (a tap asks, the second is the full reset; the mounting's opens the view), the opened guide
// and its Later, the plan's line; what a frame allocates; the layout states; the sheet.
static class SlimeCareTools
{
    static bool Want(string line, bool ok) => Tools.Want(line, ok);

    // Erik's six (SlimeVrViewTools.Fake), on (those 'on' says) or disconnected, none charging, edited
    static SlimeVrLink.Snapshot Snap(Func<int, bool> on, Action<SlimeVrLink.Snapshot> edit = null) => SlimeBodyTools.Copy(SlimeVrViewTools.Fake(), c =>
    {
        for (int i = 0; i < c.Trackers.Count; i++)
        {
            var t = c.Trackers[i];
            (t.Status, t.Voltage) = (on(i) ? SlimeVrLink.Ok : SlimeVrLink.Disconnected, 3.9f);
        }
        edit?.Invoke(c);
    });

    static bool All(int i) => true;
    static bool None(int i) => false;

    public static void PutOnChecks()
    {
        // coming on: all off at first, then one, two, three of the six a few seconds apart - put on at the third; the full reset done: the
        // mounting next; it done: over
        var p = new SlimePutOn();
        bool b0 = p.Update(0, Snap(None)), b1 = p.Update(70, Snap(i => i < 1)), b2 = p.Update(75, Snap(i => i < 2)), b3 = p.Update(80, Snap(i => i < 3));
        var full = p.Now;
        p.Update(90, Snap(All, c => (c.LastKind, c.LastAt, c.LastParts) = (1, 89, 0UL)));
        var mount = p.Now;
        p.Update(100, Snap(All, c => (c.LastKind, c.LastAt) = (2, 99)));
        var over = p.Now;
        // Orbit started mid-session: all on in the first snapshot - nothing, a while later either
        var mid = new SlimePutOn();
        bool m0 = mid.Update(0, Snap(All)), m1 = mid.Update(300, Snap(All));
        // v22's guard (no full reset since SlimeVR started): at once; given up after 10 minutes; not again while the guard stays
        var g = new SlimePutOn();
        bool g0 = g.Update(0, Snap(All, c => c.YawGuard = 1));
        var gStep = g.Now;
        g.Update(700, Snap(All, c => c.YawGuard = 1));
        var gGone = g.Now;
        bool g2 = g.Update(800, Snap(All, c => c.YawGuard = 1));
        // on their chargers: not on
        var ch = new SlimePutOn();
        ch.Update(0, Snap(None));
        bool c1 = ch.Update(90, Snap(All, c => { foreach (var t in c.Trackers) t.Voltage = 4.4f; }));
        // v22's mounting manual: no mounting step after the full reset
        var man = new SlimePutOn();
        man.Update(0, Snap(None, c => c.MountMethod = 1));
        man.Update(70, Snap(All, c => c.MountMethod = 1));
        man.Update(80, Snap(All, c => (c.MountMethod, c.LastKind, c.LastAt) = (1, 1, 79)));
        var manual = man.Now;
        // asleep 5 minutes (sitting still), all waking at once - not put on
        var sl = new SlimePutOn();
        sl.Update(0, Snap(All));
        sl.Update(10, Snap(All, c => { foreach (var t in c.Trackers) t.Status = SlimeVrLink.Sleeping; }));
        bool woke = sl.Update(310, Snap(All));
        // a blip: off 10 s and on again - not put on
        var bl = new SlimePutOn();
        bl.Update(0, Snap(All));
        bl.Update(10, Snap(None));
        bool blip = bl.Update(20, Snap(All));
        Want($"slimevr put on: coming on - began at the 1st/2nd/3rd {b1}/{b2}/{b3} (want False/False/True, untouched {b0}), {full} then {mount} then {over} " +
             $"(want Full Mount None); mid-session {m0}/{m1} (want False/False); v22's guard {g0} {gStep}, after 10 min {gGone}, again {g2} (want True Full None " +
             $"False); on chargers {c1} (want False); mounting manual: after the full reset {manual} (want None); waking {woke}, a blip {blip} (want False False) -",
            !b0 && !b1 && !b2 && b3 && full == SlimePutOn.Step.Full && mount == SlimePutOn.Step.Mount && over == SlimePutOn.Step.None && !m0 && !m1 && g0 &&
            gStep == SlimePutOn.Step.Full && gGone == SlimePutOn.Step.None && !g2 && !c1 && manual == SlimePutOn.Step.None && !woke && !blip);
    }

    public static void ChargeChecks()
    {
        static string F(float v) => v.ToString("0.#", System.Globalization.CultureInfo.InvariantCulture);
        var on = Snap(All, c => { foreach (var t in c.Trackers) t.Drain = 10; });
        var off = Snap(None);
        // a 2 h session, its boards falling 10 % an hour: learned; a 4 h one: a third of the way; a 10 min one: not counted
        var c = new SlimeCharge();
        c.Update(0, on); c.Update(7200, on); c.Update(7201, off); c.Update(7700, off);
        float before = c.UsualMin;
        c.Update(7801, off);
        (float first, float drain, bool learned) = (c.UsualMin, c.UsualDrain, c.Learned);
        c.Saved();
        c.Update(10000, on); c.Update(24400, on); c.Update(24401, off); c.Update(25001, off);
        float second = c.UsualMin;
        c.Update(30000, on); c.Update(30600, on); c.Update(30601, off); c.Update(31201, off);
        float third = c.UsualMin;
        // between sessions (the usual 160 min): 20 % at 10 % an hour lasts 2 h - short; 40 % - not; on its charger - not
        var t20 = new SlimeVrLink.Tracker { Battery = 20, Status = SlimeVrLink.Disconnected };
        var t40 = new SlimeVrLink.Tracker { Battery = 40, Status = SlimeVrLink.Disconnected };
        var tch = new SlimeVrLink.Tracker { Battery = 5, Status = SlimeVrLink.Ok, Voltage = 4.4f };
        bool s20 = c.Short(t20, 40000), s40 = c.Short(t40, 40000), sch = c.Short(tch, 40000);
        // an hour into a session: 100 min left - 90 min of battery is short, 120 not
        c.Update(50000, on);
        c.Update(53600, on);
        var t90 = new SlimeVrLink.Tracker { Battery = 30, LeftMin = 90, Status = SlimeVrLink.Ok, Voltage = 3.9f };
        var t120 = new SlimeVrLink.Tracker { Battery = 40, LeftMin = 120, Status = SlimeVrLink.Ok, Voltage = 3.9f };
        float left = c.Left(53600);
        bool s90 = c.Short(t90, 53600), s120 = c.Short(t120, 53600);
        Want($"slimevr charge: a 2 h session - not yet ended {F(before)} (want 0), then {F(first)} min, {F(drain)} %/h, learned {learned} (want 120 10 True); a 4 h " +
             $"one {F(second)} (want 160), 10 min {F(third)} (want 160); between sessions 20 % short {s20}, 40 % {s40}, charging {sch} (want True False False); an hour " +
             $"in, {F(left)} min left (want 100): 90 min short {s90}, 120 min {s120} (want True False) -",
            before == 0 && first == 120 && drain == 10 && learned && second == 160 && third == 160 && s20 && !s40 && !sch && left == 100 && s90 && !s120);
    }

    // an hour into a session of the usual 3 h, 12 % an hour: Erik's six - both ankles short (23 % and 12 %)
    public static SlimeCharge Plan(SlimeVrLink.Snapshot s, double into = 3600)
    {
        var c = new SlimeCharge(SlimeCharge.DefaultMin, SlimeCharge.DefaultDrain);
        c.Update(Clock.Now - into, s);
        c.Update(Clock.Now, s);
        return c;
    }

    // every battery at 90 %
    public static SlimeVrLink.Snapshot Full() => SlimeBodyTools.Copy(SlimeVrViewTools.Fake(), c => { foreach (var t in c.Trackers) t.Battery = 90; });

    public static readonly List<(string tag, string[] files)> Preview = new();
    static readonly string[] Shots = { "face_puton", "open_puton", "open_mount", "face_mount", "open_plan", "open_plan_ok" };

    public static void Run(WristPanel wrist, PanelData data, ConfigStore cfg, Gpu gpu, string dir, string tag)
    {
        var wcfg = cfg.Data.Wrist;
        var keep = (wcfg.Face, wcfg.Widgets, wcfg.Grid, wcfg.Pages, wcfg.Page, wcfg.Background);
        var (s0, p0, r0, l0, u0, ua0, ch0) = (data.SlimeVr, data.SlimePose, wrist.OnSlimeReset, data.SlimeLying, data.SlimePutOn, data.SlimePutOnAt, data.SlimeCharge);
        var files = Shots.Select(s => Path.Combine(dir, $"wrist_slimevr_{s}{tag}.png")).ToArray();
        try
        {
            wcfg.Face = "custom"; wcfg.Background = "panel"; wcfg.Grid = null; wcfg.Pages = null; wcfg.Page = 0;
            wcfg.Widgets = new List<WatchWidget>
            {
                new() { Type = "slimevr", X = 0, Y = 0, W = 2, H = 2 }, new() { Type = "slimevr", X = 2, Y = 0, W = 2, H = 1 }, new() { Type = "slimevr", X = 4, Y = 0, W = 1, H = 1 },
            };
            (wrist.OnSlimeReset, data.SlimeLying, data.SlimePose) = (null, false, null);
            void Shot(int i) { wrist.Settle(); wrist.Draw(data); wrist.Draw(data); wrist.Surf.SavePng(gpu, files[i]); }
            // just put on: the face's strip - a first tap asks, the second is the full reset
            data.SlimeVr = SlimeVrViewTools.Fake();
            data.SlimeCharge = Plan(data.SlimeVr);
            (data.SlimePutOn, data.SlimePutOnAt) = (SlimePutOn.Step.Full, Clock.Now);
            wrist.CloseForTest();
            Shot(0);
            int lead = wrist.SlimeLeadNow(data), armed = -1, sent = -1;
            if (wrist.SlimeLiePoint(data) is { } sp)
            {
                SlimeVrViewTools.Tap(wrist, data, sp);
                armed = wrist.SlimeArmed;
                SlimeVrViewTools.Tap(wrist, data, sp);
                sent = wrist.LastSlimeReset;
            }
            // opened: the guide, the full reset lit; Later sends it away (the face's strip too)
            wrist.OpenForTest("slimevr");
            wrist.SlimeSetBody(false);
            Shot(1);
            string guide = wrist.SlimeGuide(data);
            if (wrist.ControlPoint(data, "wsvlater") is { } lp) SlimeVrViewTools.Tap(wrist, data, lp);
            string later = wrist.SlimeGuide(data);
            int leadLater = wrist.SlimeLeadNow(data);
            // the mounting next: the guide; on the face its strip opens the view
            (data.SlimePutOn, data.SlimePutOnAt) = (SlimePutOn.Step.Mount, Clock.Now + 1);
            Shot(2);
            string mountGuide = wrist.SlimeGuide(data);
            wrist.CloseForTest();
            Shot(3);
            bool opened = false;
            if (wrist.SlimeLiePoint(data) is { } mp) { SlimeVrViewTools.Tap(wrist, data, mp); opened = wrist.IsOpen; }
            wrist.CloseForTest();
            // the charge plan: both ankles short an hour into the session; all at 90 %: every one lasts
            (data.SlimePutOn, data.SlimePutOnAt) = (SlimePutOn.Step.None, -1);
            wrist.OpenForTest("slimevr");
            Shot(4);
            string plan = wrist.SlimePlanText(data);
            bool shortOne = wrist.SlimePlanShort(data);
            data.SlimeVr = Full();
            data.SlimeCharge = Plan(data.SlimeVr);
            Shot(5);
            string planOk = wrist.SlimePlanText(data);
            wrist.CloseForTest();
            // what a frame allocates: the face with the strip, the opened view with the plan (want 0 each)
            using var appOnly = Tools.AppAllocs();
            data.SlimeVr = SlimeVrViewTools.Fake();
            data.SlimeCharge = Plan(data.SlimeVr);
            (data.SlimePutOn, data.SlimePutOnAt) = (SlimePutOn.Step.Full, Clock.Now + 2);
            wrist.Settle();
            for (int i = 0; i < 6; i++) wrist.Draw(data);
            long a0 = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 20; i++) wrist.Draw(data);
            long face = (GC.GetAllocatedBytesForCurrentThread() - a0) / 20;
            (data.SlimePutOn, data.SlimePutOnAt) = (SlimePutOn.Step.None, -1);
            wrist.OpenForTest("slimevr");
            for (int i = 0; i < 6; i++) wrist.Draw(data);
            a0 = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 20; i++) wrist.Draw(data);
            long open = (GC.GetAllocatedBytesForCurrentThread() - a0) / 20;
            if (Environment.GetEnvironmentVariable("ORBIT_PERF_TYPES") == "1") Tools.SlimeAllocTypes("slimevr plan" + tag, () => wrist.Draw(data));
            wrist.CloseForTest();
            Want($"slimevr put on view{tag}: the face puts the full reset first ({lead}, want 1) - a first tap asks ({armed}, want 1), the second sends ({sent}, " +
                 $"want 1); opened '{guide}' (want 'PutOn: ...'), Later: '{later}' and the face {leadLater} (want '' -1); the mounting next '{mountGuide}' (want " +
                 $"'Ready: ...'), its strip opens the view {opened} -",
                lead == 1 && armed == 1 && sent == 1 && guide != null && guide.StartsWith("PutOn: ", StringComparison.Ordinal) && later == null && leadLater == -1 &&
                mountGuide != null && mountGuide.StartsWith("Ready: ", StringComparison.Ordinal) && opened);
            Want($"slimevr charge view{tag}: '{plan}' short {shortOne} (want 'Won't last the session: Left ankle, Right ankle' True); all at 90 %: '{planOk}' (want " +
                 $"'Every tracker lasts your usual ~3 h') -",
                plan == "Won't last the session: Left ankle, Right ankle" && shortOne && planOk == "Every tracker lasts your usual ~3 h");
            Want($"slimevr put on / charge view{tag}: a frame of the face with the strip {face} B, opened with the plan {open} B (want 0 each)", face == 0 && open == 0);
            Preview.RemoveAll(x => x.tag == tag);
            Preview.Add((tag, files));
        }
        catch (Exception e) { Log.Error("slimevr put on / charge view: " + e); Want($"slimevr put on / charge view{tag}: ran to the end", false); }
        finally
        {
            wrist.SlimeSetBody(false);
            wrist.CloseForTest();
            wrist.PointerLeave(Hand.Left);
            (data.SlimeVr, data.SlimePose, wrist.OnSlimeReset, data.SlimeLying, data.SlimePutOn, data.SlimePutOnAt, data.SlimeCharge) = (s0, p0, r0, l0, u0, ua0, ch0);
            (wcfg.Face, wcfg.Widgets, wcfg.Grid, wcfg.Pages, wcfg.Page, wcfg.Background) = keep;
        }
    }

    // the layout check's states of the opened widget
    public static List<(string name, Action<WristPanel, PanelData> set)> LayoutStates() => new()
    {
        ("puton", (w, d) => { d.SlimeVr = SlimeVrViewTools.Fake(); d.SlimeCharge = Plan(d.SlimeVr); (d.SlimePutOn, d.SlimePutOnAt) = (SlimePutOn.Step.Full, Clock.Now + 10); }),
        ("puton_mount", (w, d) => { d.SlimeVr = SlimeVrViewTools.Fake(); (d.SlimePutOn, d.SlimePutOnAt) = (SlimePutOn.Step.Mount, Clock.Now + 11); }),
        ("plan_short", (w, d) => { d.SlimeVr = SlimeVrViewTools.Fake(); d.SlimeCharge = Plan(d.SlimeVr); }),
        ("plan_ok", (w, d) => { d.SlimeVr = Full(); d.SlimeCharge = Plan(d.SlimeVr); }),
    };

    // (the states' undoing, with the Trackers side's)
    public static void Unset(PanelData d) => (d.SlimePutOn, d.SlimePutOnAt, d.SlimeCharge) = (SlimePutOn.Step.None, -1, null);

    // every style's put-on and plan side by side, one row a style
    public static void PreviewSheet(string dir)
    {
        if (Preview.Count == 0) return;
        const int W = 360, H = 248, Gap = 10, Label = 22;
        using var sheet = new Bitmap(Shots.Length * W + (Shots.Length + 1) * Gap, Preview.Count * (H + Label + Gap) + Gap);
        using (var g = Graphics.FromImage(sheet))
        {
            g.Clear(Color.FromArgb(255, 32, 34, 40));
            g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
            using var font = new Font("Segoe UI", 12, FontStyle.Bold, GraphicsUnit.Pixel);
            for (int i = 0; i < Preview.Count; i++)
            {
                var (t, files) = Preview[i];
                float y = Gap + i * (H + Label + Gap);
                g.DrawString($"{(t.Length == 0 ? "modern" : t[1..])}: just put on - the face, opened; the mounting next - opened, the face; the charge plan - two short, all " +
                             "lasting (made-up)", font, Brushes.White, Gap, y + 3);
                for (int k = 0; k < files.Length; k++)
                    if (File.Exists(files[k])) using (var b = new Bitmap(files[k])) g.DrawImage(b, Gap + k * (W + Gap), y + Label, W, H);
            }
        }
        string path = Path.Combine(dir, "slimevr_care_preview.png");
        sheet.Save(path, ImageFormat.Png);
        Log.Info("slimevr: the put-on helper and the charge plan in every style: " + path);
    }
}

static partial class Tools
{
    // ORBIT_SNAP_ONLY=slimecare: the put-on helper and the charge plan alone - the two on made-up minutes, every style's pictures, taps,
    // allocations and layout (their states), the sheet. A short check while working on them.
    static int SlimeCareOnly(WristPanel wrist, PanelData data, ConfigStore cfg, Painter painter, Gpu gpu, string dir)
    {
        int failed0 = WantsFailed, layout = 0;
        var culture = System.Globalization.CultureInfo.CurrentCulture;
        System.Globalization.CultureInfo.CurrentCulture = SnapCulture;
        SlimeCareTools.PutOnChecks();
        SlimeCareTools.ChargeChecks();
        LayoutOpenStates["slimevr"] = (SlimeCareTools.LayoutStates(), (w, d) =>
        {
            w.SlimeSetBody(false);
            d.SlimeVr = SlimeVrViewTools.Fake();
            d.SlimePose = null;
            SlimeCareTools.Unset(d);
        });
        foreach (var (style, tag) in new[] { ("modern", ""), ("classic", "_95"), ("xp", "_xp"), ("aero", "_aero"), ("mac", "_mac"), ("terminal", "_term"), (CyberHud.Id, "_cyber") })
        {
            cfg.Data.Appearance = new AppearanceConfig { Style = style, Clock24h = true };
            Theme.Apply(cfg.Data.Appearance);
            SlimeCareTools.Run(wrist, data, cfg, gpu, dir, tag);
            data.SlimeVr = SlimeVrViewTools.Fake();
            string f0 = cfg.Data.Wrist.Face;
            layout += LayoutCheckRun(wrist, data, cfg, painter, gpu, dir, tag.Length > 0 ? tag[1..] : "modern", onlyKind: "slimevr");
            cfg.Data.Wrist.Face = f0;
            cfg.Data.Wrist.Widgets = null;
        }
        LayoutOpenStates.Remove("slimevr");
        cfg.Data.Appearance = new AppearanceConfig { Clock24h = true };
        Theme.Apply(cfg.Data.Appearance);
        SlimeCareTools.PreviewSheet(dir);
        System.Globalization.CultureInfo.CurrentCulture = culture;
        Log.Info($"layout slimecare: {layout} problem(s) in every style");
        Log.Info("snapshot (slimecare only) written to " + dir);
        return layout > 0 ? 1 : WantsExit(failed0);
    }
}
