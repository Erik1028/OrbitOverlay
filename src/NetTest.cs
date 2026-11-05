using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Text.Json;

namespace Orbit;

// --snapshot's part for the Internet widget (Sys/NetWatch.cs, WristNet.cs, OrbitApp.Net.cs): the stalls from made-up seconds, VRChat's
// drop from made-up log lines, the cards' words, internet.json written and read back (in the snapshot's own folder), and the widget and
// opened in every style on made-up reports. Nothing is pinged, nothing asked of Cloudflare, the real internet.json never touched.
static class NetViewTools
{
    static bool Want(string line, bool ok) => Tools.Want(line, ok);

    static readonly DateTime Evening = DateTime.Today.AddHours(20).AddMinutes(41);

    // a made-up evening: ~40 ms with the router at 1 ms; a stall of 6 s (4 of them without an answer) 3 minutes ago, VRChat dropping you
    // with it; a slow patch a minute ago; earlier a drop with the internet fine, a 3 s stall, a new address on its own
    public static NetReport Fake() => NetReport.Fake(NetState.Ok, 38, 1, NetReport.History, Sample,
        new NetEvent { Kind = NetEvent.Kinds.Stall, At = Evening.AddMinutes(-3), Seconds = 6, Lost = 4, Worst = 900, Kick = true, NewIp = true },
        new NetEvent { Kind = NetEvent.Kinds.Kick, At = Evening.AddMinutes(-41), Kick = true },
        new NetEvent { Kind = NetEvent.Kinds.Stall, At = Evening.AddMinutes(-89), Seconds = 3, Worst = 1400 },
        new NetEvent { Kind = NetEvent.Kinds.NewIp, At = Evening.AddMinutes(-150), NewIp = true });

    static (int gw, int net) Sample(int i)
    {
        int net = 36 + (int)(6 * MathF.Sin(i / 9f) + 3 * MathF.Sin(i / 2.3f));
        if (i >= 420 && i <= 425) net = i == 420 ? 900 : i == 425 ? 650 : -1;
        else if (i >= 540 && i <= 544) net = 260 + 40 * (i - 540);
        return (1 + (i % 17 == 0 ? 1 : 0), net);
    }

    // the internet gone 9 s now, the router answering
    public static NetReport Down() => NetReport.Fake(NetState.Down, -1, 1, NetReport.History, i => i >= NetReport.History - 9 ? (1, -1) : Sample(i),
        new NetEvent { Kind = NetEvent.Kinds.Stall, At = DateTime.Now.AddSeconds(-9), Seconds = 9, Lost = 9, Open = true },
        new NetEvent { Kind = NetEvent.Kinds.Stall, At = Evening.AddMinutes(-89), Seconds = 3, Worst = 1400 });

    // the router gone too (a cable out)
    public static NetReport Lan() => NetReport.Fake(NetState.NoRouter, -1, -1, 40, i => i >= 35 ? (-1, -1) : (1, 40));

    // a slow patch going on: 620 ms
    public static NetReport Slow() => NetReport.Fake(NetState.Slow, 620, 1, 200, i => i >= 196 ? (1, 620) : (1, 42),
        new NetEvent { Kind = NetEvent.Kinds.Stall, At = DateTime.Now.AddSeconds(-4), Seconds = 4, Worst = 640, Open = true });

    public static void DataChecks(string dir)
    {
        bool en = Lang.English;
        // ---- the stalls from made-up seconds ----
        var tr = new NetTrack();
        var day = new DateTime(2026, 10, 29, 20, 0, 0);
        double t = 1000;
        var says = new List<NetTrack.Say>();
        NetEvent ended = null;
        DateTime Wall() => day.AddSeconds(t - 1000);
        void F(int gw, int net)
        {
            var s = tr.Feed(t, Wall(), gw, net, out var e);
            if (s != NetTrack.Say.Nothing) says.Add(s);
            if (e != null) ended = e;
            t += 1;
        }
        for (int i = 0; i < 5; i++) F(1, 40);
        F(1, 520); F(1, 40);
        bool blip = says.Count == 0 && tr.EventCount == 0 && ended == null;
        F(1, 600); F(1, 700); F(1, 900); F(1, 300);
        var stSlow = tr.State;
        F(1, 40);
        var slowStall = ended;
        bool stall = says.Count == 1 && says[0] == NetTrack.Say.Stalled && ended is { Seconds: 4, Worst: 900, Lost: 0, RouterLost: false } &&
                     stSlow == NetState.Slow && tr.State == NetState.Ok;
        Want($"internet stalls: a 520 ms blip forgotten {blip}; 600/700/900, 300 still slow, 40 over: one 'stalled' of {ended?.Seconds} s, slowest {ended?.Worst} ms " +
             $"(want 4 s, 900 ms), slow meanwhile {stSlow == NetState.Slow} -", blip && stall);
        says.Clear();
        F(1, -1); F(1, -1); F(1, -1);
        bool early = says.Count == 0 && tr.State == NetState.Down;
        F(1, -1);
        bool down = says.Count == 1 && says[0] == NetTrack.Say.Down;
        F(1, -1); F(1, 40);
        var outage = ended;
        bool back = says.Count == 2 && says[1] == NetTrack.Say.Back && outage is { Seconds: 5, Lost: 5, RouterLost: false };
        Want($"internet down: 3 s without an answer no card yet {early}, the 4th second 'No internet' {down}, back after {outage?.Seconds} s with {outage?.Lost} lost " +
             $"(want 5, 5) as 'back' {back} -", early && down && back);
        F(-1, -1);
        var stLan = tr.State;
        F(-1, -1); F(1, 40);
        bool lan = stLan == NetState.NoRouter && ended is { RouterLost: true, Lost: 2, Seconds: 2 } && says[^1] == NetTrack.Say.Stalled;
        Want($"internet: the router gone too is 'no network' {stLan == NetState.NoRouter}, its stall knows it {ended?.RouterLost} -", lan);
        // ---- VRChat's drop and a new address: a stall's within the window, else their own ----
        var lanStall = ended;
        var k1 = tr.Kick(lanStall.End.AddSeconds(20), out bool linked1);
        var k2 = tr.Kick(lanStall.End.AddSeconds(300), out bool linked2);
        var ip1 = tr.NewIp(lanStall.End.AddSeconds(30));
        var ip2 = tr.NewIp(lanStall.End.AddSeconds(400));
        bool tied = linked1 && ReferenceEquals(k1, lanStall) && lanStall.Kick && !linked2 && k2.Kind == NetEvent.Kinds.Kick &&
                    ReferenceEquals(ip1, lanStall) && lanStall.NewIp && ip2.Kind == NetEvent.Kinds.NewIp;
        Want($"internet: VRChat's drop 20 s after a stall is the stall's {linked1}, 5 minutes after its own {!linked2}; a new address 30 s after is the stall's " +
             $"{ReferenceEquals(ip1, lanStall)}, later its own {ip2.Kind == NetEvent.Kinds.NewIp} -", tied);
        // ---- the day's report ----
        var rep = tr.Report(day.AddHours(1), 7);
        bool counts = rep.Stalls == 3 && rep.Kicks == 2 && rep.NewIps == 2 && rep.Longest == 5 && rep.Today.Length == 5 && rep.Today[0].Kind == NetEvent.Kinds.NewIp &&
                      rep.Count == 21 && rep.Net(rep.Count - 1) == 40;
        var tomorrow = tr.Report(day.AddDays(1).AddHours(-14), 8);          // 10-30 06:00: a new day
        Want($"internet report: {rep.Stalls} stalls, {rep.Kicks} drops, {rep.NewIps} new addresses, the longest {rep.Longest} s, {rep.Today.Length} events, the newest first " +
             $"{rep.Today[0].Kind} (want 3, 2, 2, 5, 5, NewIp); {rep.Count} seconds kept (want 21), the last 40 ms {rep.Net(rep.Count - 1)}; the next day from 5 AM " +
             $"{tomorrow.Today.Length} (want 0) -", counts && tomorrow.Today.Length == 0);
        // ---- internet.json: written, read back; an open stall not written; two days old dropped; 3 AM is still the evening before ----
        string folder = Path.Combine(dir, "net_test");
        try
        {
            if (Directory.Exists(folder)) Directory.Delete(folder, true);
            string path = Path.Combine(folder, "internet.json");
            F(1, -1);                                                       // a stall going on: not written
            tr.Save(path, day.AddHours(1));
            string json = File.ReadAllText(path);
            var back2 = new NetTrack();
            back2.Load(path, day.AddHours(7));                              // 10-30 03:00
            var night = back2.Report(day.AddHours(7), 1);
            var late = new NetTrack();
            late.Load(path, day.AddDays(3));
            bool saved = back2.EventCount == 5 && night.Today.Length == 5 && !json.Contains("\"Open\"") && late.EventCount == 0;
            Want($"internet.json: {back2.EventCount} events read back (want 5: the one going on not written), at 3 AM still that evening's {night.Today.Length} " +
                 $"(want 5), three days later {late.EventCount} (want 0) -", saved);
        }
        catch (Exception e) { Log.Error("internet json: " + e); Want("internet.json: ran to the end", false); }
        finally { try { if (Directory.Exists(folder)) Directory.Delete(folder, true); } catch { } }
        // ---- VRChat's log: a drop, its reconnect's line the same drop, VRChat's own not one ----
        using (var rw = new RoomWatcher())
        {
            const string P = "2026.10.27 20:05:10 Debug      -  [Behaviour] ";
            rw.LineForTest(P + "Entering Room: The Black Cat", 100);
            rw.LineForTest(P + "OnLeftRoom", 110);
            rw.LineForTest(P + "OnDisconnected: ClientTimeout", 110);
            rw.LineForTest(P + "OnDisconnected: DisconnectByServerReasonUnknown", 116);
            rw.LineForTest(P + "OnDisconnected: DisconnectByClientLogic", 300);
            rw.LineForTest(P + "OnDisconnected: ClientTimeout", 400);
            var drops = new List<RoomWatcher.RoomEvent>();
            while (rw.Events.TryDequeue(out var ev)) if (ev.Kind == RoomWatcher.Kind.Dropped) drops.Add(ev);
            Want($"internet: VRChat's log - {drops.Count} drop(s) (want 2: the reconnect's line the same one, VRChat's own none), the first '{(drops.Count > 0 ? drops[0].Why : "")}' " +
                 $"in '{(drops.Count > 0 ? drops[0].World : "")}' (want ClientTimeout, The Black Cat) -",
                 drops.Count == 2 && drops[0].Why == "ClientTimeout" && drops[0].World == "The Black Cat");
        }
        // ---- review 10-29: seconds without an answer by the clock (a lost sample takes the pings' 1.5 s timeout); a blip going on is no
        //      stall of the day yet ----
        var tr2 = new NetTrack();
        double t2 = 5000;
        NetEvent ended2 = null;
        void F2(int net, double dt) { tr2.Feed(t2, day.AddSeconds(t2 - 5000), 1, net, out var e); if (e != null) ended2 = e; t2 += dt; }
        F2(40, 1); F2(-1, 1.5); F2(-1, 1.5); F2(-1, 1.5); F2(-1, 1.5); F2(40, 1);
        bool clock = ended2 is { Seconds: 6 } && ended2.Lost >= 5;
        var tr3 = new NetTrack();
        tr3.Feed(100, day, 1, 40, out _);
        tr3.Feed(101, day.AddSeconds(1), 1, 520, out _);
        var blipRep = tr3.Report(day.AddSeconds(2), 1);
        Want($"internet review: 4 lost samples 1.5 s apart - {ended2?.Seconds} s, {ended2?.Lost} s without an answer (want 6, 5 or more); a blip going on counts " +
             $"{blipRep.Stalls} stalls (want 0) -", clock && blipRep.Stalls == 0 && blipRep.Today.Length == 0);
        // ---- the cards' words ----
        string Card(NetWatch.Note n) { var c = NetCards.Card(n); return c == null ? "null" : c.Title + " | " + c.Content; }
        string cDown = Card(new NetWatch.Note(NetTrack.Say.Down, null, NetState.Down, false, false));
        string cLan = Card(new NetWatch.Note(NetTrack.Say.Down, null, NetState.NoRouter, false, false));
        string cSlow = Card(new NetWatch.Note(NetTrack.Say.Stalled, slowStall, NetState.Ok, false, false));
        string cBack = Card(new NetWatch.Note(NetTrack.Say.Back, outage, NetState.Ok, false, false));
        var kickOn = outage.Copy();
        kickOn.At = new DateTime(2026, 10, 29, 20, 5, 0);
        string cKick = Card(new NetWatch.Note(NetTrack.Say.Nothing, kickOn, NetState.Ok, true, true));
        string cFine = Card(new NetWatch.Note(NetTrack.Say.Nothing, k2, NetState.Ok, true, false));
        foreach (var c in new[] { cDown, cLan, cSlow, cBack, cKick, cFine }) Log.Info("internet card: " + c);
        bool words = !en || (cDown == "No internet | The router answers - the line beyond it is down." && cLan.StartsWith("No network | ", StringComparison.Ordinal) &&
                             cSlow == "Internet stalled 4 s | slowest answer 900 ms - the router was fine." &&
                             cBack == "Internet back after 5 s | 5 s without an answer - the router was fine." &&
                             cKick == $"VRChat dropped you | The internet stalled at {kickOn.At.ToString("t", System.Globalization.CultureInfo.CurrentCulture)} (5 s) - the router was fine." &&
                             cFine == "VRChat dropped you | The internet was fine - it was VRChat's side.");
        string durs = $"{NetCards.Dur(4)}/{NetCards.Dur(72)}/{NetCards.Dur(120)}/{NetCards.Dur(7500)}/{NetCards.Ms(38)}/{NetCards.Ms(1460)}";
        Want($"internet cards: every kind has its words {!new[] { cDown, cLan, cSlow, cBack, cKick, cFine }.Contains("null")}{(en ? $", as meant {words}" : "")}; " +
             $"durations '{durs}'{(en ? " (want '4 s/1 min 12 s/2 min/2 h 5 min/38 ms/1.5 s')" : "")} -",
             words && Array.IndexOf(new[] { cDown, cLan, cSlow, cBack, cKick, cFine }, "null") < 0 && (!en || durs == "4 s/1 min 12 s/2 min/2 h 5 min/38 ms/1.5 s"));
        // ---- the setting: not written until switched ----
        var opts = new JsonSerializerOptions { WriteIndented = true };
        string cfgJson = JsonSerializer.Serialize(new Config(), opts);
        var off = JsonSerializer.Deserialize<Config>(JsonSerializer.Serialize(new Config { Net = new NetConfig { Alerts = false } }, opts), opts);
        Want($"internet setting: a new config writes none {!cfgJson.Contains("\"Net\"")}, its cards on {NetWatch.AlertsOn(new Config())}; switched off reads back off " +
             $"{!NetWatch.AlertsOn(off)} -", !cfgJson.Contains("\"Net\"") && NetWatch.AlertsOn(new Config()) && !NetWatch.AlertsOn(off));
    }

    static bool Contains(this string[] a, string s) => Array.IndexOf(a, s) >= 0;

    // per style: the widget's three sizes on a face, opened, opened while down; the checks that they show what they should
    public static readonly List<(string tag, string face, string open, string down)> Preview = new();

    static List<WatchWidget> Face() => new()
    {
        new() { Type = "net", X = 0, Y = 0, W = 2, H = 2 }, new() { Type = "net", X = 2, Y = 0, W = 2, H = 1 }, new() { Type = "net", X = 4, Y = 0, W = 1, H = 1 },
        new() { Type = "fps", X = 5, Y = 0 }, new() { Type = "time", X = 2, Y = 1, W = 2, H = 1 }, new() { Type = "battery", X = 4, Y = 1, W = 2, H = 1 },
        new() { Type = "temps", X = 0, Y = 2, W = 2, H = 1 }, new() { Type = "room", X = 2, Y = 2, W = 2, H = 1 }, new() { Type = "volume", X = 4, Y = 2 }, new() { Type = "mic", X = 5, Y = 2 },
        new() { Type = "keyboard", X = 0, Y = 3 }, new() { Type = "desktops", X = 1, Y = 3 }, new() { Type = "recenter", X = 2, Y = 3 },
        new() { Type = "layout", X = 3, Y = 3 }, new() { Type = "night", X = 4, Y = 3 }, new() { Type = "settings", X = 5, Y = 3 },
    };

    public static void Run(WristPanel wrist, PanelData data, ConfigStore cfg, Gpu gpu, string dir, string tag)
    {
        var wcfg = cfg.Data.Wrist;
        var keep = (wcfg.Face, wcfg.Widgets, wcfg.Grid, wcfg.Pages, wcfg.Page, wcfg.Background);
        var (n0, net0) = (data.Net, cfg.Data.Net);
        try
        {
            wcfg.Face = "custom";
            wcfg.Background = "panel";
            wcfg.Grid = null;
            wcfg.Pages = null;
            wcfg.Page = 0;
            wcfg.Widgets = Face();
            cfg.Data.Net = null;
            data.Net = Fake();
            wrist.Settle();
            wrist.Draw(data); wrist.Draw(data);
            string face = Path.Combine(dir, $"wrist_net{tag}.png");
            wrist.Surf.SavePng(gpu, face);
            string shown = wrist.NetShown(data);
            wrist.OpenForTest("net");
            wrist.Draw(data); wrist.Draw(data);
            string open = Path.Combine(dir, $"wrist_open_net{tag}.png");
            wrist.Surf.SavePng(gpu, open);
            string row = wrist.NetRowsShown(data);
            bool rowOk = row.StartsWith(Evening.AddMinutes(-3).ToString("t", System.Globalization.CultureInfo.CurrentCulture), StringComparison.Ordinal);
            // the cards' switch: off, then on again (the snapshot's own config)
            bool OnNow() => NetWatch.AlertsOn(cfg.Data);
            void Tap()
            {
                var p = wrist.ControlPoint(data, Theme.Classic ? "wdn95al" : "wdnal");
                if (p is not { } pp) return;
                wrist.PointerMove(Hand.Left, pp); wrist.Draw(data);
                wrist.PointerButton(Hand.Left, PtrButton.Primary, true, pp); wrist.Draw(data);
                wrist.PointerButton(Hand.Left, PtrButton.Primary, false, pp); wrist.Draw(data);
                wrist.PointerLeave(Hand.Left); wrist.Draw(data);
            }
            bool on0 = OnNow();
            Tap();
            bool off = !OnNow();
            Tap();
            bool on1 = OnNow();
            wrist.CloseForTest();
            // down: the face, opened
            data.Net = Down();
            wrist.Settle();
            wrist.Draw(data); wrist.Draw(data);
            wrist.Surf.SavePng(gpu, Path.Combine(dir, $"wrist_net_down{tag}.png"));
            string downShown = wrist.NetShown(data);
            wrist.OpenForTest("net");
            wrist.Draw(data); wrist.Draw(data);
            string downOpen = Path.Combine(dir, $"wrist_open_net_down{tag}.png");
            wrist.Surf.SavePng(gpu, downOpen);
            wrist.CloseForTest();
            // the router gone, slow, nothing measured yet
            data.Net = Lan();
            wrist.Settle();
            wrist.Draw(data); wrist.Draw(data);
            wrist.Surf.SavePng(gpu, Path.Combine(dir, $"wrist_net_lan{tag}.png"));
            data.Net = Slow();
            wrist.Settle();
            wrist.Draw(data); wrist.Draw(data);
            string slowShown = wrist.NetShown(data);
            wrist.Surf.SavePng(gpu, Path.Combine(dir, $"wrist_net_slow{tag}.png"));
            data.Net = null;
            wrist.Settle();
            wrist.Draw(data); wrist.Draw(data);
            string none = wrist.NetShown(data);
            wrist.Surf.SavePng(gpu, Path.Combine(dir, $"wrist_net_none{tag}.png"));
            // what a frame allocates at rest with only these widgets on the face (want 0)
            data.Net = Fake();
            wcfg.Widgets = Face().FindAll(x => x.Type == "net");
            wrist.Settle();
            var miss = Lang.Miss;
            Lang.Miss = null;
            for (int i = 0; i < 6; i++) wrist.Draw(data);
            long a0 = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 20; i++) wrist.Draw(data);
            long perFrame = (GC.GetAllocatedBytesForCurrentThread() - a0) / 20;
            if (Environment.GetEnvironmentVariable("ORBIT_PERF_TYPES") == "1") Tools.OnThisDayAllocTypes("net" + tag, () => wrist.Draw(data));
            Lang.Miss = miss;
            Want($"internet view{tag}: the value '{shown}' (want '38'), down '{downShown}' (want '{Lang.T("Down")}'), slow '{slowShown}' (want '620'), nothing yet '{none}' " +
                 $"(want '–'); opened, the newest event first {rowOk} ('{row}'); its cards' switch on {on0}, a tap off {off}, again on {on1} -",
                 shown == "38" && downShown == Lang.T("Down") && slowShown == "620" && none == "–" && rowOk && on0 && off && on1);
            Want($"internet view{tag}: a frame at rest with only these widgets on the face {perFrame} B (want 0)", perFrame == 0);
            Preview.RemoveAll(p => p.tag == tag);
            Preview.Add((tag, face, open, downOpen));
        }
        catch (Exception e) { Log.Error("internet view: " + e); Want($"internet view{tag}: ran to the end", false); }
        finally
        {
            wrist.CloseForTest();
            wrist.PointerLeave(Hand.Left);
            (data.Net, cfg.Data.Net) = (n0, net0);
            (wcfg.Face, wcfg.Widgets, wcfg.Grid, wcfg.Pages, wcfg.Page, wcfg.Background) = keep;
        }
    }

    // the layout check's other states of the opened view: down, the router gone, nothing yet
    static void States()
    {
        Tools.LayoutOpenStates["net"] = (new List<(string, Action<WristPanel, PanelData>)>
        {
            ("down", (w, d) => d.Net = Down()), ("lan", (w, d) => d.Net = Lan()), ("slow", (w, d) => d.Net = Slow()), ("none", (w, d) => d.Net = null),
        }, (w, d) => d.Net = Fake());
    }

    // ORBIT_SNAP_ONLY=net: the data checks, the widget in every style with the layout check, the preview sheet - in seconds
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
            data.Net = Fake();
            string f0 = cfg.Data.Wrist.Face;
            layout += Tools.LayoutCheckFor(wrist, data, cfg, painter, gpu, dir, tag.Length > 0 ? tag[1..] : "modern", "net");
            cfg.Data.Wrist.Face = f0;
            cfg.Data.Wrist.Widgets = null;
        }
        Tools.LayoutOpenStates.Remove("net");
        cfg.Data.Appearance = new AppearanceConfig { Clock24h = true };
        Theme.Apply(cfg.Data.Appearance);
        PreviewSheet(dir);
        System.Globalization.CultureInfo.CurrentCulture = culture;
        Log.Info($"layout net: {layout} problem(s) in every style");
        Log.Info("snapshot (net only) written to " + dir);
        return layout > 0 ? 1 : Tools.WantsExit(failed0);
    }

    // every style's face, opened, opened while down side by side, one row a style
    public static void PreviewSheet(string dir)
    {
        if (Preview.Count == 0) return;
        const int W = 640, H = 440, Gap = 12, Label = 26;
        using var sheet = new Bitmap(3 * W + 4 * Gap, Preview.Count * (H + Label + Gap) + Gap);
        using (var g = Graphics.FromImage(sheet))
        {
            g.Clear(Color.FromArgb(255, 32, 34, 40));
            using var font = new Font("Segoe UI", 12, FontStyle.Bold, GraphicsUnit.Pixel);
            for (int i = 0; i < Preview.Count; i++)
            {
                var (t, face, open, down) = Preview[i];
                float y = Gap + i * (H + Label + Gap);
                g.DrawString($"{(t.Length == 0 ? "modern" : t[1..])}: the face, opened, opened while down (made-up reports)", font, Brushes.White, Gap, y + 4);
                int k = 0;
                foreach (var f in new[] { face, open, down })
                {
                    using (var b = new Bitmap(f)) g.DrawImage(b, Gap + k * (W + Gap), y + Label, W, H);
                    k++;
                }
            }
        }
        string path = Path.Combine(dir, "net_preview.png");
        sheet.Save(path, ImageFormat.Png);
        Log.Info("internet: every style side by side: " + path);
    }
}

static partial class Tools
{
    // (LayoutCheckRun is private to the tools' main file)
    internal static int LayoutCheckFor(WristPanel wrist, PanelData data, ConfigStore cfg, Painter painter, Gpu gpu, string dir, string style, string kind) =>
        LayoutCheckRun(wrist, data, cfg, painter, gpu, dir, style, onlyKind: kind);
}
