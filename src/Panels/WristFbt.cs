using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using Vortice.DirectWrite;
using T = Orbit.TerminalSkin;

namespace Orbit;

// The FBTcal widget ("fbtcal": Sys/FbtWatch.cs; Erik 10-29 "FBTcal support"): will FBTcal hold the trackers in its standing pose when
// VRChat calibrates? Ready; Holding (VRChat calibrating) or Test (FBTcal's own test) while it holds them; what is in the way - not
// running, its driver not loaded, no pose; VRChat calibrating with nothing held: Not held. 1x1: that word and a note; 2x1: the day's
// last calibration in the caption row, the note beside the word; 2x2: the pose (captured / SlimeVR's proportions), the feet, the day.
// A tap opens it: what it means in a sentence, the pose and its settings, the day's calibrations (FBTcal held the pose or not), a
// button that opens FBTcal's tab in the SteamVR dashboard (or starts FBTcal), the cards' switch. Modern (Cyber through the same
// helpers); the retro styles: a window of lines and a list box (XP, 7 and the Mac in their frames); the Terminal's `fbtcal status`.
// FBTcal 1.2+ takes commands (Erik 10-29 "a widget tud pózt rögzíteni?"): the opened view's buttons are its tab's - Capture (asks
// first: a second tap within 4 s; with SlimeVR connected the app sends its full reset with it, the tab's first step) and Test; while
// the capture counts down or the test runs, Cancel; a capture with problems: Save anyway / Discard. The widget shows the countdown
// ("7 s"), Still while it samples, Check with the problems.
// The texts are made when a report (only on a change) or the language changes: a frame at rest makes nothing.
public sealed partial class WristPanel
{
    public const string FbtKindIcon = "";       // Segoe's Ease of Access figure: the widget in the editor's palette
    static readonly string[] CapFbt = { "FBTcal", "FBT" };
    const int FbtRows95 = 6;
    const float FbtArmLen = 4;                     // s a first tap on Capture stays asking
    int _fbtSeen = int.MinValue;
    double _fbtArmAt = double.NegativeInfinity;

    // the app: FBTcal running - its tab in the SteamVR dashboard; else it starts it (true: done); null in the tools (counted: FbtOpens)
    public Func<bool> OnFbtOpen;
    public int FbtOpens { get; private set; }
    // the app: a command for FBTcal 1.2+ (capture, test, cancel, save, discard; true: sent); null in the tools (kept: LastFbtCommand)
    public Func<string, bool> OnFbtCommand;
    public string LastFbtCommand { get; private set; }
    // the app: SlimeVR is connected - a capture goes with its full reset (the capture's question says so)
    public bool FbtSlimeReset;

    bool FbtArmed => Clock.Now - _fbtArmAt <= FbtArmLen;

    // --snapshot's hooks: Capture asking (the layout check's state); nothing asked or sent yet (each style's run starts so)
    internal void FbtArmForTest() => _fbtArmAt = Clock.Now;
    internal void FbtTestReset() { LastFbtCommand = null; _fbtArmAt = double.NegativeInfinity; }

    sealed class FbtText
    {
        public FbtReport R;
        public int Lang = -1;
        public StatLevel Level;
        public bool Live, Faint, LastWarn;            // holding now (the accent); nothing to say (not installed, not looked yet); the last one without it
        public string Value, Unit, Value95, Status, Hint, Pose, PoseShort, Feet, FeetShort, Today, TodayShort, Last, LastTime, LastNote, Button, Button95,
            Head95, Head95W, TBig, TCap, TSecond, Old;
        public string[] Note = new string[2];
        public string[] RowTime = new string[FbtRows95], RowText = new string[FbtRows95], TLines = new string[4];
        public bool[] RowWarn = new bool[FbtRows95];
        public uint[] TInk = new uint[4];
        public int Rows;
    }
    readonly FbtText _ft = new();

    static string Cm(double v) => Math.Abs(v).ToString("0.#", CultureInfo.CurrentCulture);

    // the texts of this report (made again only for another report or language)
    FbtText FbtTexts(PanelData d)
    {
        var r = d.Fbt;
        var t = _ft;
        if (ReferenceEquals(r, t.R) && t.Lang == Lang.Version) return t;
        (t.R, t.Lang) = (r, Lang.Version);
        var st = r?.State ?? FbtState.Unknown;
        int held = r?.Held ?? 0;
        int count = r?.Countdown ?? -1, left = r?.TestLeft ?? -1;
        t.Live = st is FbtState.Calibrating or FbtState.Testing or FbtState.Capturing or FbtState.Sampling;
        t.Faint = st is FbtState.Unknown or FbtState.NotInstalled;
        t.Level = st switch
        {
            FbtState.NotHeld => StatLevel.Bad,
            FbtState.Off or FbtState.NoDriver or FbtState.NoPose or FbtState.CheckCapture => StatLevel.Warn,
            _ => StatLevel.Ok,
        };
        // the capture counting down: its seconds big ("7" "s")
        t.Value = st == FbtState.Ready ? Lang.C("fbtcal", "Ready") : st == FbtState.Capturing ? Math.Max(0, count).ToString(CultureInfo.CurrentCulture) : Lang.T(st switch
        {
            FbtState.Calibrating => "Holding", FbtState.Testing => "Test", FbtState.NotHeld => "Not held",
            FbtState.Off => "Off", FbtState.NoDriver => "No driver", FbtState.NoPose => "No pose",
            FbtState.Sampling => "Still", FbtState.CheckCapture => "Check", _ => "–",
        });
        t.Unit = st == FbtState.Capturing ? Lang.C("fbtcal", "s") : null;
        t.Value95 = t.Unit != null ? t.Value + " " + t.Unit : t.Value;
        bool slime = r?.Source == "slimevr";
        (t.Note[0], t.Note[1]) = st switch
        {
            FbtState.Ready => slime ? (Lang.T("SlimeVR's proportions"), Lang.T("SlimeVR")) : (Lang.T("Captured pose"), Lang.T("Captured")),
            FbtState.Testing when left > 0 => (Lang.F("{0} trackers held · {1} s", held, left), Lang.F("{0} s left", left)),
            FbtState.Calibrating or FbtState.Testing => (Lang.F("{0} trackers held", held), Lang.F("{0} held", held)),
            FbtState.NotHeld => (Lang.T("VRChat is calibrating"), Lang.T("Calibrating")),
            FbtState.Off => (Lang.T("Not running"), Lang.T("Not running")),
            FbtState.NoDriver => (Lang.T("Restart SteamVR"), Lang.T("Restart SteamVR")),
            FbtState.NoPose => (Lang.T("Capture a pose"), Lang.T("No capture")),
            FbtState.NotInstalled => (Lang.T("Not installed"), Lang.T("Not installed")),
            FbtState.Capturing => (Lang.T("Capture: stand straight"), Lang.T("Stand straight")),
            FbtState.Sampling => (Lang.T("Hold still 3 s"), Lang.T("Hold still")),
            FbtState.CheckCapture => (Lang.T("The capture has problems"), Lang.T("Problems")),
            _ => (Lang.T("Looking..."), Lang.T("Looking...")),
        };
        t.Status = st == FbtState.Capturing ? Lang.F("Capture in {0} s", Math.Max(0, count)) : Lang.T(st switch
        {
            FbtState.Ready => "Ready to calibrate", FbtState.Calibrating => "Holding the pose", FbtState.Testing => "Testing the pose",
            FbtState.NotHeld => "Not holding the pose", FbtState.Off => "Not running", FbtState.NoDriver => "Driver not loaded",
            FbtState.NoPose => "No standing pose", FbtState.NotInstalled => "Not installed",
            FbtState.Sampling => "Hold still", FbtState.CheckCapture => "The capture has a problem", _ => "Looking for FBTcal...",
        });
        t.Hint = st switch
        {
            FbtState.Ready => Lang.T("Lie or sit as you like, then calibrate in VRChat."),
            FbtState.Calibrating => Lang.F("{0} trackers stand in the pose while VRChat calibrates.", held),
            FbtState.Testing => Lang.F("FBTcal's test: {0} trackers in the standing pose.", held),
            FbtState.NotHeld => Lang.T("VRChat is calibrating without it - stand up, or check FBTcal."),
            FbtState.Off => Lang.T("Start it to calibrate lying or sitting."),
            FbtState.NoDriver => Lang.T("SteamVR has not loaded its driver - restart SteamVR."),
            FbtState.NoPose => Lang.T("Capture your standing pose on its panel first."),
            FbtState.NotInstalled => Lang.F("Calibrate lying or sitting: {0}", FbtWatch.Website),
            FbtState.Capturing => Lang.T("SlimeVR full reset, then stand up straight, legs straight, and look ahead."),
            FbtState.Sampling => Lang.T("FBTcal is taking your standing pose."),
            FbtState.CheckCapture => r.Problems ?? Lang.T("Save it anyway, or discard it."),
            _ => "",
        };
        // running, but older than 1.2: no buttons of its own here
        t.Old = r != null && r.Running && !r.Remote ? Lang.T("Update FBTcal to 1.2 for its buttons here.") : null;
        // the pose in use and its settings
        bool captured = r != null && r.Captured != DateTime.MinValue;
        t.PoseShort = r?.Source switch
        {
            "slimevr" => Lang.T("SlimeVR's proportions"),
            "capture" when captured => Lang.T("Captured pose"),
            "capture" => Lang.T("No captured pose"),
            _ => null,
        };
        t.Pose = r?.Source switch
        {
            "slimevr" => Lang.T("Pose from SlimeVR's proportions"),
            "capture" when captured => Lang.F("Captured pose · {0}", r.Captured.ToString("g", CultureInfo.CurrentCulture)),
            _ => t.PoseShort,
        };
        if (t.Pose != null && r.Found >= 0 && r.InPose > 0) t.Pose += " · " + Lang.F("{0}/{1} trackers seen", r.Found, r.InPose);
        var parts = new List<string>(3);
        if (r != null && double.IsFinite(r.Stance)) parts.Add(Lang.F("{0} cm apart", Cm(r.Stance)));
        if (r != null && double.IsFinite(r.Forward) && Math.Abs(r.Forward) >= 0.05) parts.Add(Lang.F(r.Forward > 0 ? "{0} cm forward" : "{0} cm back", Cm(r.Forward)));
        if (r != null && double.IsFinite(r.ToeOut) && Math.Abs(r.ToeOut) >= 0.05) parts.Add(Lang.F("toes out {0}°", Cm(r.ToeOut)));
        t.Feet = r?.Source == null ? null : parts.Count == 0 ? Lang.T("Feet: as captured") : Lang.F("Feet: {0}", string.Join(" · ", parts));
        t.FeetShort = r?.Source == null ? null : double.IsFinite(r.Stance) ? Lang.F("Feet {0} cm apart", Cm(r.Stance)) : Lang.T("Feet: as captured");
        // the day
        var today = r?.Today ?? Array.Empty<FbtCalibration>();
        int n = today.Length, with = r?.WithFbt ?? 0;
        t.TodayShort = n == 0 ? Lang.T("No calibrations today") : n == 1 ? Lang.T("1 calibration today") : Lang.F("{0} calibrations today", n);
        t.Today = n == 0 || with == n ? t.TodayShort : t.TodayShort + " · " + Lang.F("{0} with FBTcal", with);
        t.LastTime = n == 0 ? null : When(today[0].At);
        t.LastNote = n == 0 ? null : Lang.F("last {0}", t.LastTime);
        t.Last = n == 0 ? null : Lang.F("Last: {0}", t.LastTime) + " · " + Lang.T(today[0].Held ? "FBTcal held it" : "without FBTcal");
        t.LastWarn = n > 0 && !today[0].Held;
        t.Rows = Math.Min(FbtRows95, n);
        for (int i = 0; i < t.Rows; i++)
        {
            t.RowTime[i] = When(today[i].At);
            t.RowText[i] = today[i].Held ? Lang.F("FBTcal held {0} trackers", today[i].Trackers) : Lang.T("Without FBTcal");
            t.RowWarn[i] = !today[i].Held;
        }
        // the button: its tab in the SteamVR dashboard; not running, installed: start it
        bool run = r?.Running == true, start = !run && r?.Exe != null;
        t.Button = run ? Lang.T("Open FBTcal") : start ? Lang.T("Start FBTcal") : null;
        t.Button95 = run ? "&Open FBTcal" : start ? "&Start FBTcal" : null;
        t.Head95 = Lang.F("Status: {0}", t.Status);
        t.Head95W = Lang.F("Status: {0}", t.Value95);
        // the Terminal's `fbtcal status`, short lines (a 1x1's width: 6 cells; a 2x2's ~17). Its big word: the language's when it fits the
        // 6 cells (the Terminal's text goes through the table again: an English "READY" would come back as another word's translation)
        string up = t.Value.ToUpper(CultureInfo.CurrentCulture);
        t.TBig = t.Faint ? "--" : up.Length <= 6 ? up : st switch
        {
            FbtState.Calibrating => "HOLD", FbtState.NotHeld => "NOHOLD", FbtState.NoDriver => "NODRV", FbtState.NoPose => "NOPOSE",
            FbtState.Sampling => "STILL", FbtState.CheckCapture => "CHECK", _ => up[..6],
        };
        t.TCap = st == FbtState.Capturing ? "SEC" : held > 0 ? held.ToString(CultureInfo.InvariantCulture) + " TRK" : "FBTCAL";
        t.TLines[0] = t.Value;
        t.TInk[0] = t.Level == StatLevel.Ok ? (t.Faint ? T.DIM : T.INK) : T.HOT;
        t.TLines[1] = t.Note[1];
        t.TInk[1] = T.MID;
        t.TLines[2] = r?.Source == null ? "" : double.IsFinite(r.Stance) ? Lang.F("Feet {0} cm", Cm(r.Stance)) : "";
        t.TInk[2] = T.DIM;
        t.TLines[3] = n == 0 ? Lang.T("None today") : Lang.F("{0} today", n);
        t.TInk[3] = t.LastWarn ? T.HOT : T.DIM;
        t.TSecond = st == FbtState.Ready ? t.LastNote ?? t.TLines[3] : t.Note[1];
        return t;
    }

    // every Update: a new report (only on a change) - the watch draws again when an FBTcal widget or its opened view is there
    bool FbtChanged(PanelData d)
    {
        int s = d.Fbt?.Seq ?? -1;
        if (_fbtArmAt > 0 && !FbtArmed)
        {
            _fbtArmAt = double.NegativeInfinity;          // Capture's question over: its button says Capture again
            return DetailIs("fbtcal");
        }
        if (s == _fbtSeen) return false;
        _fbtSeen = s;
        return C.Face == "custom" && (HasWidget(FbtWatch.Kind) || DetailIs("fbtcal"));
    }

    // its cards' switch (the opened view's): on unless switched off (FbtConfig.Alerts)
    bool FbtAlertsOn => FbtWatch.AlertsOn(_cfg.Data);

    void SetFbtAlerts(bool on)
    {
        (_cfg.Data.Fbt ??= new FbtConfig()).Alerts = on;
        _cfg.MarkDirty();
        _dirty = true;
    }

    void FbtOpen()
    {
        FbtOpens++;
        OnFbtOpen?.Invoke();
        _dirty = true;
    }

    // a button of FBTcal's own (its tab's): Capture asks first - the second tap within FbtArmLen sends it
    void FbtCommand(string command)
    {
        _dirty = true;
        if (command == "capture" && !FbtArmed) { _fbtArmAt = Clock.Now; return; }
        _fbtArmAt = double.NegativeInfinity;
        LastFbtCommand = command;
        OnFbtCommand?.Invoke(command);
    }

    // the buttons FBTcal's state has now (its own, 1.2+): (command, label, retro label, icon) - none while it samples or holds the pose for
    // VRChat. The tab's: Capture and Test when ready; Cancel while the capture counts down or the test runs; a capture with problems: Save
    // anyway / Discard.
    sealed record FbtButton(string Cmd, string Id, string Id95, string Label, string Label95, string Icon);
    static readonly FbtButton[] FbtReadyButtons =
        {
            new("capture", "wdfcap", "wdf95cap", "Capture pose", "&Capture", "\uE722"), new("test", "wdftest", "wdf95test", "Test", "&Test", "\uE768"),
        },
        FbtCancelButton = { new("cancel", "wdfcan", "wdf95can", "Cancel", "&Cancel", "\uE711") },
        FbtPendingButtons = { new("save", "wdfsave", "wdf95save", "Save anyway", "&Save", "\uE74E"), new("discard", "wdfdis", "wdf95dis", "Discard", "&Discard", "\uE74D") },
        FbtNoButtons = Array.Empty<FbtButton>();

    static FbtButton[] FbtButtons(FbtReport r) =>
        r is not { Remote: true, Running: true } ? FbtNoButtons
        : r.State switch
        {
            FbtState.Capturing => FbtCancelButton,
            FbtState.Testing when r.TestLeft > 0 => FbtCancelButton,
            FbtState.CheckCapture => FbtPendingButtons,
            FbtState.Ready or FbtState.NoPose or FbtState.NoDriver => FbtReadyButtons,
            _ => FbtNoButtons,
        };

    // Capture's question in place of the hint (with SlimeVR there: its full reset goes with it)
    string FbtAsk => Lang.T(FbtSlimeReset ? "Tap again: SlimeVR full reset, then the capture in 10 s. Stand up straight, look ahead."
        : "Tap again: the capture in 10 s. Stand up straight, look ahead.");
    string FbtAsk95 => Lang.T(FbtSlimeReset ? "Click again: SlimeVR full reset, the capture in 10 s." : "Click again: the capture in 10 s.");

    // the hint now: Capture's question while it asks; ready with an older FBTcal, that it has no buttons here; else what the state means
    string FbtHint(FbtText t, bool retro) =>
        FbtArmed ? (retro ? FbtAsk95 : FbtAsk) : t.R?.State == FbtState.Ready && t.Old != null ? t.Old : t.Hint;

    // --snapshot's hooks: what the widget writes as its value; the opened view's first row
    public string FbtShown(PanelData d) => FbtTexts(d).Value;
    public string FbtRowsShown(PanelData d)
    {
        var t = FbtTexts(d);
        return t.Rows == 0 ? t.Today : t.RowTime[0] + " " + t.RowText[0];
    }

    // the word's colour: holding = the accent; a level's colour; nothing to say: faint
    uint FbtInk(FbtText t) =>
        t.Faint ? (Theme.Cyber ? CyberHud.Faint : Bento.Faint)
        : t.Live ? (Theme.Cyber ? CyC : Bento.Ok)
        : Theme.Cyber ? (t.Level == StatLevel.Ok ? CyW : t.Level == StatLevel.Warn ? CyY : CyR) : Bento.Level(t.Level, Bento.Text);

    // the warning's colour (on a coloured card the text colour: Bento.Level); a grey line on a card, lifted where it would not read
    uint FbtWarnInk => Theme.Cyber ? CyR : Readable(Bento.Level(StatLevel.Warn, Bento.Text), 0, true);
    uint FbtGrey => Theme.Cyber ? Sub : ReadableSub();

    // ================= Modern (and Cyber, through the same helpers) =================

    void FbtOrbit(RectangleF r, WatchWidget w, PanelData d, int id)
    {
        var t = FbtTexts(d);
        uint vc = FbtInk(t), text = Theme.Cyber ? CyW : Bento.Text;
        float pad = PadX(r), x = r.X + pad, iw = r.Width - 2 * pad;
        if (w.W == 1 && w.H == 1)
        {
            Caption(r, iw, CapFbt, t.Level);
            ValueUnit(x, r.Y + SBase, iw, t.Value, t.Unit, Hero, 20, vc);
            Note(x, r.Y + NoteBase, iw, t.Note);
            return;
        }
        // the day's last calibration at the caption row's right ("last 9:05 PM"; no room: the time alone)
        CaptionRow(r, t.LastNote, CapFbt, t.Level, t.LastTime);
        float vw = ValueUnit(x, r.Y + MBase, iw * 0.62f, t.Value, t.Unit, _big ? 52 : 40, 24, vc);
        if (w.H < 2)
        {
            // what it means beside the word, on its baseline (its short form; no room for that either: nothing)
            float nx = x + vw + 12, nw = r.Right - pad - nx;
            string note = nw >= _p.MeasureWidth(t.Note[0], SmallText, FontWeight.SemiBold) ? t.Note[0]
                : nw >= _p.MeasureWidth(t.Note[1], SmallText, FontWeight.SemiBold) ? t.Note[1] : null;
            if (note != null) TextAt(note, nx, r.Y + MBase, nw + 2, FbtGrey, SmallText, FontWeight.SemiBold);
            return;
        }
        // tall: ready - the pose and the feet; else what is going on and the pose; the day under them (amber: the last one without FBTcal)
        float step = _big ? 26 : 22, y = r.Y + MBase + (_big ? 32 : 28);
        bool ready = t.R?.State == FbtState.Ready;
        string first = _p.MeasureWidth(t.Note[0], SmallText, FontWeight.SemiBold) <= iw ? t.Note[0] : t.Note[1];      // (its short form when it is long)
        Line(ready ? t.PoseShort : first, ready ? text : t.Faint ? FbtGrey : FbtInk(t), FontWeight.SemiBold);
        Line(ready ? t.FeetShort : t.PoseShort, FbtGrey, FontWeight.Normal);
        Line(t.TodayShort, t.LastWarn ? FbtWarnInk : FbtGrey, FontWeight.Normal);

        void Line(string s, uint c, FontWeight wt)
        {
            if (string.IsNullOrEmpty(s) || y > r.Bottom - 12) return;
            TextAt(PhotoCut(s, iw, SmallText, wt), x, y, iw + 2, c, SmallText, wt);
            y += step;
        }
    }

    // E: the opened card. Its heading is DrawDetail's. Left: the word big, what it means (Capture's question while it asks); right: the
    // day's calibrations (one without FBTcal in the warning colour), the cards' switch at the top; under both the pose and the feet across
    // the card; along the bottom FBTcal's own buttons (1.2+) and the one that opens its tab (or starts it) at the right
    void FbtDetail(RectangleF c, PanelData d)
    {
        var t = FbtTexts(d);
        bool cy = Theme.Cyber, asking = FbtArmed;
        uint text = cy ? CyW : Bento.Text;
        float lw = MathF.Floor(c.Width * 0.46f), rx = c.X + lw + 22, rw = c.Right - rx;
        ValueUnit(c.X, c.Y + 46, lw, t.Value, t.Unit, 58, 30, FbtInk(t));
        TextAt(PhotoCut(t.Status, lw, 20), c.X, c.Y + 76, lw + 2, t.Level == StatLevel.Ok && !t.Live ? text : FbtInk(t), 20, FontWeight.SemiBold);
        // what it means (three lines at most)
        string hint = FbtHint(t, false);
        if (!string.IsNullOrEmpty(hint))
            _p.Text(hint, new RectangleF(c.X, c.Y + 88, lw, 70), asking ? (cy ? CyY : Bento.Cur.AccentText) : Sub, SmallText, FontWeight.Normal,
                TextAlignment.Leading, ParagraphAlignment.Near, null, true);
        // the pose in use and its feet, across the card
        float py = c.Y + 196;
        if (t.Pose != null) { TextAt(PhotoCut(t.Pose, c.Width, SmallText), c.X, py, c.Width + 2, text, SmallText, FontWeight.SemiBold); py += 24; }
        if (t.Feet != null) TextAt(PhotoCut(t.Feet, c.Width, SmallText, FontWeight.Normal), c.X, py, c.Width + 2, Sub, SmallText, FontWeight.Normal);
        // FBTcal's own buttons from the left (Capture asking: filled, "Tap again"); its tab's at the right (alone: at the left)
        float bx = c.X, by = c.Bottom - 46;
        var buttons = FbtButtons(t.R);
        foreach (var b in buttons)
        {
            bool ask = asking && b.Cmd == "capture";
            string label = ask ? "Tap again" : b.Label;
            float bw = _p.MeasureWidth(Lang.T(label), 18, FontWeight.SemiBold) + 76;
            if (Press(b.Id, new RectangleF(bx, by, bw, 44), b.Icon, label, ask, true, 18)) FbtCommand(b.Cmd);
            bx += bw + 10;
        }
        if (t.Button != null)
        {
            float bw = _p.MeasureWidth(t.Button, 18, FontWeight.SemiBold) + 76, ox = buttons.Length > 0 ? MathF.Max(bx, c.Right - bw) : c.X;
            if (Press("wdfbo", new RectangleF(ox, by, MathF.Min(bw, c.Right - ox), 44), t.R?.Running == true ? "\uE8A7" : "\uE768", t.Button, false, true, 18))
                FbtOpen();
        }
        // the day: its calibrations; the cards' switch at the top right
        bool on = FbtAlertsOn;
        const float aw = 124;
        if (Press("wdfal", new RectangleF(c.Right - aw, c.Y - 4, aw, 36), "", "Alerts", on, true, 18)) SetFbtAlerts(!on);
        CapText(Upper("Today"), rx, c.Y + 18, rw - aw - 8, Sub);
        TextAt(PhotoCut(t.Today, rw, SmallText), rx, c.Y + 54, rw + 2, text, SmallText, FontWeight.SemiBold);
        float ty = c.Y + 82, tw = 0;
        for (int i = 0; i < t.Rows; i++) tw = MathF.Max(tw, _p.MeasureWidth(t.RowTime[i], SmallText, FontWeight.SemiBold));
        tw += 10;
        for (int i = 0; i < t.Rows && ty <= c.Y + 162; i++, ty += 26)
        {
            TextAt(t.RowTime[i], rx, ty, tw, Sub, SmallText, FontWeight.SemiBold);
            TextAt(PhotoCut(t.RowText[i], rw - tw, SmallText, FontWeight.Normal), rx + tw, ty, rw - tw + 2, t.RowWarn[i] ? FbtWarnInk : text, SmallText,
                FontWeight.Normal);
        }
    }

    // ================= the retro styles: a window of lines (95; XP, 7 and the Mac in their skins) =================

    // c: the window's inside. light: 7's glass (white words)
    void Fbt95(RectangleF c, PanelData d, WatchWidget w, bool light = false)
    {
        var t = FbtTexts(d);
        uint ink = light ? 0xFFFFFFFF : Blk95, grey = light ? 0xFFD6E4F5 : Gry95;
        uint warm = t.Level switch
        {
            StatLevel.Bad => light ? 0xFFFFA48F : 0xFF800000,
            StatLevel.Warn => light ? 0xFFFFD866 : 0xFF806000,
            _ => t.Live ? (light ? 0xFFA8DCFF : 0xFF000080) : t.Faint ? grey : ink,
        };
        if (w.W == 1 && w.H == 1 || c.Width < 70)
        {
            float vy = MathF.Floor(c.Y + (c.Height - 28) / 2);
            Big(t.Value95, c.X, c.Width, warm);
            _ui.Text95(PhotoCut(t.Note[1], c.Width - 2, Ui.F95, FontWeight.Normal, null, 1), new RectangleF(c.X, vy + 15, c.Width, 13), grey, false, TextAlignment.Center);
            return;
        }
        if (c.Height < 56)
        {
            // one row: the word and its note; the last calibration beside them
            float hw = MathF.Floor(c.Width / 2), vy = MathF.Floor(c.Y + (c.Height - 28) / 2);
            Big(t.Value95, c.X, hw, warm);
            _ui.Text95(PhotoCut(t.Note[1], hw - 2, Ui.F95, FontWeight.Normal, null, 1), new RectangleF(c.X, vy + 15, hw, 13), grey, false, TextAlignment.Center);
            Big(t.LastTime ?? "–", c.X + hw, c.Width - hw, t.LastWarn ? (light ? 0xFFFFA48F : 0xFF800000) : ink);
            _ui.Text95("Last", new RectangleF(c.X + hw, vy + 15, c.Width - hw, 13), grey, false, TextAlignment.Center);
            return;
        }
        // the state, what it means, the pose, the feet, the day
        float y = c.Y + 2;
        Line95(t.Head95W, warm, true);
        if (t.R?.State != FbtState.Ready) Line95(t.Note[0], grey);
        Line95(t.PoseShort, ink);
        Line95(t.FeetShort, ink);
        Line95(t.TodayShort, t.LastWarn ? (light ? 0xFFFFA48F : 0xFF800000) : grey);

        void Line95(string s, uint col, bool bold = false)
        {
            if (string.IsNullOrEmpty(s) || y + 13 > c.Bottom) return;
            _ui.Text95(PhotoCut(s, c.Width - 8, Ui.F95, bold ? FontWeight.Bold : FontWeight.Normal, null, 1), new RectangleF(c.X + 4, y, c.Width - 8, 13), col, bold);
            y += 14;
        }

        // a word big and bold over its note, in the middle of its column (13 px; one that does not fit there: the small bold one)
        void Big(string s, float x, float cw, uint col)
        {
            float vy = MathF.Floor(c.Y + (c.Height - 28) / 2), size = _ui.Width95(s, true, 13) <= cw - 2 ? 13 : Ui.F95;
            _ui.Text95(PhotoCut(s, cw - 2, size, FontWeight.Bold, null, 1), new RectangleF(x, vy + (13 - size) / 2, cw, 15), col, true, TextAlignment.Center, size: size);
        }
    }

    // Opened, in the window the style draws around it (title, X, OK): the state and what it means, the pose and the feet at the top; the
    // day's count and the button over a list box of its calibrations; the cards' switch on the status line beside OK
    void Fbt95Detail(RectangleF c, PanelData d)
    {
        var t = FbtTexts(d);
        bool on = FbtAlertsOn, was = on;
        _ui.Check95("wdf95al", c.X, c.Bottom + 13, "&Alerts", ref on);
        if (on != was) SetFbtAlerts(on);
        uint warm = t.Level switch { StatLevel.Bad => 0xFF800000, StatLevel.Warn => 0xFF806000, _ => t.Live ? 0xFF000080 : Blk95 };
        float y = c.Y + 1;
        Line(t.Head95, warm, true);
        Line(FbtHint(t, true), FbtArmed ? 0xFF000080 : Blk95);
        Line(t.Pose, Blk95);
        Line(t.Feet, Blk95);
        // FBTcal's own buttons from the left, the one for its tab at the right, over the list box
        var buttons = FbtButtons(t.R);
        if (buttons.Length > 0 || t.Button95 != null)
        {
            float bx = c.X;
            bool asking = FbtArmed;
            foreach (var fb in buttons)
            {
                bool ask = asking && fb.Cmd == "capture";
                string label = ask ? "Click &again" : fb.Label95;
                float bw = MathF.Max(70, _ui.LabelWidth95(label) + 16);
                if (_ui.Button95(fb.Id95, new RectangleF(bx, y + 4, bw, 23), label, true, false, ask)) FbtCommand(fb.Cmd);
                bx += bw + 6;
            }
            if (t.Button95 != null)
            {
                float bw = MathF.Max(90, _ui.LabelWidth95(t.Button95) + 20);
                if (_ui.Button95("wdf95op", new RectangleF(MathF.Max(bx, c.Right - bw), y + 4, bw, 23), t.Button95)) FbtOpen();
            }
            y += 27;
        }
        // the list box: the day's calibrations, newest first (the time, FBTcal held it or not); none: what the day is
        var box = new RectangleF(c.X, y + 4, c.Width, c.Bottom - (y + 4));
        if (box.Height < 20) return;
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
            float ry = b.Y + 1 + i * 14;
            uint ink = t.RowWarn[i] ? 0xFF800000 : Blk95;
            _ui.Text95(t.RowTime[i], new RectangleF(b.X + 2, ry, tw, 13), ink);
            _ui.Text95(PhotoCut(t.RowText[i], b.Width - tw - 4, Ui.F95, FontWeight.Normal, null, 1), new RectangleF(b.X + 2 + tw, ry, b.Width - tw - 4, 13), ink);
        }

        void Line(string s, uint col, bool bold = false)
        {
            if (string.IsNullOrEmpty(s)) return;
            _ui.Text95(PhotoCut(s, c.Width - 4, Ui.F95, bold ? FontWeight.Bold : FontWeight.Normal, null, 1), new RectangleF(c.X + 2, y, c.Width - 4, 13), col, bold);
            y += 15;
        }
    }

    // ================= the Terminal: `fbtcal status` =================

    void TFbt(RectangleF c, PanelData d, WatchWidget w)
    {
        var t = FbtTexts(d);
        uint ink = t.Level == StatLevel.Ok ? (t.Faint ? T.DIM : T.INK) : T.HOT;
        if (w.W == 1 && w.H == 1 || c.Width < 70) { TValue(c, t.TBig, t.TCap, ink); return; }
        float x = c.X + 2, y = c.Y + 2, cw = c.Width - 4;
        if (c.Height < 56)
        {
            // the state; ready: the day's last calibration under it, else what it means
            float cy = MathF.Floor(c.Y + (c.Height - 18) / 2);
            TCaps(PhotoCut(t.TLines[0], cw, Ui.F95, FontWeight.Normal, null, 2), x, cy, t.TInk[0]);
            TCaps(PhotoCut(t.TSecond, cw, Ui.F95, FontWeight.Normal, null, 2), x, cy + 11, t.R?.State == FbtState.Ready ? t.TInk[3] : T.MID);
            return;
        }
        // as `fbtcal status` prints it: the state, the pose, the feet, the day
        TCaps("$ FBTCAL STATUS", x, y, T.DIM);
        float ly = y + 11;
        for (int i = 0; i < 4 && ly + 7 <= c.Bottom; i++)
        {
            if (t.TLines[i].Length == 0) continue;
            TCaps(PhotoCut(t.TLines[i], cw, Ui.F95, FontWeight.Normal, null, 2), x, ly, t.TInk[i]);
            ly += 11;
        }
    }
}
