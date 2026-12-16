using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;

namespace Orbit;

// --snapshot's part for the smart stack (WristStack.cs): a stack counts as the kinds it shows (their sources run); its pick - the
// clock with nothing going on, the song after StackHold, a print over the song, a failed build at once, a paused print over that, a
// finished build no more after StackUnityAfter; a tap opens what it shows; the card in every style on made-up reports (a print, a
// build that failed, the clock), a frame at rest making nothing.
static class StackViewTools
{
    static bool Want(string line, bool ok) => Tools.Want(line, ok);

    static readonly DateTime At = new(2026, 11, 28, 21, 41, 0);       // a minute after the made-up reports' moments

    public static void DataChecks(WristPanel wrist, PanelData data, ConfigStore cfg)
    {
        var wcfg = cfg.Data.Wrist;
        var keep = (wcfg.Face, wcfg.Widgets, wcfg.Grid, wcfg.Pages, wcfg.Page, data.Printer, data.Unity, data.FakeMedia, wrist.TestNow, data.Memory);
        try
        {
            data.Memory = null;
            // ---- the kinds it shows count as on the page ----
            wcfg.Face = "custom";
            (wcfg.Grid, wcfg.Pages, wcfg.Page) = (null, null, 0);
            wcfg.Widgets = new List<WatchWidget> { new() { Type = WatchStack.Kind, X = 0, Y = 0, W = 2, H = 1 } };
            bool covers = WatchPages.Any(wcfg, "printer") && WatchPages.Any(wcfg, "unity") && WatchPages.Any(wcfg, "media") && WatchPages.Any(wcfg, "time");
            bool notOthers = !WatchPages.Any(wcfg, "weather") && !WatchPages.Any(wcfg, "fbtcal");
            Want($"stack: its kinds count as on the page (their sources run) {covers}, others not {notOthers} -", covers && notOthers);

            // ---- its pick ----
            wrist.TestNow = At;
            var s = new WatchWidget { Type = WatchStack.Kind, X = 0, Y = 0, W = 2, H = 1 };
            (data.Printer, data.Unity, data.FakeMedia) = (null, null, (true, "Song", "Artist", false));
            double t = 1000;
            string p0 = wrist.StackPickForTest(s, data, t);
            data.FakeMedia = (true, "Song", "Artist", true);
            string p1 = wrist.StackPickForTest(s, data, t += 0.5);                       // the song, waiting StackHold
            string p2 = wrist.StackPickForTest(s, data, t += WristPanel.StackHold + 0.1);
            data.Printer = PrinterReport.Fake(PrinterState.Printing);
            string p3 = wrist.StackPickForTest(s, data, t += 0.1);                        // a print: waits too
            string p4 = wrist.StackPickForTest(s, data, t += WristPanel.StackHold + 0.1);
            data.Unity = UnityReport.Fake(UnityState.BuildFailed);
            string p5 = wrist.StackPickForTest(s, data, t += 0.1);                        // a failed build: at once
            data.Printer = PrinterReport.Fake(PrinterState.Paused);
            string p6 = wrist.StackPickForTest(s, data, t += 0.1);                        // a paused print: at once, over the build
            data.Printer = null;
            data.Unity = UnityReport.Fake(UnityState.Built);
            wrist.TestNow = At.AddMinutes(30);                                            // the build 31 minutes ago: no more
            string p7a = wrist.StackPickForTest(s, data, t += 0.1);
            string p7 = wrist.StackPickForTest(s, data, t += WristPanel.StackHold + 0.1);
            data.FakeMedia = (true, "Song", "Artist", false);
            string p8a = wrist.StackPickForTest(s, data, t += 0.1);
            string p8 = wrist.StackPickForTest(s, data, t += WristPanel.StackHold + 0.1);
            Want($"stack: nothing going on '{p0}' (want time); the song '{p1}' then after {WristPanel.StackHold} s '{p2}' (want time, media); a print '{p3}' then " +
                 $"'{p4}' (want media, printer); a failed build at once '{p5}' (want unity); a paused print at once '{p6}' (want printer); the print gone and a build of 31 minutes ago " +
                 $"'{p7a}' then '{p7}' (want printer, media: the song again); the song stopped '{p8a}' then '{p8}' (want media, time)",
                 p0 == "time" && p1 == "time" && p2 == "media" && p3 == "media" && p4 == "printer" && p5 == "unity" && p6 == "printer" && p7a == "printer" && p7 == "media" &&
                 p8a == "media" && p8 == "time");

            // ---- 1.21: what it may show (the editor's: only the song here) ----
            wrist.TestNow = At;
            var s2 = new WatchWidget { Type = WatchStack.Kind, W = 2, H = 1, Items = new List<string> { "media" } };
            wcfg.Widgets = new List<WatchWidget> { s2 };
            bool only = WatchPages.Any(wcfg, "media") && WatchPages.Any(wcfg, "time") && !WatchPages.Any(wcfg, "printer") && !WatchPages.Any(wcfg, "ram");
            (data.Printer, data.Unity, data.FakeMedia) = (PrinterReport.Fake(PrinterState.Printing), null, (true, "Song", "Artist", false));
            double t2 = 2000;
            string q0 = wrist.StackPickForTest(s2, data, t2);
            data.FakeMedia = (true, "Song", "Artist", true);
            wrist.StackPickForTest(s2, data, t2 += 0.1);
            string q1 = wrist.StackPickForTest(s2, data, t2 += WristPanel.StackHold + 0.1);
            Want($"stack: only the song picked in the editor - counts as the song and the clock only {only}; a print '{q0}' (want time), then the song '{q1}' (want media)",
                 only && q0 == "time" && q1 == "media");

            // ---- the stick: down the next (the clock after the last, then round), up the one before; the pick stays StackManualFor ----
            var s3 = new WatchWidget { Type = WatchStack.Kind, W = 2, H = 1 };
            (data.Printer, data.Unity, data.FakeMedia) = (PrinterReport.Fake(PrinterState.Printing), null, (true, "Song", "Artist", true));
            double t3 = 3000;
            string f0 = wrist.StackPickForTest(s3, data, t3);
            bool m1 = wrist.StackFlipForTest(s3, 1, t3 += 0.1);
            string f1 = wrist.StackPickForTest(s3, data, t3 += 0.1);
            wrist.StackFlipForTest(s3, 1, t3 += 0.1);
            string f2 = wrist.StackPickForTest(s3, data, t3 += 0.1);
            wrist.StackFlipForTest(s3, 1, t3 += 0.1);
            string f3 = wrist.StackPickForTest(s3, data, t3 += 0.1);
            wrist.StackFlipForTest(s3, -1, t3 += 0.1);
            string f4 = wrist.StackPickForTest(s3, data, t3 += 0.1);
            string f5 = wrist.StackPickForTest(s3, data, t3 += 10);
            wrist.StackPickForTest(s3, data, t3 += WristPanel.StackManualFor);
            string f6 = wrist.StackPickForTest(s3, data, t3 += WristPanel.StackHold + 0.1);
            wrist.StackFlipForTest(s3, 1, t3 += 0.1);
            string f7a = wrist.StackPickForTest(s3, data, t3 += 0.1);
            data.Unity = UnityReport.Fake(UnityState.BuildFailed);
            string f7 = wrist.StackPickForTest(s3, data, t3 += 0.1);
            Want($"stack: the stick from '{f0}' (want printer) down '{f1}' '{f2}' '{f3}' (want media, time, printer), up '{f4}' (want time), 10 s later '{f5}' (want time), " +
                 $"after {WristPanel.StackManualFor} s '{f6}' (want printer); flipped to '{f7a}' (want media), a build failing takes over '{f7}' (want unity) {m1}",
                 m1 && f0 == "printer" && f1 == "media" && f2 == "time" && f3 == "printer" && f4 == "time" && f5 == "time" && f6 == "printer" && f7a == "media" && f7 == "unity");

            // ---- the memory guard: its levels (eased off the lines), its card; low memory tops the stack at once ----
            var g = new MemoryGuard { Fake = true };
            var lv = new List<MemLevel>();
            foreach (float free in new[] { 20f, 6.5f, 7.5f, 2.5f, 3.2f, 4f, 9f }) { g.Judge(0, free, 68); lv.Add(g.Level); }
            var wantLv = new[] { MemLevel.Ok, MemLevel.Low, MemLevel.Low, MemLevel.Critical, MemLevel.Critical, MemLevel.Low, MemLevel.Ok };
            bool levels = lv.Count == wantLv.Length;
            for (int i = 0; i < wantLv.Length; i++) levels &= lv[i] == wantLv[i];
            Want($"memory guard: 68 GB limit, low under {MemoryGuard.LowAt(68):0.0}, critical under {MemoryGuard.CritAt(68):0.00}; 16 GB: {MemoryGuard.LowAt(16):0.0} / " +
                 $"{MemoryGuard.CritAt(16):0.0} (want 6.8, 2.72, 6.0, 2.5); free 20 6.5 7.5 2.5 3.2 4 9 -> {string.Join(" ", lv)} (want Ok Low Low Critical Critical Low Ok)",
                 levels && Math.Abs(MemoryGuard.LowAt(68) - 6.8f) < 0.01f && Math.Abs(MemoryGuard.CritAt(68) - 2.72f) < 0.01f && MemoryGuard.LowAt(16) == 6 &&
                 MemoryGuard.CritAt(16) == 2.5f);
            var top = Top();
            var card = Alerts.MemoryCard(MemLevel.Critical, 2.4f, 68, top);
            var card0 = Alerts.MemoryCard(MemLevel.Low, 5.1f, 68, null);
            Want($"memory guard: the card '{card.Title}' / '{card.Content}'; without the list '{card0.Title}' / '{card0.Content}'",
                 card.Title.Contains($"{2.4f:0.0}") && card.Content.Contains($"Unity {40.6f:0.0} GB") && card.Content.Contains($"VRChat {11.5f:0.0} GB") &&
                 card0.Content.Contains("68 GB"));
            var s4 = new WatchWidget { Type = WatchStack.Kind, W = 2, H = 1 };
            (data.Printer, data.Unity, data.FakeMedia) = (PrinterReport.Fake(PrinterState.Printing), null, (true, "Song", "Artist", false));
            var mg = new MemoryGuard { Fake = true };
            mg.Judge(0, 40, 68);
            data.Memory = mg;
            double t4 = 4000;
            string r0 = wrist.StackPickForTest(s4, data, t4);
            mg.Judge(t4, 5, 68);
            string r1 = wrist.StackPickForTest(s4, data, t4 += 0.1);
            mg.Judge(t4, 20, 68);
            wrist.StackPickForTest(s4, data, t4 += 0.1);
            string r2 = wrist.StackPickForTest(s4, data, t4 += WristPanel.StackHold + 0.1);
            s4.Items = new List<string> { "printer" };
            mg.Judge(t4, 5, 68);
            string r3 = wrist.StackPickForTest(s4, data, t4 += 0.1);
            Want($"stack: memory fine '{r0}' (want printer), low at once '{r1}' (want ram), fine again '{r2}' (want printer); low memory not picked in the editor '{r3}' (want printer)",
                 r0 == "printer" && r1 == "ram" && r2 == "printer" && r3 == "printer");
        }
        catch (Exception e) { Log.Error("stack data: " + e); Want("stack data: ran to the end", false); }
        finally { (wcfg.Face, wcfg.Widgets, wcfg.Grid, wcfg.Pages, wcfg.Page, data.Printer, data.Unity, data.FakeMedia, wrist.TestNow, data.Memory) = keep; }
    }

    public static readonly List<(string tag, string[] shots)> Preview = new();

    // what uses the most (made up: the 11-07 crash's)
    static MemoryGuard.User[] Top() => new[]
    {
        MemoryGuard.Make("Unity", 40.6f), MemoryGuard.Make("VRChat", 11.5f), MemoryGuard.Make("chrome", 3.2f), MemoryGuard.Make("Discord", 1.1f),
        MemoryGuard.Make("vrserver", 0.6f),
    };

    static List<WatchWidget> Face() => new()
    {
        new() { Type = WatchStack.Kind, X = 0, Y = 0, W = 2, H = 1 }, new() { Type = "battery", X = 2, Y = 0, W = 2, H = 1 }, new() { Type = "volume", X = 4, Y = 0 },
        new() { Type = "mic", X = 5, Y = 0 }, new() { Type = "time", X = 0, Y = 1, W = 2, H = 1 }, new() { Type = "net", X = 2, Y = 1, W = 2, H = 1 },
        new() { Type = "fbtcal", X = 4, Y = 1, W = 2, H = 1 }, new() { Type = "room", X = 0, Y = 2, W = 2, H = 1 }, new() { Type = "printer", X = 2, Y = 2, W = 2, H = 1 },
        new() { Type = "unity", X = 4, Y = 2, W = 2, H = 1 },
        new() { Type = "keyboard", X = 0, Y = 3 }, new() { Type = "desktops", X = 1, Y = 3 }, new() { Type = "recenter", X = 2, Y = 3 },
        new() { Type = "layout", X = 3, Y = 3 }, new() { Type = "night", X = 4, Y = 3 }, new() { Type = "settings", X = 5, Y = 3 },
    };

    public static void Run(WristPanel wrist, PanelData data, ConfigStore cfg, Gpu gpu, string dir, string tag)
    {
        var wcfg = cfg.Data.Wrist;
        var keep = (wcfg.Face, wcfg.Widgets, wcfg.Grid, wcfg.Pages, wcfg.Page, wcfg.Background, data.Printer, data.Unity, data.FakeMedia, wrist.TestNow, data.Net, data.Fbt,
            data.Memory);
        try
        {
            data.Memory = null;
            wcfg.Face = "custom";
            wcfg.Background = "panel";
            (wcfg.Grid, wcfg.Pages, wcfg.Page) = (null, null, 0);
            wrist.TestNow = At;
            data.Net ??= NetViewTools.Fake();
            data.Fbt ??= FbtViewTools.Fake();
            data.FakeMedia = (true, "Song", "Artist", false);
            // a print under way: the stack shows it (a new face: a stack's first pick shows at once)
            string Shot(string name, PrinterReport p, UnityReport u, out string shown, out List<WatchWidget> face)
            {
                (data.Printer, data.Unity) = (p, u);
                wcfg.Widgets = face = Face();
                wrist.Settle();
                wrist.Draw(data); wrist.Draw(data);
                string png = Path.Combine(dir, $"wrist_stack_{name}{tag}.png");
                wrist.Surf.SavePng(gpu, png);
                shown = wrist.StackPickForTest(face[0], data, Clock.Now);
                return png;
            }
            string print = Shot("print", PrinterViewTools.Picture(), null, out var sPrint, out var face1);
            // a tap opens what it shows (close: false - left open, for the frame at rest)
            string Tap(List<WatchWidget> face, string name, out string png, bool close = true)
            {
                png = null;
                int id = wrist.WidForTest(face[0]);
                if (wrist.ControlPoint(data, Ui.Id("wco", id)) is not { } pp) return null;
                wrist.PointerMove(Hand.Left, pp); wrist.Draw(data);
                wrist.PointerButton(Hand.Left, PtrButton.Primary, true, pp); wrist.Draw(data);
                wrist.PointerButton(Hand.Left, PtrButton.Primary, false, pp); wrist.Draw(data);
                wrist.PointerLeave(Hand.Left);
                string type = wrist.OpenTypeForTest;
                wrist.SettleOpen();
                wrist.Draw(data); wrist.Draw(data);
                if (name != null)
                {
                    png = Path.Combine(dir, $"wrist_stack_{name}{tag}.png");
                    wrist.Surf.SavePng(gpu, png);
                }
                if (close) wrist.CloseForTest();
                return type;
            }
            string opened = Tap(face1, "open", out var openPng);
            string failed = Shot("unityfailed", PrinterReport.Fake(PrinterState.Idle), UnityReport.Fake(UnityState.BuildFailed), out var sFail, out _);
            string clock = Shot("clock", null, null, out var sClock, out _);
            // the memory guard says low: the stack shows the memory widget, its tap the memory view with what uses the most
            var mg = new MemoryGuard { Fake = true };
            mg.Judge(0, 4.1f, 68);
            mg.SetTop(Top(), 0);
            data.Memory = mg;
            string mem = Shot("memory", null, null, out var sMem, out var face2);
            string memOpened = Tap(face2, "memopen", out var memPng);
            // a frame at rest with the memory view open, only the stack on the face (the other widgets' cards draw under the view)
            var face3 = Face().FindAll(x => x.Type == WatchStack.Kind);
            wcfg.Widgets = face3;
            wrist.Settle();
            wrist.Draw(data); wrist.Draw(data);
            Tap(face3, null, out _, false);
            var miss0 = Lang.Miss;
            Lang.Miss = null;
            for (int i = 0; i < 6; i++) wrist.Draw(data);
            long m0 = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 20; i++) wrist.Draw(data);
            long memFrame = (GC.GetAllocatedBytesForCurrentThread() - m0) / 20;
            if (Environment.GetEnvironmentVariable("ORBIT_PERF_TYPES") == "1") Tools.OnThisDayAllocTypes("stackmem" + tag, () => wrist.Draw(data));
            Lang.Miss = miss0;
            wrist.CloseForTest();
            data.Memory = null;
            // the same view without the guard (the CPU's graph, the RAM's line): what the style's own view makes - the list may add nothing
            wcfg.Widgets = new List<WatchWidget> { new() { Type = "ram", X = 0, Y = 0, W = 2, H = 1 } };
            wrist.Settle();
            wrist.OpenForTest("ram");
            wrist.SettleOpen();
            Lang.Miss = null;
            for (int i = 0; i < 6; i++) wrist.Draw(data);
            long b0 = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 20; i++) wrist.Draw(data);
            long baseFrame = (GC.GetAllocatedBytesForCurrentThread() - b0) / 20;
            Lang.Miss = miss0;
            wrist.CloseForTest();
            Want($"stack view{tag}: memory low '{sMem}' (want ram), a tap opened '{memOpened ?? "-"}' (want ram); a frame of the open memory view {memFrame} B, " +
                 $"the style's view without the guard {baseFrame} B (want no more)", sMem == "ram" && memOpened == "ram" && memFrame <= baseFrame);
            // a frame at rest (want 0): the stack showing the print
            (data.Printer, data.Unity) = (PrinterViewTools.Picture(), null);
            wcfg.Widgets = Face().FindAll(x => x.Type == WatchStack.Kind);
            wrist.Settle();
            var miss = Lang.Miss;
            Lang.Miss = null;
            for (int i = 0; i < 6; i++) wrist.Draw(data);
            long a0 = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 20; i++) wrist.Draw(data);
            long perFrame = (GC.GetAllocatedBytesForCurrentThread() - a0) / 20;
            if (Environment.GetEnvironmentVariable("ORBIT_PERF_TYPES") == "1") Tools.OnThisDayAllocTypes("stack" + tag, () => wrist.Draw(data));
            Lang.Miss = miss;
            Want($"stack view{tag}: a print '{sPrint}', a failed build '{sFail}', nothing '{sClock}' (want printer, unity, time); a tap opened '{opened ?? "-"}' (want printer)",
                 sPrint == "printer" && sFail == "unity" && sClock == "time" && opened == "printer");
            Want($"stack view{tag}: a frame at rest with only the stack on the face {perFrame} B (want 0)", perFrame == 0);
            Preview.RemoveAll(x => x.tag == tag);
            Preview.Add((tag, new[] { print, openPng ?? print, failed, clock, mem, memPng ?? mem }));
        }
        catch (Exception e) { Log.Error("stack view: " + e); Want($"stack view{tag}: ran to the end", false); }
        finally
        {
            wrist.CloseForTest();
            wrist.PointerLeave(Hand.Left);
            (wcfg.Face, wcfg.Widgets, wcfg.Grid, wcfg.Pages, wcfg.Page, wcfg.Background, data.Printer, data.Unity, data.FakeMedia, wrist.TestNow, data.Net, data.Fbt,
                data.Memory) = keep;
        }
    }

    // ORBIT_SNAP_ONLY=stack
    public static int Only(WristPanel wrist, PanelData data, ConfigStore cfg, Painter painter, Gpu gpu, string dir)
    {
        int failed0 = Tools.WantsFailed, layout = 0;
        var culture = System.Globalization.CultureInfo.CurrentCulture;
        System.Globalization.CultureInfo.CurrentCulture = Tools.SnapCulture;
        DataChecks(wrist, data, cfg);
        foreach (var (style, tag) in new[] { ("modern", ""), ("classic", "_95"), ("xp", "_xp"), ("aero", "_aero"), ("mac", "_mac"), ("terminal", "_term"), (CyberHud.Id, "_cyber") })
        {
            cfg.Data.Appearance = new AppearanceConfig { Style = style, Clock24h = true };
            Theme.Apply(cfg.Data.Appearance);
            Run(wrist, data, cfg, gpu, dir, tag);
            string f0 = cfg.Data.Wrist.Face;
            layout += Tools.LayoutCheckFor(wrist, data, cfg, painter, gpu, dir, tag.Length > 0 ? tag[1..] : "modern", WatchStack.Kind);
            cfg.Data.Wrist.Face = f0;
            cfg.Data.Wrist.Widgets = null;
        }
        cfg.Data.Appearance = new AppearanceConfig { Clock24h = true };
        Theme.Apply(cfg.Data.Appearance);
        PreviewSheet(dir);
        System.Globalization.CultureInfo.CurrentCulture = culture;
        Log.Info($"layout stack: {layout} problem(s) in every style");
        return layout > 0 ? 1 : Tools.WantsExit(failed0);
    }

    public static void PreviewSheet(string dir)
    {
        if (Preview.Count == 0) return;
        const int W = 640, H = 440, Gap = 12, Label = 26;
        using var sheet = new Bitmap(6 * W + 7 * Gap, Preview.Count * (H + Label + Gap) + Gap);
        using (var g = Graphics.FromImage(sheet))
        {
            g.Clear(Color.FromArgb(255, 32, 34, 40));
            using var font = new Font("Segoe UI", 12, FontStyle.Bold, GraphicsUnit.Pixel);
            for (int i = 0; i < Preview.Count; i++)
            {
                var (t, shots) = Preview[i];
                float y = Gap + i * (H + Label + Gap);
                g.DrawString($"{(t.Length == 0 ? "modern" : t[1..])}: the stack (top left) showing a print, its tap opened, a failed build, nothing (the clock), memory low, the memory view", font, Brushes.White, Gap, y + 4);
                int k = 0;
                foreach (var f in shots)
                {
                    using (var b = new Bitmap(f)) g.DrawImage(b, Gap + k * (W + Gap), y + Label, W, H);
                    k++;
                }
            }
        }
        string path = Path.Combine(dir, "stack_preview.png");
        sheet.Save(path, ImageFormat.Png);
        Log.Info("stack: every style side by side: " + path);
    }
}
