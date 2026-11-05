using System;
using System.Drawing;
using System.Globalization;
using Vortice.DirectWrite;
using T = Orbit.TerminalSkin;

namespace Orbit;

// The Internet widget ("net"; the pings and the day's stalls: Sys/NetWatch.cs; Erik 10-29). 1x1: the internet's answer in ms (a stall:
// amber / red, no answer: "Down"); 2x1: that with the router's answer in the caption row and the last two minutes as bars beside it; 2x2:
// the last 10 minutes under it and the day - how many stalls, the longest, the last one. The 4 x 3 page's S, M, L the same, bigger. A
// tap opens it: the answer big with what it means (the router answering or not says which side is down), the day's events - a stall's
// time, length, its slowest answer or its seconds without one, whether the router went too, a new public address, VRChat dropping you
// - and the last 10 minutes as a graph (a square-root scale: the router's 1 ms and a 1.5 s stall on one graph); its cards' switch.
// Modern (Cyber through the same helpers); the retro styles: 95's System Monitor (a chart, a list box, the status line; XP, 7 and the
// Mac in their own frames), the Terminal's `ping`.
// The texts are made when a report (every second) or the language changes: a frame at rest makes nothing.
public sealed partial class WristPanel
{
    public const string NetKindIcon = "";      // Segoe's globe: the widget in the editor's palette
    static readonly string[] CapNet = { "Internet", "Net" };
    static readonly string[] NetAxis = { "10", "100", "500", "1 s" };
    static readonly int[] NetAxisMs = { 10, 100, 500, 1000 };
    const int NetRows = 3, NetRows95 = 4;
    int _netSeen = int.MinValue;

    sealed class NetText
    {
        public NetReport R;
        public int Lang = -1;
        public bool None;                            // nothing measured yet
        public StatLevel Level;
        public float Frac;
        public string Value, Unit, Router, RouterShort, Status, RouterLine, Where, Today, WToday, Last, Kicks;
        public bool LastKick;
        public string Head95, Status95, Value95, Router95, Line95, TBig, TCap;
        public string[] RowTime = new string[NetRows95], RowText = new string[NetRows95], TLines = new string[6];
        public bool[] RowKick = new bool[NetRows95];
        public uint[] TInk = new uint[6];
        public int Rows;
    }
    readonly NetText _nt = new();

    // the scale of the bars and the graph: the square root of 0 .. 1 s (1 ms 0.03, 40 ms 0.2, 100 ms 0.32, 500 ms 0.71)
    static float NetFrac(int ms) => ms < 0 ? 1 : MathF.Sqrt(Math.Min(ms, 1000) / 1000f);

    // fine under 150 ms; amber to 500; red from there and with no answer
    static StatLevel NetLevel(int ms) => ms < 0 || ms >= NetTrack.SlowMs ? StatLevel.Bad : ms >= 150 ? StatLevel.Warn : StatLevel.Ok;

    uint NetColor(StatLevel lv) => Theme.Cyber ? (lv == StatLevel.Ok ? CyC : lv == StatLevel.Warn ? CyY : CyR) : Bento.Level(lv, RoleColor("net"));

    static string When(DateTime t) => t.ToString("t", CultureInfo.CurrentCulture);

    // an event as the lists write it, what matters most first (a row cut short still says it): "Stalled 6 s · VRChat dropped you · new
    // address · 4 s without an answer · router fine" (the router gone: right after the length)
    static string NetEventText(NetEvent e)
    {
        switch (e.Kind)
        {
            case NetEvent.Kinds.Kick: return Lang.T("VRChat dropped you - the internet was fine");
            case NetEvent.Kinds.NewIp: return Lang.T("New public address");
        }
        string s = Lang.F("Stalled {0}", NetCards.Dur(e.Seconds));
        if (e.RouterLost) s += " · " + Lang.T("router gone too");
        if (e.Kick) s += " · " + Lang.C("net", "VRChat dropped you");
        if (e.NewIp) s += " · " + Lang.T("new address");
        s += " · " + (e.Lost > 0 ? Lang.F("{0} without an answer", NetCards.Dur(e.Lost)) : Lang.F("slowest {0}", NetCards.Ms(e.Worst)));
        if (!e.RouterLost) s += " · " + Lang.T("router fine");
        return s;
    }

    // the texts of this report (made again only for another report or language)
    NetText NetTexts(PanelData d)
    {
        var r = d.Net;
        var t = _nt;
        if (ReferenceEquals(r, t.R) && t.Lang == Lang.Version) return t;
        (t.R, t.Lang) = (r, Lang.Version);
        var st = r?.State ?? NetState.Unknown;
        int ms = r?.Ms ?? -1, gw = r?.RouterMs ?? -2;
        bool down = st is NetState.Down or NetState.NoRouter;
        t.None = st == NetState.Unknown;
        t.Level = t.None ? StatLevel.Ok : down ? StatLevel.Bad : st == NetState.Slow ? (ms >= NetTrack.SlowMs ? StatLevel.Bad : StatLevel.Warn) : NetLevel(ms);
        t.Frac = t.None ? -1 : down ? 1 : NetFrac(ms);
        t.Value = t.None ? "–" : down ? Lang.T("Down") : ms.ToString(CultureInfo.CurrentCulture);
        t.Unit = t.None || down ? null : "ms";
        t.Router = gw >= 0 ? Lang.F("router {0} ms", gw) : Lang.T(gw == -1 ? "router down" : "no router");
        t.RouterShort = gw >= 0 ? Lang.F("{0} ms", gw) : null;
        double open = r?.Open?.Seconds ?? 0;
        t.Status = Lang.T(st switch
        {
            NetState.Ok => "Online", NetState.Slow => "Slow answers", NetState.Down => "No internet", NetState.NoRouter => "No network", _ => "Measuring...",
        });
        t.RouterLine = gw >= 0 ? Lang.F("Router: {0} ms", gw) : Lang.T(gw == -1 ? "Router: no answer" : "No router found");
        t.Where = st switch
        {
            NetState.Ok => Lang.T("Pinging 1.1.1.1 and 8.8.8.8"),
            NetState.Slow => Lang.F("Slow for {0}", NetCards.Dur(open)),
            NetState.Down => Lang.F("No answer for {0}", NetCards.Dur(open)),
            NetState.NoRouter => Lang.T("The cable, the adapter or the router"),
            _ => "",
        };
        int stalls = r?.Stalls ?? 0, kicks = r?.Kicks ?? 0;
        t.Today = stalls == 0 ? Lang.T("No stalls today")
            : (stalls == 1 ? Lang.T("1 stall today") : Lang.F("{0} stalls today", stalls)) + " · " + Lang.F("longest {0}", NetCards.Dur(r.Longest));
        t.WToday = stalls == 0 ? Lang.T("No stalls today") : stalls == 1 ? Lang.T("1 stall today") : Lang.F("{0} stalls today", stalls);
        t.Kicks = kicks == 0 ? null : kicks == 1 ? Lang.T("VRChat dropped you once") : Lang.F("VRChat dropped you {0} times", kicks);
        var today = r?.Today ?? Array.Empty<NetEvent>();
        t.Last = today.Length == 0 ? null : Lang.F("Last: {0}", When(today[0].At)) + " · " +
            (today[0].Kind == NetEvent.Kinds.Stall ? NetCards.Dur(today[0].Seconds) : NetEventText(today[0]));
        t.LastKick = today.Length > 0 && today[0].Kick;
        t.Rows = Math.Min(NetRows95, today.Length);
        for (int i = 0; i < t.Rows; i++)
        {
            t.RowTime[i] = When(today[i].At);
            t.RowText[i] = NetEventText(today[i]);
            t.RowKick[i] = today[i].Kick;
        }
        // 95's: the chart's heading, the status line beside OK
        t.Head95 = Lang.F("Internet: {0}", down ? Lang.T(st == NetState.NoRouter ? "No network" : "No internet") : t.None ? "–" : NetCards.Ms(ms)) + "   " +
                   (gw >= 0 ? Lang.F("Router: {0} ms", gw) : Lang.T(gw == -1 ? "Router: no answer" : "No router found"));
        t.Status95 = t.Today;
        t.Value95 = t.Unit != null ? t.Value + " ms" : t.Value;
        t.Router95 = gw >= 0 ? gw.ToString(CultureInfo.CurrentCulture) + " ms" : "–";
        t.Line95 = Lang.F("Internet: {0}", t.Value95);
        // the Terminal's `ping`: the last answers, oldest first, the router, the day
        t.TBig = t.None ? "--" : down ? "DOWN" : ms.ToString(CultureInfo.InvariantCulture);
        t.TCap = t.None ? "PING" : down ? (st == NetState.NoRouter ? "NO LAN" : "LAN OK") : "MS";      // (a 1x1's width: 6 cells)
        int n = r?.Count ?? 0;
        for (int i = 0; i < 3; i++)
        {
            int si = n - 3 + i;
            int v = si >= 0 ? r.Net(si) : int.MinValue;
            t.TLines[i] = v == int.MinValue ? "" : v < 0 ? "request timed out" : $"time={v} ms";
            t.TInk[i] = v < 0 || v >= NetTrack.SlowMs ? T.HOT : T.INK;
        }
        t.TLines[3] = gw >= 0 ? Lang.F("router {0} ms", gw) : Lang.T(gw == -1 ? "router timed out" : "no router");
        t.TInk[3] = gw >= 0 ? T.MID : T.HOT;
        t.TLines[4] = t.WToday;
        t.TInk[4] = T.DIM;
        t.TLines[5] = kicks == 0 ? "" : Lang.F("vrchat drop x{0}", kicks);
        t.TInk[5] = T.HOT;
        return t;
    }

    // every Update: a new second's report - the watch draws again when an Internet widget or its opened view is there
    bool NetChanged(PanelData d)
    {
        int s = d.Net?.Seq ?? -1;
        if (s == _netSeen) return false;
        _netSeen = s;
        return C.Face == "custom" && (HasWidget(NetWatch.Kind) || DetailIs("net"));
    }

    // its cards' switch (the opened view's): on unless switched off (NetConfig.Alerts)
    bool NetAlertsOn => NetWatch.AlertsOn(_cfg.Data);

    void SetNetAlerts(bool on)
    {
        (_cfg.Data.Net ??= new NetConfig()).Alerts = on;
        _cfg.MarkDirty();
        _dirty = true;
    }

    // --snapshot's hooks: what the widget writes as its value; the opened view's rows
    public string NetShown(PanelData d) => NetTexts(d).Value;
    public string NetRowsShown(PanelData d)
    {
        var t = NetTexts(d);
        return t.Rows == 0 ? t.Today : t.RowTime[0] + " " + t.RowText[0];
    }

    // ================= Modern (and Cyber, through the same helpers) =================

    void NetOrbit(RectangleF r, WatchWidget w, PanelData d, int id)
    {
        var t = NetTexts(d);
        uint vc = t.None ? (Theme.Cyber ? CyberHud.Faint : Bento.Faint) : Theme.Cyber ? CyW : Bento.Level(t.Level, Bento.Text);
        if (w.W == 1 && w.H == 1)
        {
            Small(r, CapNet, t.Value, t.Unit, t.Frac, NetColor(t.Level), vc, Ui.Id("wnm", id), lv: t.Level);
            return;
        }
        float pad = PadX(r), x = r.X + pad, iw = r.Width - 2 * pad, h = w.H >= 2 ? (_big ? 116 : 96) : r.Height;
        var top = new RectangleF(r.X, r.Y, r.Width, h);
        CaptionRow(top, t.Router, CapNet, t.Level, t.RouterShort);
        float vw = ValueUnit(x, r.Y + MBase, iw * 0.5f, t.Value, t.Unit, _big ? 52 : 40, 24, vc);
        if (w.H < 2)
        {
            // the last two minutes beside the value, their bottom on its baseline
            float bx = x + vw + 14, bt = r.Y + CapBase + 12;
            if (r.Right - pad - bx >= 30) NetBars(RectangleF.FromLTRB(bx, bt, r.Right - pad, r.Y + MBase), d.Net, 120, 4);
            return;
        }
        // the last 10 minutes; the day: how many and the longest, the last one
        float lines = t.Last != null ? 2 : 1, by = r.Bottom - 14 - (lines - 1) * 22;
        float bt2 = r.Y + h + 4, bb = by - 26;
        if (bb - bt2 >= 14) NetBars(RectangleF.FromLTRB(x, bt2, x + iw, bb), d.Net, NetReport.History, 4);
        TextAt(PhotoCut(t.WToday, iw, SmallText), x, by, iw + 2, Theme.Cyber ? CyW : Bento.Text, SmallText, FontWeight.SemiBold);
        if (t.Last != null)
            TextAt(PhotoCut(t.Last, iw, SmallText, FontWeight.Normal), x, by + 22, iw + 2, t.LastKick ? (Theme.Cyber ? CyR : Readable(Bento.Level(StatLevel.Warn, Bento.Text), 0, true)) : Theme.Cyber ? Sub : ReadableSub(), SmallText,
                FontWeight.Normal);      // (on a coloured card the warning is the text colour, the grey lifted: the styles' contrast check)
    }

    // The last 'span' seconds as columns ~colW px wide, the newest at the right: each the slowest answer of its seconds (its colour its
    // level), a second without one a full column in the warning red; not measured yet: nothing (the track alone)
    void NetBars(RectangleF b, NetReport r, int span, float colW)
    {
        _p.Fill(new RectangleF(b.X, b.Bottom - 1, b.Width, 1), Theme.Cyber ? CyberHud.Line : Bento.Track);
        if (r == null || r.Count == 0) return;
        int cols = Math.Max(1, (int)(b.Width / colW));
        float cw = b.Width / cols;
        for (int c = 0; c < cols; c++)
        {
            int i0 = span * c / cols, i1 = Math.Max(i0 + 1, span * (c + 1) / cols), worst = int.MinValue;
            bool lost = false;
            for (int i = i0; i < i1; i++)
            {
                int si = r.Count - span + i;
                if (si < 0) continue;
                int v = r.Net(si);
                if (v < 0) lost = true;
                else if (v > worst) worst = v;
            }
            if (!lost && worst == int.MinValue) continue;
            float hh = lost ? b.Height : MathF.Max(2, NetFrac(worst) * b.Height);
            _p.Fill(new RectangleF(b.X + c * cw, b.Bottom - hh, MathF.Max(1, cw - 1.5f), hh), NetColor(lost ? StatLevel.Bad : NetLevel(worst)));
        }
    }

    // the router's answers as a line over the same columns (no answer: a red mark at the top; none known: nothing)
    void NetRouterLine(RectangleF b, NetReport r, int span, float colW, uint c, float width)
    {
        if (r == null || r.Count < 2) return;
        int cols = Math.Max(1, (int)(b.Width / colW));
        float cw = b.Width / cols, px = float.NaN, py = 0;
        for (int k = 0; k < cols; k++)
        {
            int i0 = span * k / cols, i1 = Math.Max(i0 + 1, span * (k + 1) / cols), worst = int.MinValue;
            bool lost = false, any = false;
            for (int i = i0; i < i1; i++)
            {
                int si = r.Count - span + i;
                if (si < 0) continue;
                int v = r.Router(si);
                if (v == -2) continue;
                any = true;
                if (v < 0) lost = true;
                else if (v > worst) worst = v;
            }
            float x = b.X + k * cw + cw / 2;
            if (!any || lost)
            {
                if (lost) _p.Fill(new RectangleF(x - 1, b.Y, 2, 6), NetColor(StatLevel.Bad));
                px = float.NaN;
                continue;
            }
            float y = b.Bottom - NetFrac(worst) * b.Height;
            if (!float.IsNaN(px)) _p.Line(px, py, x, y, c, width);
            (px, py) = (x, y);
        }
    }

    // E: the opened card. Its heading is DrawDetail's. Left: the answer big, what it means, the router, how long; right: the day and its
    // newest events (VRChat's drops in the warning colour), the cards' switch; under them the last 10 minutes as a graph
    void NetDetail(RectangleF c, PanelData d)
    {
        var t = NetTexts(d);
        var r = d.Net;
        bool cy = Theme.Cyber;
        uint text = cy ? CyW : Bento.Text, faint = cy ? CyberHud.Faint : Bento.Faint;
        float lw = MathF.Floor(c.Width * 0.42f), rx = c.X + lw + 22, rw = c.Right - rx;
        uint vc = t.None ? faint : cy ? CyW : Bento.Level(t.Level, Bento.Text);
        ValueUnit(c.X, c.Y + 46, lw, t.Value, t.Unit, 58, 30, vc);
        TextAt(PhotoCut(t.Status, lw, 20), c.X, c.Y + 76, lw + 2, t.Level == StatLevel.Ok ? text : NetColor(t.Level), 20, FontWeight.SemiBold);
        TextAt(PhotoCut(t.RouterLine, lw, SmallText), c.X, c.Y + 102, lw + 2, Sub, SmallText, FontWeight.SemiBold);
        TextAt(PhotoCut(t.Where, lw, SmallText, FontWeight.Normal), c.X, c.Y + 126, lw + 2, Sub, SmallText, FontWeight.Normal);
        // the day, its events; the cards' switch at the top right
        bool on = NetAlertsOn;
        const float bw = 124;
        if (Press("wdnal", new RectangleF(c.Right - bw, c.Y - 4, bw, 36), "", "Alerts", on, true, 18)) SetNetAlerts(!on);
        CapText(Upper("Today"), rx, c.Y + 18, rw - bw - 8, Sub);
        TextAt(PhotoCut(t.Today, rw, SmallText), rx, c.Y + 54, rw + 2, text, SmallText, FontWeight.SemiBold);
        float ty = c.Y + 78;
        if (t.Kicks != null) { TextAt(PhotoCut(t.Kicks, rw, SmallText, FontWeight.Normal), rx, ty, rw + 2, cy ? CyR : Bento.WarnInk, SmallText, FontWeight.Normal); ty += 24; }
        float tw = 0;
        for (int i = 0; i < t.Rows && i < NetRows; i++) tw = MathF.Max(tw, _p.MeasureWidth(t.RowTime[i], SmallText, FontWeight.SemiBold));
        tw += 10;
        for (int i = 0; i < t.Rows && i < NetRows && ty <= c.Y + 150; i++, ty += 24)
        {
            TextAt(t.RowTime[i], rx, ty, tw, Sub, SmallText, FontWeight.SemiBold);
            TextAt(PhotoCut(t.RowText[i], rw - tw, SmallText, FontWeight.Normal), rx + tw, ty, rw - tw + 2, t.RowKick[i] ? (cy ? CyR : Bento.WarnInk) : text, SmallText,
                FontWeight.Normal);
        }
        // the graph: the square-root scale's lines at 10 ms, 100, 500, 1 s; the internet as bars, the router as a line
        var g = new RectangleF(c.X, c.Y + 160, c.Width, c.Height - 160);
        if (g.Height < 60) return;
        CapText(Upper("Last 10 minutes"), g.X, g.Y + 16, g.Width, Sub);
        var b = new RectangleF(g.X + 34, g.Y + 28, g.Width - 34, g.Height - 30);
        uint grid = cy ? CyberHud.Line : Bento.Track;
        for (int i = 0; i < NetAxis.Length; i++)
        {
            float y = MathF.Round(b.Bottom - NetFrac(NetAxisMs[i]) * b.Height);
            _p.Fill(new RectangleF(b.X, y, b.Width, 1), grid);
            TextAt(NetAxis[i], g.X, y + 5, 33, Sub, CapSize, FontWeight.SemiBold);
        }
        NetBars(b, r, NetReport.History, 3);
        uint rc = cy ? CyY : Bento.DataPurple;
        NetRouterLine(b, r, NetReport.History, 3, rc, 2);
        // the legend at the graph's top right
        float lw1 = _p.MeasureTracked(Upper("Router"), CapSize, FontWeight.SemiBold, CapTrack);
        _p.Fill(new RectangleF(g.Right - lw1 - 14, g.Y + 9, 10, 4), rc);
        CapText(Upper("Router"), g.Right - lw1, g.Y + 16, lw1 + 2, Sub);
        float lw2 = _p.MeasureTracked(Upper("Internet"), CapSize, FontWeight.SemiBold, CapTrack);
        _p.Fill(new RectangleF(g.Right - lw1 - 30 - lw2 - 14, g.Y + 9, 10, 4), NetColor(StatLevel.Ok));
        CapText(Upper("Internet"), g.Right - lw1 - 30 - lw2, g.Y + 16, lw2 + 2, Sub);
    }

    // ================= the retro styles: System Monitor (95; XP, 7 and the Mac in their skins) =================

    // c: the window's inside. light: 7's glass (white words)
    void Net95(RectangleF c, PanelData d, WatchWidget w, bool light = false)
    {
        var t = NetTexts(d);
        var r = d.Net;
        uint ink = light ? 0xFFFFFFFF : Blk95, grey = light ? 0xFFD6E4F5 : Gry95;
        uint warm = t.Level switch { StatLevel.Bad => light ? 0xFFFFA48F : 0xFF800000, StatLevel.Warn => light ? 0xFFFFD866 : 0xFF806000, _ => ink };
        string value = t.Value95;
        if (w.W == 1 && w.H == 1 || c.Width < 70)
        {
            float vy = MathF.Floor(c.Y + (c.Height - 28) / 2);
            _ui.Text95(PhotoCut(value, c.Width - 2, 13, FontWeight.Bold, null, 1), new RectangleF(c.X, vy, c.Width, 15), warm, true, TextAlignment.Center, size: 13);
            _ui.Text95("Internet", new RectangleF(c.X, vy + 15, c.Width, 13), grey, false, TextAlignment.Center);
            return;
        }
        int gw = r?.RouterMs ?? -2;
        string router = t.Router95;
        if (c.Height < 56)
        {
            // one row: the internet and the router side by side
            float hw = MathF.Floor(c.Width / 2), vy = MathF.Floor(c.Y + (c.Height - 28) / 2);
            _ui.Text95(PhotoCut(value, hw - 2, 13, FontWeight.Bold, null, 1), new RectangleF(c.X, vy, hw, 15), warm, true, TextAlignment.Center, size: 13);
            _ui.Text95("Internet", new RectangleF(c.X, vy + 15, hw, 13), grey, false, TextAlignment.Center);
            _ui.Text95(PhotoCut(router, c.Width - hw - 2, 13, FontWeight.Bold, null, 1), new RectangleF(c.X + hw, vy, c.Width - hw, 15), gw == -1 ? warm : ink, true,
                TextAlignment.Center, size: 13);
            _ui.Text95("Router", new RectangleF(c.X + hw, vy + 15, c.Width - hw, 13), grey, false, TextAlignment.Center);
            return;
        }
        // the answers, what they mean; the last 10 minutes; the day
        float y = c.Y + 2;
        _ui.Text95(PhotoCut(t.Line95, c.Width - 8, Ui.F95, FontWeight.Normal, null, 1), new RectangleF(c.X + 4, y, c.Width - 8, 13), warm);
        _ui.Text95(PhotoCut(t.RouterLine, c.Width - 8, Ui.F95, FontWeight.Normal, null, 1), new RectangleF(c.X + 4, y + 14, c.Width - 8, 13), ink);
        _ui.Text95(PhotoCut(t.Status, c.Width - 8, Ui.F95, FontWeight.Normal, null, 1), new RectangleF(c.X + 4, y + 28, c.Width - 8, 13), t.Level == StatLevel.Ok ? grey : warm);
        float bottom = c.Bottom - 16;
        var ch = new RectangleF(c.X + 4, y + 44, c.Width - 8, bottom - (y + 44));
        if (ch.Height >= 12) NetChart95(ch, r, "");
        _ui.Text95(PhotoCut(t.WToday, c.Width - 8, Ui.F95, FontWeight.Normal, null, 1), new RectangleF(c.X + 4, c.Bottom - 14, c.Width - 8, 13), grey);
    }

    // a chart pane: white in its sunken box, a dotted line at 10 / 100 / 500 ms, the internet's answers as a line (no answer: a red stroke
    // the box's height), the router's dark red under it
    void NetChart95(RectangleF box, NetReport r, string label)
    {
        _p.Fill(box, Wht95);
        _p.Bevel(box, Painter.Edge.Sunken);
        var b = RectangleF.Inflate(box, -3, -3);
        for (int i = 0; i < 3; i++)
        {
            float gy = MathF.Floor(b.Bottom - NetFrac(NetAxisMs[i]) * b.Height);
            for (float x = b.X; x < b.Right; x += 4) _p.Fill(new RectangleF(x, gy, 1, 1), Gry95);
        }
        if (r != null && r.Count >= 2)
        {
            int span = NetReport.History, cols = Math.Max(1, (int)(b.Width / 2));
            float cw = b.Width / cols, px = float.NaN, py = 0;
            for (int k = 0; k < cols; k++)
            {
                int i0 = span * k / cols, i1 = Math.Max(i0 + 1, span * (k + 1) / cols), worst = int.MinValue;
                bool lost = false;
                for (int i = i0; i < i1; i++)
                {
                    int si = r.Count - span + i;
                    if (si < 0) continue;
                    int v = r.Net(si);
                    if (v < 0) lost = true;
                    else if (v > worst) worst = v;
                }
                float x = b.X + k * cw + cw / 2;
                if (lost) { _p.Fill(new RectangleF(MathF.Floor(x), b.Y, 1, b.Height), 0xFFFF0000); px = float.NaN; continue; }
                if (worst == int.MinValue) { px = float.NaN; continue; }
                float yy = b.Bottom - NetFrac(worst) * b.Height;
                if (!float.IsNaN(px)) _p.Line(px, py, x, yy, 0xFF000080, 1);
                (px, py) = (x, yy);
            }
            NetRouterLine(b, r, span, 2, 0xFF800000, 1);
        }
        if (label.Length > 0) _ui.Text95(PhotoCut(label, b.Width - 4, Ui.F95, FontWeight.Normal, null, 1), new RectangleF(b.X + 2, b.Y, b.Width - 4, 13), Blk95);
    }

    // Opened, in the window the style draws around it (title, X, OK): System Monitor - the chart with the answers at its top, the day's events
    // in a list box under it, the cards' switch and the day on the status line beside OK
    void Net95Detail(RectangleF c, PanelData d)
    {
        var t = NetTexts(d);
        var r = d.Net;
        bool on = NetAlertsOn, was = on;
        _ui.Check95("wdn95al", c.X, c.Bottom + 13, "&Alerts", ref on);
        if (on != was) SetNetAlerts(on);
        float sx = c.X + 19 + _ui.LabelWidth95("&Alerts") + 14, sw = c.Right - 75 - 8 - sx;
        if (sw > 30) _ui.Text95(PhotoCut(t.Status95, sw, Ui.F95, FontWeight.Normal, null, 1), new RectangleF(sx, c.Bottom + 10, sw, 13), Blk95);
        float ch = MathF.Floor(c.Height * 0.48f);
        NetChart95(new RectangleF(c.X, c.Y, c.Width, ch), r, t.Head95);
        // the list box: the day's newest events, a row each (the time, what happened); none: what the day is
        var box = new RectangleF(c.X, c.Y + ch + 4, c.Width, c.Bottom - (c.Y + ch + 4));
        _p.Fill(box, Wht95);
        _p.Bevel(box, Painter.Edge.Sunken);
        var b = RectangleF.Inflate(box, -3, -2);
        if (t.Rows == 0)
        {
            _ui.Text95(PhotoCut(t.Today, b.Width - 4, Ui.F95, FontWeight.Normal, null, 1), new RectangleF(b.X + 2, b.Y + 1, b.Width - 4, 13), Gry95);
            return;
        }
        float tw = 0;
        for (int i = 0; i < t.Rows; i++) tw = MathF.Max(tw, _ui.Width95(t.RowTime[i]));
        tw += 8;
        for (int i = 0; i < t.Rows && b.Y + 1 + i * 14 + 13 <= b.Bottom + 1; i++)
        {
            float y = b.Y + 1 + i * 14;
            uint ink = t.RowKick[i] ? 0xFF800000 : Blk95;
            _ui.Text95(t.RowTime[i], new RectangleF(b.X + 2, y, tw, 13), ink);
            _ui.Text95(PhotoCut(t.RowText[i], b.Width - tw - 4, Ui.F95, FontWeight.Normal, null, 1), new RectangleF(b.X + 2 + tw, y, b.Width - tw - 4, 13), ink);
        }
    }

    // ================= the Terminal: `ping` =================

    void TNet(RectangleF c, PanelData d, WatchWidget w)
    {
        var t = NetTexts(d);
        uint ink = t.Level == StatLevel.Ok ? T.INK : T.HOT;
        if (w.W == 1 && w.H == 1 || c.Width < 70) { TValue(c, t.TBig, t.TCap, ink); return; }
        float x = c.X + 2, y = c.Y + 2, cw = c.Width - 4;
        if (c.Height < 56)
        {
            // the last answer and the router's
            float cy = MathF.Floor(c.Y + (c.Height - 18) / 2);
            TCaps(PhotoCut(t.TLines[2].Length > 0 ? t.TLines[2] : "PING 1.1.1.1", cw, Ui.F95, FontWeight.Normal, null, 2), x, cy, t.TInk[2]);
            TCaps(PhotoCut(t.TLines[3], cw, Ui.F95, FontWeight.Normal, null, 2), x, cy + 11, t.TInk[3]);
            return;
        }
        // as `ping` prints it: the address, the last three answers, the router, the day
        TCaps("PING 1.1.1.1", x, y, T.DIM);
        float ly = y + 11;
        for (int i = 0; i < 6 && ly + 7 <= c.Bottom; i++)
        {
            if (t.TLines[i].Length == 0) continue;
            TCaps(PhotoCut(t.TLines[i], cw, Ui.F95, FontWeight.Normal, null, 2), x, ly, t.TInk[i]);
            ly += 11;
        }
    }
}
