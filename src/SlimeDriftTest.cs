using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;

namespace Orbit;

// --snapshot's part for the SlimeVR widget's Drift side (WristSlimeDrift.cs, Sys/SlimeDrift.cs): the speed's arithmetic on made-up
// minutes, the reader on Stay Aligned's table in both dialects (a 0 correction left out, as FlatBuffers leaves it), the side in every
// style - made-up trackers (one fine, one measuring, one amber, one red, one without a reading; all steady; none read) - its pictures, the
// worst picked, a tap on its tab, what a frame allocates, its layout states; the sheet.
static class SlimeDriftTools
{
    static bool Want(string line, bool ok) => Tools.Want(line, ok);

    // Erik's six (SlimeVrViewTools.Fake) drifting: the chest a little, the hip measuring (its first 2 minutes), the left thigh amber (14°,
    // 6°/10 min), the right thigh fine, the left ankle red (22.5°, 11°/10 min), the right ankle without a reading
    public static SlimeVrLink.Snapshot Drifting() => With(new[] { (1.2f, 0.4f), (3.4f, float.NaN), (-14f, 6.1f), (4f, -1.2f), (22.5f, 11f), (float.NaN, float.NaN) });

    // all of them under 10° and 5°/10 min
    public static SlimeVrLink.Snapshot Steady() => With(new[] { (0.6f, 0.2f), (1.1f, 0.3f), (2f, 0.5f), (0.9f, -0.1f), (1.6f, 0.4f), (0.3f, 0f) });

    static SlimeVrLink.Snapshot With((float yaw, float rate)[] d) => SlimeBodyTools.Copy(SlimeVrViewTools.Fake(), c =>
    {
        for (int i = 0; i < c.Trackers.Count && i < d.Length; i++) (c.Trackers[i].Yaw, c.Trackers[i].Rate) = d[i];
    });

    static string F(float v) => float.IsNaN(v) ? "NaN" : v.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture);
    static bool Near(float v, float want) => !float.IsNaN(v) && MathF.Abs(v - want) < 0.05f;

    // the speed: 0.5° a minute, a reading a second - none for its first 2 minutes, then 5°/10 min; turned the other way after 15 minutes,
    // the last 10 minutes only; a reset clears it; the correction back at about 0 by itself (a reset the link did not hear of) too
    public static void MathChecks()
    {
        var sd = new SlimeDrift();
        float at90 = float.NaN;
        for (int s = 0; s <= 900; s++)
        {
            sd.Add(s, 1, 1, 0.5f * s / 60);
            if (s == 90) at90 = sd.Rate(s, 1, 1);
        }
        float at15 = sd.Rate(900, 1, 1);
        for (int s = 901; s <= 1500; s++) sd.Add(s, 1, 1, 7.5f - 0.3f * (s - 900) / 60);
        float back = sd.Rate(1500, 1, 1), other = sd.Rate(1500, 2, 1);
        sd.Clear();
        float cleared = sd.Rate(1500, 1, 1);
        var sd2 = new SlimeDrift();
        for (int s = 0; s <= 300; s++) sd2.Add(s, 2, 1, 3 + s / 60f);
        float before = sd2.Rate(300, 2, 1);
        sd2.Add(311, 2, 1, 0.1f);
        float after = sd2.Rate(311, 2, 1);
        Want($"slimevr drift: 0.5°/min - at 90 s {F(at90)} (want NaN), over 15 min {F(at15)} (want 5), turned back after it {F(back)} (want -3: the last 10 min), " +
             $"another tracker {F(other)} (want NaN); a reset {F(cleared)} (want NaN); 3° + 1°/min {F(before)} (want 10), back at 0 by itself {F(after)} (want NaN) -",
            float.IsNaN(at90) && Near(at15, 5) && Near(back, -3) && float.IsNaN(other) && float.IsNaN(cleared) && Near(before, 10) && float.IsNaN(after));
    }

    // the reader: Stay Aligned's corrections in an update of each dialect (12.5°, a 0 left out of the table, -3.25°, none sent)
    public static void ReaderChecks()
    {
        foreach (var d in new[] { SolarXr.Dialect.V21, SolarXr.Dialect.V22 })
        {
            try
            {
                var six = SlimeVrViewTools.SixTrackers.Select((t, i) => t with { Yaw = i switch { 0 => 12.5f, 1 => 0f, 2 => -3.25f, _ => float.NaN } }).ToArray();
                var got = new List<SlimeVrLink.Tracker>();
                var news = default(SolarXr.ResetNews);
                var dd = SolarXr.Dialect.Unknown;
                bool f = SolarXr.Read(SlimeVrViewTools.Update(d, six), got, ref news, ref dd);
                string yaws = string.Join(" ", got.Select(t => F(t.Yaw)));
                Want($"slimevr drift reader {d}: an update {f}, dialect {dd}, the corrections '{yaws}' (want '12.5 0 -3.25 NaN NaN NaN') -",
                    f && dd == d && yaws == "12.5 0 -3.25 NaN NaN NaN");
            }
            catch (Exception e) { Log.Error($"slimevr drift reader {d}: {e}"); Want($"slimevr drift reader {d}: read", false); }
        }
    }

    public static readonly List<(string tag, string[] files)> Preview = new();
    static readonly string[] Shots = { "drift", "drift_steady", "drift_none" };

    public static void Run(WristPanel wrist, PanelData data, ConfigStore cfg, Gpu gpu, string dir, string tag)
    {
        var wcfg = cfg.Data.Wrist;
        var keep = (wcfg.Face, wcfg.Widgets, wcfg.Grid, wcfg.Pages, wcfg.Page, wcfg.Background);
        var (s0, p0, r0, l0) = (data.SlimeVr, data.SlimePose, wrist.OnSlimeReset, data.SlimeLying);
        var files = Shots.Select(s => Path.Combine(dir, $"wrist_open_slimevr_{s}{tag}.png")).ToArray();
        try
        {
            wcfg.Face = "custom"; wcfg.Background = "panel"; wcfg.Grid = null; wcfg.Pages = null; wcfg.Page = 0;
            wcfg.Widgets = new List<WatchWidget> { new() { Type = "slimevr", X = 0, Y = 0, W = 2, H = 2 } };
            (wrist.OnSlimeReset, data.SlimeLying, data.SlimePose) = (null, false, null);
            void Shot(int i) { wrist.Settle(); wrist.Draw(data); wrist.Draw(data); wrist.Surf.SavePng(gpu, files[i]); }
            // the Drift tab tapped (the retro windows' Drift button, the others' tab, the Terminal's [F3] key)
            data.SlimeVr = Drifting();
            wrist.OpenForTest("slimevr");
            wrist.SlimeSetBody(false);
            wrist.Draw(data);
            string tab = Theme.Classic && Theme.Retro != RetroStyle.Terminal ? "wsv95drift" : "wsvtab2";
            if (wrist.ControlPoint(data, tab) is { } tp) SlimeVrViewTools.Tap(wrist, data, tp);
            bool tapped = wrist.SlimeDriftShown;
            wrist.SlimeSetDrift(true);
            Shot(0);
            string worst = wrist.SlimeDriftWorst(data), thigh = wrist.SlimeDriftRow(data, 2), hip = wrist.SlimeDriftRow(data, 1), right = wrist.SlimeDriftRow(data, 5);
            int worstRow = wrist.SlimeDriftWorstRow(data);
            data.SlimeVr = Steady();
            Shot(1);
            string steady = wrist.SlimeDriftWorst(data);
            int steadyRow = wrist.SlimeDriftWorstRow(data);
            data.SlimeVr = SlimeVrViewTools.Fake();
            Shot(2);
            string none = wrist.SlimeDriftWorst(data);
            // what a frame allocates on the side at rest (want 0)
            using var appOnly = Tools.AppAllocs();
            data.SlimeVr = Drifting();
            wrist.Settle();
            for (int i = 0; i < 6; i++) wrist.Draw(data);
            long a0 = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 20; i++) wrist.Draw(data);
            long rest = (GC.GetAllocatedBytesForCurrentThread() - a0) / 20;
            if (Environment.GetEnvironmentVariable("ORBIT_PERF_TYPES") == "1") Tools.SlimeAllocTypes("slimevr drift" + tag, () => wrist.Draw(data));
            // the Trackers tab again: the Drift side off
            wrist.SlimeSetBody(false);
            bool off = !wrist.SlimeDriftShown;
            wrist.CloseForTest();
            Want($"slimevr drift view{tag}: its tab tapped {tapped}; the worst row {worstRow} '{worst}' (want 4 'Left ankle drifts the most'), the left thigh '{thigh}', " +
                 $"the hip '{hip}', the right ankle '{right}'; steady {steadyRow} '{steady}' (want -1 'Every tracker holds steady'); none read '{none}' (want ''); " +
                 $"the Trackers tab turns it off {off} -",
                tapped && worstRow == 4 && worst == "Left ankle drifts the most" && thigh == "Left thigh 14° 6.1°/10 min Warn" && hip == "Hip 3.4° measuring Ok" &&
                right == "Right ankle –  Ok" && steadyRow == -1 && steady == "Every tracker holds steady" && none == "" && off);
            Want($"slimevr drift view{tag}: a frame of the Drift side at rest {rest} B (want 0)", rest == 0);
            Preview.RemoveAll(p => p.tag == tag);
            Preview.Add((tag, files));
        }
        catch (Exception e) { Log.Error("slimevr drift view: " + e); Want($"slimevr drift view{tag}: ran to the end", false); }
        finally
        {
            wrist.SlimeSetBody(false);
            wrist.CloseForTest();
            wrist.PointerLeave(Hand.Left);
            (data.SlimeVr, data.SlimePose, wrist.OnSlimeReset, data.SlimeLying) = (s0, p0, r0, l0);
            (wcfg.Face, wcfg.Widgets, wcfg.Grid, wcfg.Pages, wcfg.Page, wcfg.Background) = keep;
        }
    }

    // the layout check's states of the opened widget (with the Body side's: Tools.LayoutOpenStates)
    public static List<(string name, Action<WristPanel, PanelData> set)> LayoutStates() => new()
    {
        ("drift", (w, d) => { d.SlimeVr = Drifting(); d.SlimePose = null; w.SlimeSetDrift(true); }),
        ("drift_steady", (w, d) => { d.SlimeVr = Steady(); d.SlimePose = null; w.SlimeSetDrift(true); }),
        ("drift_none", (w, d) => { d.SlimeVr = SlimeVrViewTools.Fake(); d.SlimePose = null; w.SlimeSetDrift(true); }),
    };

    // every style's Drift side side by side, one row a style
    public static void PreviewSheet(string dir)
    {
        if (Preview.Count == 0) return;
        const int W = 480, H = 330, Gap = 10, Label = 22;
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
                g.DrawString($"{(t.Length == 0 ? "modern" : t[1..])}: Drift - an amber and a red one, one measuring, one unread; all steady; none read (made-up)", font,
                    Brushes.White, Gap, y + 3);
                for (int k = 0; k < files.Length; k++)
                    if (File.Exists(files[k])) using (var b = new Bitmap(files[k])) g.DrawImage(b, Gap + k * (W + Gap), y + Label, W, H);
            }
        }
        string path = Path.Combine(dir, "slimevr_drift_preview.png");
        sheet.Save(path, ImageFormat.Png);
        Log.Info("slimevr: the Drift side in every style: " + path);
    }
}

static partial class Tools
{
    // the opened SlimeVR widget's layout states: the Body side's, the Drift side's, the put-on helper's and the charge plan's
    static List<(string name, Action<WristPanel, PanelData> set)> SlimeLayoutStates() =>
        SlimeBodyTools.LayoutStates().Concat(SlimeDriftTools.LayoutStates()).Concat(SlimeCareTools.LayoutStates()).ToList();

    // ORBIT_SNAP_ONLY=slimedrift: the Drift side alone - the speed's arithmetic, the reader, every style's pictures, allocations and layout
    // (its states), the sheet. A short check while working on it.
    static int SlimeDriftOnly(WristPanel wrist, PanelData data, ConfigStore cfg, Painter painter, Gpu gpu, string dir)
    {
        int failed0 = WantsFailed, layout = 0;
        var culture = System.Globalization.CultureInfo.CurrentCulture;
        System.Globalization.CultureInfo.CurrentCulture = SnapCulture;
        SlimeDriftTools.MathChecks();
        SlimeDriftTools.ReaderChecks();
        LayoutOpenStates["slimevr"] = (SlimeDriftTools.LayoutStates(), (w, d) =>
        {
            w.SlimeSetBody(false);
            d.SlimeVr = SlimeVrViewTools.Fake();
            d.SlimePose = null;
        });
        foreach (var (style, tag) in new[] { ("modern", ""), ("classic", "_95"), ("xp", "_xp"), ("aero", "_aero"), ("mac", "_mac"), ("terminal", "_term"), (CyberHud.Id, "_cyber") })
        {
            cfg.Data.Appearance = new AppearanceConfig { Style = style, Clock24h = true };
            Theme.Apply(cfg.Data.Appearance);
            SlimeDriftTools.Run(wrist, data, cfg, gpu, dir, tag);
            data.SlimeVr = SlimeVrViewTools.Fake();
            string f0 = cfg.Data.Wrist.Face;
            layout += LayoutCheckRun(wrist, data, cfg, painter, gpu, dir, tag.Length > 0 ? tag[1..] : "modern", onlyKind: "slimevr");
            cfg.Data.Wrist.Face = f0;
            cfg.Data.Wrist.Widgets = null;
        }
        LayoutOpenStates.Remove("slimevr");
        cfg.Data.Appearance = new AppearanceConfig { Clock24h = true };
        Theme.Apply(cfg.Data.Appearance);
        SlimeDriftTools.PreviewSheet(dir);
        System.Globalization.CultureInfo.CurrentCulture = culture;
        Log.Info($"layout slimedrift: {layout} problem(s) in every style");
        Log.Info("snapshot (slimedrift only) written to " + dir);
        return layout > 0 ? 1 : WantsExit(failed0);
    }
}
