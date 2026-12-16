using System;
using System.Collections.Generic;
using System.Drawing;
using Vortice.DirectWrite;

namespace Orbit;

// The smart stack ("stack"; Erik 12-12 "esetleg az 1-est" - like the Apple Watch's Smart Stack): one card that shows what matters now -
// memory running out, a timer that rang, a print that failed or paused, a build or upload that failed (at once); then a print under way
// (and for a while after it ended), Unity's build / upload (and a while after), a timer or stopwatch running, the song playing; else the
// clock. What it shows is drawn as itself - its own card, its look, its opened view on a tap - at the stack's place and size (a proxy
// widget of that kind, one per kind, kept: nothing is made per frame). A new pick waits StackHold first (a song paused and played again
// does not flip it) and slides up into the card (Motion Full); the retro styles just switch, as 1995 did. As it switches - like the
// Apple Watch's while you scroll it - a column of dots at the card's right edge says how many there are to flip through (what matters
// and the clock) and which one shows, then fades.
// 1.21 (Erik 12-16 "mehet mind 2"): which kinds it may show is the editor's (WatchWidget.Items; null = all, the clock always); the stick
// over the card flips through them (down: the next, up: the one before), and what was picked so stays StackManualFor - or until
// something else becomes the most important.
// The kinds it can show count as on the page wherever a stack is (WatchStack.Covers in WatchPages.Any, HasWidget, the folders): their
// sources run and their changes redraw the watch as if those widgets were there.
public static class WatchStack
{
    public const string Kind = "stack";
    public const string Fallback = "time";
    // what it can show, the clock last; the ones the editor lets you pick (the clock always shows when nothing else does)
    public static readonly string[] Kinds = { "ram", "timer", "printer", "unity", "stopwatch", "media", Fallback };
    public static readonly string[] Choices = { "ram", "timer", "stopwatch", "media", "printer", "unity" };

    // the chip's name: the memory widget's own is "Memory" - in the stack it is the warning
    public static string ChoiceName(string kind) => kind == "ram" ? "Low memory" : WatchWidgets.Find(kind)?.Name ?? kind;

    // a stack may show this kind (the editor's choice; the clock always)
    public static bool Shows(WatchWidget w, string type) => type == Fallback || w.Items == null || w.Items.Contains(type);

    // a stack counts as each kind it can show
    public static bool Covers(WatchWidget w, string type) => w?.Type == Kind && Array.IndexOf(Kinds, type) >= 0 && Shows(w, type);
}

public sealed partial class WristPanel
{
    public const string StackKindIcon = "";       // Segoe's layers: the widget in the editor's palette
    public const double StackHold = 1.5;                // s a new pick must stay the best before it shows (an urgent one: at once)
    public const double StackSlide = 0.45;              // s of the slide
    public const double StackManualFor = 30;            // s a kind picked with the stick stays
    const double StackPrintAfter = 30, StackUnityAfter = 10;      // minutes a finished print / a finished build or upload still shows

    sealed class StackState
    {
        public string Shown, Prev, Want, Manual, ManualBest;
        public double WantSince, SwitchAt = -10, ManualUntil;
        public int Dir = 1;                             // the last switch: +1 slid up (the next), -1 down (the one before)
        public readonly string[] Cycle = new string[WatchStack.Kinds.Length];       // what matters now, best first, then the clock
        public int CycleN, Index;                       // how many, where the shown one is among them
        public readonly Dictionary<string, WatchWidget> Proxies = new();
    }
    readonly Dictionary<WatchWidget, StackState> _stacks = new();
    readonly string[] _stackRel = new string[WatchStack.Kinds.Length];
    readonly int[] _stackScore = new int[WatchStack.Kinds.Length];
    int _stackDir = 1;                                  // the slide's way for the stack StackShown just answered for

    bool StackRecent(DateTime at, double minutes) => at != DateTime.MinValue && (Now - at).TotalMinutes < minutes;

    // what matters now among what this stack may show, best first (into _stackRel; the count), and whether the best must show at once
    int StackRank(WatchWidget w, PanelData d, out bool urgent)
    {
        int n = 0;
        bool first = false;
        void Add(WatchWidget w, string kind, int score, bool now)
        {
            if (!WatchStack.Shows(w, kind)) return;
            int i = n++;
            while (i > 0 && _stackScore[i - 1] < score) { _stackRel[i] = _stackRel[i - 1]; _stackScore[i] = _stackScore[i - 1]; i--; }
            (_stackRel[i], _stackScore[i]) = (kind, score);
            if (i == 0) first = now;
        }
        var m = d.Memory;
        if (m != null && m.Level != MemLevel.Ok) Add(w, "ram", m.Level == MemLevel.Critical ? 130 : 115, true);
        if (_timer == TimerState.Done) Add(w, "timer", 120, true);
        else if (_timer == TimerState.Running) Add(w, "timer", 80, false);
        var p = d.Printer;
        if (p != null)
        {
            if (p.State == PrinterState.Paused || p.State == PrinterState.Failed && StackRecent(p.Ended, StackPrintAfter)) Add(w, "printer", 110, true);
            else if (p.Active) Add(w, "printer", 100, false);
            else if (p.State is PrinterState.Finished or PrinterState.Cancelled && StackRecent(p.Ended, StackPrintAfter)) Add(w, "printer", 90, false);
        }
        var u = d.Unity;
        if (u != null && !u.Stale)
        {
            if (u.State is UnityState.BuildFailed or UnityState.UploadFailed && StackRecent(u.Since, StackUnityAfter)) Add(w, "unity", 105, true);
            else if (u.Active) Add(w, "unity", 95, false);
            else if (u.State is UnityState.Built or UnityState.Uploaded && StackRecent(u.Since, StackUnityAfter)) Add(w, "unity", 85, false);
        }
        if (_swRunning) Add(w, "stopwatch", 70, false);
        if (MediaNow(d).playing) Add(w, "media", 50, false);
        urgent = first;
        return n;
    }

    // the widget the stack shows now (its proxy), the one it slides away from (null: none) and how far (1: done); now: Clock.Now
    WatchWidget StackShown(WatchWidget w, PanelData d, double now, out WatchWidget prev, out float slide)
    {
        if (!_stacks.TryGetValue(w, out var s)) _stacks[w] = s = new StackState();
        int n = StackRank(w, d, out bool urgent);
        string best = n > 0 ? _stackRel[0] : WatchStack.Fallback;
        s.CycleN = 0;
        for (int i = 0; i < n; i++) s.Cycle[s.CycleN++] = _stackRel[i];
        s.Cycle[s.CycleN++] = WatchStack.Fallback;
        // a kind picked with the stick: until its time is up, or something else became the most important
        if (s.Manual != null && (now >= s.ManualUntil || best != s.ManualBest)) s.Manual = null;
        string want = s.Manual ?? best;
        if (s.Shown == null) s.Shown = want;                         // (the first time: at once)
        else if (want != s.Shown)
        {
            if (want != s.Want) (s.Want, s.WantSince) = (want, now);
            if (urgent || now - s.WantSince >= StackHold) (s.Prev, s.Shown, s.SwitchAt, s.Want, s.Dir) = (s.Shown, want, now, null, 1);
            else AnimWake.At(s.WantSince + StackHold);                // (drawn again when it is due)
        }
        else s.Want = null;
        s.Index = 0;
        for (int i = 0; i < s.CycleN; i++) if (s.Cycle[i] == s.Shown) { s.Index = i; break; }
        float t = (float)((now - s.SwitchAt) / StackSlide);
        slide = s.Prev != null && t < 1 && Motion.Full && !Motion.Still && !Theme.Classic ? Math.Max(0, t) : 1;
        if (slide < 1) _ui.Animating = true;
        _stackDir = s.Dir;
        prev = slide < 1 ? StackProxy(w, s, s.Prev) : null;
        return StackProxy(w, s, s.Shown);
    }

    // the stick over a stack's card: down (dir +1) the next of what matters (the clock after the last), up the one before; true: it moved
    bool StackFlip(WatchWidget w, int dir, double now)
    {
        if (!_stacks.TryGetValue(w, out var s) || s.CycleN < 2 || s.Shown == null) return false;
        int i = Array.IndexOf(s.Cycle, s.Shown, 0, s.CycleN), n = s.CycleN;
        string next = s.Cycle[((Math.Max(0, i) + dir) % n + n) % n];
        if (next == s.Shown) return false;
        (s.Prev, s.Shown, s.SwitchAt, s.Want, s.Dir) = (s.Shown, next, now, null, dir);
        (s.Manual, s.ManualUntil, s.ManualBest) = (next, now + StackManualFor, s.Cycle[0]);
        AnimWake.At(s.ManualUntil);                                   // (back to what matters when its time is up)
        _ui.Animating = true;
        return true;
    }

    // the stick over the card (the page's draw, before the stack is resolved): a notch a step
    void StackWheel(WatchWidget w, RectangleF r, double now)
    {
        if (_ui.Wheel == 0 || _ui.Inert || !_ui.OverNow(r)) return;
        if (StackFlip(w, _ui.Wheel < 0 ? 1 : -1, now)) _ui.Wheel = 0;
    }

    // a kind's widget at the stack's place, size and look (made once a kind)
    static WatchWidget StackProxy(WatchWidget w, StackState s, string kind)
    {
        if (!s.Proxies.TryGetValue(kind, out var p)) s.Proxies[kind] = p = new WatchWidget { Type = kind };
        (p.X, p.Y, p.W, p.H, p.Style, p.Color, p.Color2) = (w.X, w.Y, w.W, w.H, w.Style, w.Color, w.Color2);
        return p;
    }

    // the old content out and the new in, inside the card: up for the next, down for the one before
    void StackSlideDraw(int i, int id, WatchWidget prev, WatchWidget cur, WatchWidgets.Kind k, RectangleF r, PanelData d, DateTime now, float t)
    {
        float u = 1 - t, e = 1 - u * u * u, dy = r.Height * 0.45f * _stackDir;
        var pk = WatchWidgets.Find(prev.Type);
        _p.PushRoundedClip(r, CardRadius);
        if (pk != null)
        {
            _p.PushOffset(0, -dy * e);
            _p.PushFade(1 - e, r);
            Widget(i, id, prev, pk, r, d, now);
            _p.PopFade();
            _p.PopScale();
        }
        _p.PushOffset(0, dy * (1 - e));
        _p.PushFade(e, r);
        Widget(i, id, cur, k, r, d, now);
        _p.PopFade();
        _p.PopScale();
        _p.PopRoundedClip();
    }

    public const double StackDotsFor = 1.6;              // s the dots show after a switch (the last 0.4 s fading)

    // just after a switch, while there is more than the clock: a dot each at the card's right edge, the shown one bright
    void StackDots(WatchWidget w, RectangleF r, double now)
    {
        if (!_stacks.TryGetValue(w, out var s) || s.CycleN < 2 || s.Prev == null || Motion.Still) return;
        double since = now - s.SwitchAt;
        if (since >= StackDotsFor) return;
        _ui.Animating = true;
        float a = (float)Math.Clamp((StackDotsFor - since) / 0.4, 0, 1);
        const float dot = 5, gap = 4;
        float h = s.CycleN * dot + (s.CycleN - 1) * gap, x = r.Right - 10 - dot, y = r.Y + (r.Height - h) / 2;
        uint on = Theme.Cyber ? CyberHud.Cyan : 0xE6FFFFFF, off = Theme.Cyber ? CyberHud.Faint : 0x4DFFFFFF;
        for (int i = 0; i < s.CycleN; i++)
            _p.Fill(new RectangleF(x, y + i * (dot + gap), dot, dot), Theme.WithAlpha(i == s.Index ? on : off, a), dot / 2);
    }

    // ---- the memory guard on the watch (Sys/MemoryGuard.cs): the memory widget's reading (WristCustom.cs Reading), its opened view's list
    // (WristDetail.cs, WristCyberDetail.cs) ----

    public double MemoryViewAt = double.NegativeInfinity;      // Clock seconds the opened memory view last drew (the app keeps its list coming)
    int _memSeen = int.MinValue;

    // every Update: low / ok, a new list - redrawn where a memory widget (or a stack showing it) or the system view is
    bool MemoryChanged(PanelData d)
    {
        var m = d.Memory;
        int v = m == null ? int.MinValue + 1 : m.Version;
        if (v == _memSeen) return false;
        _memSeen = v;
        return C.Face == "custom" && (HasWidget("ram") || DetailIs("system"));
    }

    // the system views' texts, made again only when their numbers change (the opened view draws at the headset's rate)
    Lang.Memo<float> _sdAvg, _sdPeak, _sdFree, _sdOf, _sdLeft, _sdLim, _sd95Cpu, _sdMacCpu, _sdTermCpu;
    Lang.Memo<(float, float)> _sd95Mem, _sd95Low, _sdCyNote, _sdTermMem, _sdTermLow;

    // the memory view's list (the memory opened; the guard's list read): null while the CPU's graph shows
    MemoryGuard.User[] MemoryTop(PanelData d)
    {
        if (_open?.Type != "ram") return null;
        MemoryViewAt = Clock.Now;
        return d.Memory?.Top is { Length: > 0 } top ? top : null;
    }

    // the retro styles' form of it: Task Manager's lines, name and size, under a heading - in 'area', a line each 'rowH'
    void MemoryList95(MemoryGuard.User[] top, RectangleF area, float rowH, uint color)
    {
        _ui.Text95(Lang.T("Using the most memory:"), new RectangleF(area.X, area.Y, area.Width, 13), color, true);
        for (int i = 0; i < top.Length; i++)
        {
            var row = new RectangleF(area.X, area.Y + (i + 1) * rowH + 2, area.Width, 13);
            if (row.Bottom > area.Bottom) break;
            _ui.Text95(top[i].Name, new RectangleF(row.X, row.Y, row.Width - 72, 13), color);
            _ui.Text95(top[i].Text, row, color, false, TextAlignment.Trailing);
        }
    }

    // --snapshot's hooks: what a stack shows (its pick at 'now', Clock seconds); a flip with the stick; its card's id; what is open
    internal string StackPickForTest(WatchWidget w, PanelData d, double now) => StackShown(w, d, now, out _, out _).Type;
    internal bool StackFlipForTest(WatchWidget w, int dir, double now) => StackFlip(w, dir, now);
    internal int WidForTest(WatchWidget w) => Wid(w);
    internal string OpenTypeForTest => _open?.Type;
    internal void SettleOpen() { _openStart = -10; _ui.ResetAnimations(); }      // (the opened view as OpenForTest leaves it: fully open)
}
