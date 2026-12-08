using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Threading;

namespace Orbit;

// --snapshot's part for the Unity widget and cards (Sys/UnityLink.cs, WristUnity.cs, OrbitApp.Unity.cs): the bridge's messages handled on a
// link of the test's own (a build, a Build and Upload, failures, broken and foreign messages, a step heard of no more); one sent over UDP
// to a port of the test's own (never 42070: Orbit may be running); the cards' words; the widget and opened in every style.
static class UnityViewTools
{
    static bool Want(string line, bool ok) => Tools.Want(line, ok);

    public static UnityReport Fake() => UnityReport.Fake(UnityState.Uploading);
    public static UnityReport Of(UnityState s) => UnityReport.Fake(s);

    static byte[] Msg(string what, string state, string extra = "") =>
        Encoding.UTF8.GetBytes($"{{\"v\":1,\"what\":\"{what}\",\"state\":\"{state}\",\"project\":\"room 3d model\",\"scene\":\"try\"{extra}}}");

    // ================= the data =================

    public static void DataChecks(string dir)
    {
        bool en = Lang.English;
        // ---- a build (Build and Test): its card waits for an upload that does not come ----
        var l = new UnityLink();
        double t = 100;
        l.Feed(Msg("build", "start"));
        l.StepForTest(t);
        var r1 = l.Report;
        l.Feed(Msg("build", "progress", ",\"status\":\"Building world bundle\""));
        l.StepForTest(t += 20);
        l.Feed(Msg("build", "ok"));
        l.StepForTest(t += 40);
        var r2 = l.Report;
        bool early = l.Notes.IsEmpty;
        l.StepForTest(t += UnityLink.BuildCardWait + 0.1);
        bool card = l.Notes.TryDequeue(out var n1) && n1.State == UnityState.Built && n1.Project == "room 3d model" && Math.Abs(n1.Secs - 60) < 0.01;
        Want($"unity: a build - building {r1?.State} '{r1?.Project}', done {r2?.State} in {r2?.Secs:0} s (want 60), its card not at once {early}, after " +
             $"{UnityLink.BuildCardWait:0} s {card} -", r1?.State == UnityState.Building && r1.Project == "room 3d model" && r2?.State == UnityState.Built &&
             Math.Abs(r2.Secs - 60) < 0.01 && early && card);
        // ---- Build and Upload: one card, the upload's; its progress ----
        l.Feed(Msg("build", "start"));
        l.StepForTest(t += 5);
        l.Feed(Msg("build", "ok"));
        l.StepForTest(t += 30);
        l.Feed(Msg("upload", "start"));
        l.StepForTest(t += 1);
        l.Feed(Msg("upload", "progress", ",\"status\":\"Uploading world bundle\",\"pct\":0.25"));
        l.StepForTest(t += 3);
        var r3 = l.Report;
        l.Feed(Msg("upload", "progress", ",\"status\":\"Uploading world bundle\",\"pct\":0.252"));
        l.StepForTest(t += 0.2);
        bool same = l.Report.Seq == r3.Seq;
        l.Feed(Msg("upload", "progress", ",\"pct\":7"));
        l.StepForTest(t += 0.2);
        float capped = l.Report.Pct;
        l.Feed(Msg("upload", "ok"));
        l.StepForTest(t += 10);
        l.StepForTest(t += UnityLink.BuildCardWait + 1);
        var cards = new List<UnityLink.Note>();
        while (l.Notes.TryDequeue(out var n)) cards.Add(n);
        var r4 = l.Report;
        Want($"unity: Build and Upload - uploading {r3?.State} {r3?.Pct:0.00} ('{r3?.Status}'), a step under 1 % no new report {same}, a percent over 100 kept to " +
             $"{capped} (want 1); uploaded {r4?.State}, one card {cards.Count} ({(cards.Count > 0 ? cards[0].State : default)}), today {r4?.Today.Length} (want 3) -",
             r3?.State == UnityState.Uploading && Math.Abs(r3.Pct - 0.25f) < 1e-4 && r3.Status == "Uploading world bundle" && same && capped == 1 &&
             r4?.State == UnityState.Uploaded && cards.Count == 1 && cards[0].State == UnityState.Uploaded && r4.Today.Length == 3);
        // ---- failures: their cards at once, with the error ----
        l.Feed(Msg("build", "start"));
        l.StepForTest(t += 5);
        l.Feed(Msg("build", "error", ",\"error\":\"Assets/Editor/X.cs(3,1): error CS1002: ; expected\\nmore\""));
        l.StepForTest(t += 2);
        bool bf = l.Notes.TryDequeue(out var n2) && n2.State == UnityState.BuildFailed && n2.Error == "Assets/Editor/X.cs(3,1): error CS1002: ; expected more";
        l.Feed(Msg("upload", "start"));
        l.StepForTest(t += 1);
        l.Feed(Msg("upload", "error", ",\"error\":\"Upload cancelled\""));
        l.StepForTest(t += 2);
        bool uf = l.Notes.TryDequeue(out var n3) && n3.State == UnityState.UploadFailed && n3.Error == "Upload cancelled";
        Want($"unity: a build failed - its card at once with the error (one line) {bf}; an upload failed {uf}; the state {l.Report?.State} -",
             bf && uf && l.Report?.State == UnityState.UploadFailed);
        // ---- what is not the bridge's: nothing changes ----
        int seq = l.Report.Seq;
        foreach (var bad in new[] { "{\"what\":\"build\",\"state\":\"explode\"}", "{\"what\":\"deploy\",\"state\":\"ok\"}", "not json", "[1,2]", "{\"what\":", "" })
            l.Feed(Encoding.UTF8.GetBytes(bad));
        l.StepForTest(t += 1);
        Want($"unity: broken and foreign messages change nothing {l.Report.Seq == seq} -", l.Report.Seq == seq);
        // ---- a build heard of no more: not believed after StaleAfter ----
        l.Feed(Msg("build", "start"));
        l.StepForTest(t += 1);
        l.StepForTest(t += UnityLink.StaleAfter + 1);
        Want($"unity: a build heard of no more for {UnityLink.StaleAfter:0} s is stale {l.Report?.Stale} -", l.Report?.Stale == true);
        l.Dispose();
        // ---- over UDP, on a port of the test's own ----
        UdpLink();
        // ---- the cards' words ----
        string Card(UnityState s, string err = null, double secs = 133)
        {
            var c = UnityCards.Card(new UnityLink.Note(s, "room 3d model", "try", err, secs));
            return c == null ? "null" : c.Title + " | " + c.Content;
        }
        var all = new[] { Card(UnityState.Built), Card(UnityState.BuildFailed, "error CS1002: ; expected"), Card(UnityState.Uploaded, secs: 45),
            Card(UnityState.UploadFailed), Card(UnityState.Built, secs: -1) };
        foreach (var c in all) Log.Info("unity card: " + c);
        bool words = !en || all[0] == "Build done | room 3d model · 2 min 13 s" && all[1] == "Build failed | error CS1002: ; expected" &&
                     all[2] == "Uploaded to VRChat | room 3d model · 45 s" && all[3] == "Upload failed | room 3d model - see Unity's console." &&
                     all[4] == "Build done | room 3d model";
        Want($"unity cards: every step its words{(en ? $", as meant {words}" : "")}; none while building {Card(UnityState.Building) == "null"} -",
             words && Card(UnityState.Building) == "null");
        // ---- the setting ----
        var opts = new JsonSerializerOptions { WriteIndented = true };
        string cfgJson = JsonSerializer.Serialize(new Config(), opts);
        var offCfg = JsonSerializer.Deserialize<Config>(JsonSerializer.Serialize(new Config { Unity = new UnityConfig { Alerts = false } }, opts), opts);
        Want($"unity setting: a new config writes none {!cfgJson.Contains("\"Unity\"")}, its cards on {UnityLink.AlertsOn(new Config())}; switched off reads back off " +
             $"{!UnityLink.AlertsOn(offCfg)} -", !cfgJson.Contains("\"Unity\"") && UnityLink.AlertsOn(new Config()) && !UnityLink.AlertsOn(offCfg));
    }

    // the link listening on a free port of its own; a message sent as the bridge sends it
    static void UdpLink()
    {
        var free = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
        int port = ((IPEndPoint)free.Client.LocalEndPoint).Port;
        free.Dispose();
        var l = new UnityLink { ListenPort = port };
        try
        {
            l.Active = true;
            Thread.Sleep(300);
            using var u = new UdpClient(AddressFamily.InterNetwork);
            var m = Msg("upload", "start");
            var until = DateTime.UtcNow.AddSeconds(5);
            UnityReport r = null;
            while (DateTime.UtcNow < until)
            {
                u.Send(m, m.Length, new IPEndPoint(IPAddress.Loopback, port));
                Thread.Sleep(150);
                r = l.Report;
                if (r?.State == UnityState.Uploading) break;
            }
            Want($"unity: a message over UDP on 127.0.0.1 - {r?.State} '{r?.Project}' -", r?.State == UnityState.Uploading && r.Project == "room 3d model");
        }
        catch (Exception e) { Log.Error("unity udp: " + e); Want("unity udp: ran to the end", false); }
        finally { l.Active = false; l.Dispose(); }
    }

    // ================= the widget =================

    public static readonly List<(string tag, string[] shots)> Preview = new();

    static List<WatchWidget> Face() => new()
    {
        new() { Type = "unity", X = 0, Y = 0, W = 2, H = 2 }, new() { Type = "unity", X = 2, Y = 0, W = 2, H = 1 }, new() { Type = "unity", X = 4, Y = 0, W = 1, H = 1 },
        new() { Type = "printer", X = 5, Y = 0 }, new() { Type = "time", X = 2, Y = 1, W = 2, H = 1 }, new() { Type = "battery", X = 4, Y = 1, W = 2, H = 1 },
        new() { Type = "net", X = 0, Y = 2, W = 2, H = 1 }, new() { Type = "room", X = 2, Y = 2, W = 2, H = 1 }, new() { Type = "volume", X = 4, Y = 2 }, new() { Type = "mic", X = 5, Y = 2 },
        new() { Type = "keyboard", X = 0, Y = 3 }, new() { Type = "desktops", X = 1, Y = 3 }, new() { Type = "recenter", X = 2, Y = 3 },
        new() { Type = "layout", X = 3, Y = 3 }, new() { Type = "night", X = 4, Y = 3 }, new() { Type = "settings", X = 5, Y = 3 },
    };

    public static void Run(WristPanel wrist, PanelData data, ConfigStore cfg, Gpu gpu, string dir, string tag)
    {
        var wcfg = cfg.Data.Wrist;
        var keep = (wcfg.Face, wcfg.Widgets, wcfg.Grid, wcfg.Pages, wcfg.Page, wcfg.Background);
        var (u0, uc0, p0, n0) = (data.Unity, cfg.Data.Unity, data.Printer, data.Net);
        try
        {
            wcfg.Face = "custom";
            wcfg.Background = "panel";
            wcfg.Grid = null;
            wcfg.Pages = null;
            wcfg.Page = 0;
            wcfg.Widgets = Face();
            cfg.Data.Unity = null;
            data.Printer ??= PrinterViewTools.Fake();
            data.Net ??= NetViewTools.Fake();
            data.Unity = Fake();
            wrist.Settle();
            wrist.Draw(data); wrist.Draw(data);
            string face = Path.Combine(dir, $"wrist_unity{tag}.png");
            wrist.Surf.SavePng(gpu, face);
            string shown = wrist.UnityShown(data);
            wrist.OpenForTest("unity");
            wrist.Draw(data); wrist.Draw(data);
            string open = Path.Combine(dir, $"wrist_open_unity{tag}.png");
            wrist.Surf.SavePng(gpu, open);
            string status = wrist.UnityStatusShown(data);
            void Tap(string id)
            {
                var p = wrist.ControlPoint(data, id);
                if (p is not { } pp) return;
                wrist.PointerMove(Hand.Left, pp); wrist.Draw(data);
                wrist.PointerButton(Hand.Left, PtrButton.Primary, true, pp); wrist.Draw(data);
                wrist.PointerButton(Hand.Left, PtrButton.Primary, false, pp); wrist.Draw(data);
                wrist.PointerLeave(Hand.Left); wrist.Draw(data);
            }
            bool OnNow() => UnityLink.AlertsOn(cfg.Data);
            bool on0 = OnNow();
            Tap(Theme.Classic ? "wdun95al" : "wdunal");
            bool off = !OnNow();
            Tap(Theme.Classic ? "wdun95al" : "wdunal");
            bool on1 = OnNow();
            wrist.CloseForTest();
            // a build failed: opened
            data.Unity = Of(UnityState.BuildFailed);
            wrist.Settle();
            wrist.OpenForTest("unity");
            wrist.Draw(data); wrist.Draw(data);
            string failed = Path.Combine(dir, $"wrist_open_unity_failed{tag}.png");
            wrist.Surf.SavePng(gpu, failed);
            wrist.CloseForTest();
            string failedShown = wrist.UnityShown(data);
            // uploaded: the face
            data.Unity = Of(UnityState.Uploaded);
            wrist.Settle();
            wrist.Draw(data); wrist.Draw(data);
            string done = Path.Combine(dir, $"wrist_unity_done{tag}.png");
            wrist.Surf.SavePng(gpu, done);
            string doneShown = wrist.UnityShown(data);
            // nothing heard yet: opened (where the bridge is)
            data.Unity = Of(UnityState.None);
            wrist.Settle();
            wrist.OpenForTest("unity");
            wrist.Draw(data); wrist.Draw(data);
            string none = Path.Combine(dir, $"wrist_open_unity_none{tag}.png");
            wrist.Surf.SavePng(gpu, none);
            wrist.CloseForTest();
            data.Unity = null;
            wrist.Settle();
            wrist.Draw(data); wrist.Draw(data);
            string nothing = wrist.UnityShown(data);
            // a frame at rest (want 0)
            data.Unity = Fake();
            wcfg.Widgets = Face().FindAll(x => x.Type == "unity");
            wrist.Settle();
            var miss = Lang.Miss;
            Lang.Miss = null;
            for (int i = 0; i < 6; i++) wrist.Draw(data);
            long a0 = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 20; i++) wrist.Draw(data);
            long perFrame = (GC.GetAllocatedBytesForCurrentThread() - a0) / 20;
            if (Environment.GetEnvironmentVariable("ORBIT_PERF_TYPES") == "1") Tools.OnThisDayAllocTypes("unity" + tag, () => wrist.Draw(data));
            Lang.Miss = miss;
            string want = 62.ToString(System.Globalization.CultureInfo.CurrentCulture) + "%";
            Want($"unity view{tag}: uploading '{shown}' (want '{want}'), opened '{status}' (want '{Lang.T("Uploading to VRChat")}'), failed '{failedShown}', uploaded " +
                 $"'{doneShown}' (want '{Lang.C("unity", "Done")}'), nothing yet '{nothing}' (want '–'); its card's switch on {on0}, a tap off {off}, again on {on1} -",
                 shown == want && status == Lang.T("Uploading to VRChat") && failedShown == Lang.T("Failed") && doneShown == Lang.C("unity", "Done") && nothing == "–" &&
                 on0 && off && on1);
            Want($"unity view{tag}: a frame at rest with only these widgets on the face {perFrame} B (want 0)", perFrame == 0);
            Preview.RemoveAll(p => p.tag == tag);
            Preview.Add((tag, new[] { face, done, open, failed, none }));
        }
        catch (Exception e) { Log.Error("unity view: " + e); Want($"unity view{tag}: ran to the end", false); }
        finally
        {
            wrist.CloseForTest();
            wrist.PointerLeave(Hand.Left);
            (data.Unity, cfg.Data.Unity, data.Printer, data.Net) = (u0, uc0, p0, n0);
            (wcfg.Face, wcfg.Widgets, wcfg.Grid, wcfg.Pages, wcfg.Page, wcfg.Background) = keep;
        }
    }

    static void States()
    {
        Tools.LayoutOpenStates["unity"] = (new List<(string, Action<WristPanel, PanelData>)>
        {
            ("building", (w, d) => d.Unity = Of(UnityState.Building)), ("built", (w, d) => d.Unity = Of(UnityState.Built)),
            ("buildfailed", (w, d) => d.Unity = Of(UnityState.BuildFailed)), ("uploaded", (w, d) => d.Unity = Of(UnityState.Uploaded)),
            ("uploadfailed", (w, d) => d.Unity = UnityReport.Fake(UnityState.UploadFailed, error: "Failed to upload the world bundle: the request timed out after 100 seconds (HTTP 504 Gateway Timeout from api.vrchat.cloud)")),
            ("stale", (w, d) => { var r = Of(UnityState.Building); r.Stale = true; d.Unity = r; }),
            ("none", (w, d) => d.Unity = Of(UnityState.None)), ("null", (w, d) => d.Unity = null),
        }, (w, d) => d.Unity = Fake());
    }

    // ORBIT_SNAP_ONLY=unity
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
            data.Unity = Fake();
            string f0 = cfg.Data.Wrist.Face;
            layout += Tools.LayoutCheckFor(wrist, data, cfg, painter, gpu, dir, tag.Length > 0 ? tag[1..] : "modern", "unity");
            cfg.Data.Wrist.Face = f0;
            cfg.Data.Wrist.Widgets = null;
        }
        Tools.LayoutOpenStates.Remove("unity");
        cfg.Data.Appearance = new AppearanceConfig { Clock24h = true };
        Theme.Apply(cfg.Data.Appearance);
        PreviewSheet(dir);
        System.Globalization.CultureInfo.CurrentCulture = culture;
        Log.Info($"layout unity: {layout} problem(s) in every style");
        Log.Info("snapshot (unity only) written to " + dir);
        return layout > 0 ? 1 : Tools.WantsExit(failed0);
    }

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
                g.DrawString($"{(t.Length == 0 ? "modern" : t[1..])}: uploading, uploaded, opened uploading, opened a build failed, opened nothing heard yet (made-up reports)",
                    font, Brushes.White, Gap, y + 4);
                int k = 0;
                foreach (var f in shots)
                {
                    using (var b = new Bitmap(f)) g.DrawImage(b, Gap + k * (W + Gap), y + Label, W, H);
                    k++;
                }
            }
        }
        string path = Path.Combine(dir, "unity_preview.png");
        sheet.Save(path, ImageFormat.Png);
        Log.Info("unity: every style side by side: " + path);
    }
}
