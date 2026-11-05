using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using Vortice.DirectWrite;

namespace Orbit;

// The SlimeVR widget ("slimevr"; the data: Sys/SlimeVrLink.cs - the SlimeVR server's own API, read only; Erik 10-24: "slimevr widget is
// lehetne"): the full-body trackers. A 1x1 is the emptiest tracker's battery big and how many are connected; a 2x1 every tracker's
// battery as a small bar, where it is worn under it; a 2x2 the list - where, the battery, its line (the 4 x 3 page's the same, bigger).
// A tap opens all of it: each tracker's place (or its own name), battery, signal and status, and SlimeVR's three resets - Yaw, Full and
// Mounting - each asking first (a first tap: "Reset?", 4 s; the second sends it - the photo view's Delete, WristGallery.cs), then the
// server's countdown on its button ("3 s", "Done"). SlimeVR not there: "SlimeVR not running".
// Modern: Bento cards in the Batteries widget's colours (Ok, amber 30 %, red 15 %). Cyber: the SLIMEVR tag, the condensed bold, segments.
// The retro styles that draw the shared windows (95, XP, 7, the Mac): a little window with LED bars in the style's colours, the list as
// Power Meter's rows; opened, a details list (tracker, battery, signal, status) and three push buttons, what is asked or counted on the
// status line beside OK. The Terminal: `slimevr status` (WristSlimeVr.Term.cs). Nothing allocated a frame at rest: the texts are made
// when the snapshot or the language changes, cut texts kept.
// Lying down (Erik 10-24: lying twists his hip and legs in SlimeVR; PanelData.SlimeLying - the head has lain ~3 s with SlimeVR connected,
// OrbitApp.SlimeVr.cs): the card puts the Yaw reset first and highlighted - a strip the width of the card, "Lying down? Yaw reset" (a 1x1:
// the line under its value), a retro window's default button, the Terminal's lit key - and the opened view lights its Yaw reset with the
// hint over the buttons (the retro styles: the default button, the hint on the status line; the Terminal: the prompt). A tap on it is the
// Yaw reset's: the first asks ("Reset?"), the second sends it.
// More (Erik 10-24; WristSlimeBody.cs): the opened view's Body side (the live figure, the legs' twist, a reset of just some trackers),
// the mounting guide, the last reset seen ("Yaw reset 12 min ago": the header, Cyber's head, the retro status line, the Terminal's
// prompt) and each tracker's battery time left ("~2 h left" after its signal; Sys/SlimeBattery.cs). The Drift side (Erik 10-25;
// WristSlimeDrift.cs): how far and how fast each tracker has drifted since the last reset, the worst highlighted.
public sealed partial class WristPanel
{
    public const string SlimeKindIcon = "\uE805";           // Segoe's walking figure: the widget in the editor's palette

    // the app: send this reset (0 yaw, 1 full, 2 mounting; true: it went out); null in the tools: a second tap is only noted (LastSlimeReset)
    public Func<int, bool> OnSlimeReset;
    public int LastSlimeReset { get; private set; } = -1;

    // ================= the texts =================

    sealed class SvRow
    {
        public string Name = "", NameUp = "", Short = "", Pct = "", Value = "", Signal = "", Rssi = "", Ping = "", SigLine = "", Status = "";
        public string Left = "", LeftShort = "";  // its battery's time left ("~2 h left", "~2h"; "": nothing to say)
        public string SigLeft = "";              // the signal and the time left, no ping: where the whole line does not fit
        public int Battery;                      // % (-1: not told)
        public float Frac, SigFrac;              // 0..1 (-1: not told)
        public StatLevel Lv, SigLv, StLv;        // the battery's, the signal's, the status' level
        public bool On, Charging;                // On: connected (not disconnected, timed out or asleep)
        // the Drift side (WristSlimeDrift.cs): Stay Aligned's correction ("12°", "3.4°"; "–" none sent), its speed ("4°/10 min";
        // "measuring" its first 2 minutes; "" none sent), the Terminal's forms (its font has no degree sign: "12", "4/10M"), the bar (0..1
        // of 30°), how far (degrees), the level (amber from 10° or 5°/10 min, red from 20° or 10°/10 min)
        public string Drift = "", DriftRate = "", DriftT = "", RateT = "";
        public float DriftFrac, DriftAbs;
        public StatLevel DLv;
        public bool HasDrift;
    }

    readonly List<SvRow> _svRows = new(), _svPool = new();
    SlimeVrLink.Snapshot _svOf;
    bool _svMade;
    int _svLang = -1, _svLook = -1, _svLow = -1; // _svLow: the emptiest connected tracker with a battery (-1: none)
    CultureInfo _svCulture;
    // "5/6"; "5 of 6 connected"; what to say instead of a list (null: the list) and its hint; Cyber's note and head
    string _svCount = "–", _svOfN = "", _svMsg, _svHint, _svHintShort, _svCy = "", _svCyHead = "";
    // a retro status line's forms of it, longest first ("6 of 6 connected", "6/6 connected", "6/6": beside Body and Drift it is narrow)
    string[] _svOfN95 = Array.Empty<string>();
    // a 1x1's note: why nothing / "connected" / the count's forms ("6/6 connected", "6/6 up", "6/6")
    readonly string[] _svNote = new string[2], _svOnNote = new string[2], _svCountNote = new string[3];
    readonly Dictionary<(string, float, float, FontWeight, string), string> _svFits = new();
    static readonly string[] CapSlime = { "SlimeVR" };

    // a tracker's name: its own (SlimeVR's custom name), else where it is worn, else the server's name for it, else "Tracker 3" - the rows
    // and the alerts' cards (Sys/SlimeAlerts.cs)
    public static string SlimeName(SlimeVrLink.Tracker t) => t.CustomName.Length > 0 ? t.CustomName : t.Part != SlimeVrLink.Part.None ? Lang.T(PartName(t.Part))
        : t.DisplayName.Length > 0 ? t.DisplayName : Lang.F("Tracker {0}", t.Num);

    // SlimeVR's names for where a tracker is worn (its GUI's English), and the two letters a 2x1's bar has room for
    static string PartName(SlimeVrLink.Part p) => p switch
    {
        SlimeVrLink.Part.Head => "Head", SlimeVrLink.Part.Neck => "Neck", SlimeVrLink.Part.UpperChest => "Upper chest", SlimeVrLink.Part.Chest => "Chest",
        SlimeVrLink.Part.LowerChest => "Lower chest", SlimeVrLink.Part.Waist => "Waist", SlimeVrLink.Part.UpperWaist => "Upper waist",
        SlimeVrLink.Part.LowerWaist => "Lower waist", SlimeVrLink.Part.Hip => "Hip", SlimeVrLink.Part.LeftHip => "Left hip", SlimeVrLink.Part.RightHip => "Right hip",
        SlimeVrLink.Part.LeftThigh => "Left thigh", SlimeVrLink.Part.RightThigh => "Right thigh", SlimeVrLink.Part.LeftAnkle => "Left ankle",
        SlimeVrLink.Part.RightAnkle => "Right ankle", SlimeVrLink.Part.LeftFoot => "Left foot", SlimeVrLink.Part.RightFoot => "Right foot",
        SlimeVrLink.Part.LeftShoulder => "Left shoulder", SlimeVrLink.Part.RightShoulder => "Right shoulder", SlimeVrLink.Part.LeftUpperArm => "Left upper arm",
        SlimeVrLink.Part.RightUpperArm => "Right upper arm", SlimeVrLink.Part.LeftLowerArm => "Left lower arm", SlimeVrLink.Part.RightLowerArm => "Right lower arm",
        SlimeVrLink.Part.LeftHand => "Left hand", SlimeVrLink.Part.RightHand => "Right hand", SlimeVrLink.Part.Finger => "Finger", SlimeVrLink.Part.Toe => "Toe",
        _ => "Unassigned",
    };

    static string PartShort(SlimeVrLink.Part p) => p switch
    {
        SlimeVrLink.Part.Head => "HD", SlimeVrLink.Part.Neck => "NK", SlimeVrLink.Part.UpperChest => "UC", SlimeVrLink.Part.Chest => "CH",
        SlimeVrLink.Part.LowerChest => "LC", SlimeVrLink.Part.Waist => "WA", SlimeVrLink.Part.UpperWaist => "UW", SlimeVrLink.Part.LowerWaist => "LW",
        SlimeVrLink.Part.Hip => "HP", SlimeVrLink.Part.LeftHip => "LH", SlimeVrLink.Part.RightHip => "RH", SlimeVrLink.Part.LeftThigh => "LT",
        SlimeVrLink.Part.RightThigh => "RT", SlimeVrLink.Part.LeftAnkle => "LA", SlimeVrLink.Part.RightAnkle => "RA", SlimeVrLink.Part.LeftFoot => "LF",
        SlimeVrLink.Part.RightFoot => "RF", SlimeVrLink.Part.LeftShoulder => "LS", SlimeVrLink.Part.RightShoulder => "RS", SlimeVrLink.Part.LeftUpperArm => "LU",
        SlimeVrLink.Part.RightUpperArm => "RU", SlimeVrLink.Part.LeftLowerArm => "LL", SlimeVrLink.Part.RightLowerArm => "RL", SlimeVrLink.Part.LeftHand => "LN",
        SlimeVrLink.Part.RightHand => "RN", SlimeVrLink.Part.Finger => "FI", SlimeVrLink.Part.Toe => "TO",
        _ => "?",
    };

    static string StatusName(int s) => s switch
    {
        SlimeVrLink.Ok => "OK", SlimeVrLink.Disconnected => "Disconnected", SlimeVrLink.Busy => "Busy", SlimeVrLink.Error => "Error",
        SlimeVrLink.Occluded => "Occluded", SlimeVrLink.TimedOut => "Timed out", SlimeVrLink.Sleeping => "Sleeping", _ => "No status",
    };

    // a text cut to w, kept until the snapshot changes (Ellipsize makes a new string each time it cuts)
    string SvCut(string s, float w, float size, FontWeight wt, string family = null)
    {
        if (string.IsNullOrEmpty(s)) return s;
        var key = (s, w, size, wt, family);
        if (_svFits.TryGetValue(key, out var done)) return done;
        if (_svFits.Count > 512) _svFits.Clear();
        return _svFits[key] = Ellipsize(s, w, size, wt, family);
    }

    // the same in the 95 font (the retro styles)
    string SvFit95(string s, float w, bool bold = false, float size = Ui.F95)
    {
        if (string.IsNullOrEmpty(s)) return s;
        var key = (s, w, size, bold ? FontWeight.Bold : FontWeight.Normal, "95");
        if (_svFits.TryGetValue(key, out var done)) return done;
        if (_svFits.Count > 512) _svFits.Clear();
        return _svFits[key] = Fit(s, w, size, bold);
    }

    // the rows and their words, made again only when the snapshot, the language, the culture or the look (the cut texts are cut in its
    // font) changed
    void SvNow(PanelData d)
    {
        var s = d.SlimeVr;
        var culture = CultureInfo.CurrentCulture;
        if (_svMade && ReferenceEquals(s, _svOf) && _svLang == Lang.Version && ReferenceEquals(culture, _svCulture) && _svLook == Theme.Version) return;
        (_svMade, _svOf, _svLang, _svCulture, _svLook) = (true, s, Lang.Version, culture, Theme.Version);
        _svFits.Clear();
        foreach (var r in _svRows) _svPool.Add(r);
        _svRows.Clear();
        _svLow = -1;
        var st = s?.State ?? SlimeVrLink.State.NotRunning;
        bool listed = s != null && st != SlimeVrLink.State.NotRunning && s.Dialect != SolarXr.Dialect.Unknown && s.Trackers.Count > 0;
        if (listed)
            foreach (var t in s.Trackers)
            {
                var r = _svPool.Count > 0 ? _svPool[^1] : new SvRow();
                if (_svPool.Count > 0) _svPool.RemoveAt(_svPool.Count - 1);
                r.Name = SlimeName(t);
                r.NameUp = r.Name.ToUpper(culture);
                r.Short = t.Part != SlimeVrLink.Part.None ? Lang.C("slimevr", PartShort(t.Part)) : r.NameUp.Length > 2 ? r.NameUp[..2] : r.NameUp;
                (r.On, r.Charging, r.Battery) = (t.Connected, t.Charging, t.Battery);
                r.Pct = t.Battery >= 0 ? Pct(t.Battery) : "–";
                r.Frac = t.Battery >= 0 ? t.Battery / 100f : -1;
                r.Lv = t.Battery >= 0 ? BatteryLevel(t.Battery) : StatLevel.Ok;
                r.Value = r.On ? r.Pct : Lang.T("off");
                r.Rssi = t.Rssi != int.MinValue ? t.Rssi.ToString(CultureInfo.InvariantCulture) : "-";
                r.Signal = t.Rssi != int.MinValue ? r.Rssi + " dBm" : "–";
                r.SigFrac = t.Rssi != int.MinValue ? Math.Clamp((t.Rssi + 95) / 55f, 0, 1) : -1;
                r.SigLv = r.SigFrac < 0 || r.SigFrac > 0.4f ? StatLevel.Ok : r.SigFrac > 0.2f ? StatLevel.Warn : StatLevel.Bad;
                r.Ping = t.Ping >= 0 ? Lang.F("{0} ms", t.Ping) : "";
                r.SigLine = r.Ping.Length > 0 ? r.Signal + " · " + r.Ping : r.Signal;
                (r.Left, r.LeftShort) = t.Connected && t.LeftMin > 0 ? SvLeftText(t.LeftMin) : ("", "");
                r.SigLeft = r.Left.Length > 0 ? r.Signal + " · " + r.Left : r.SigLine;
                if (r.Left.Length > 0) r.SigLine += " · " + r.Left;
                r.Status = Lang.C("slimevr", StatusName(t.Status));
                r.StLv = t.Status is SlimeVrLink.Ok or SlimeVrLink.Sleeping ? StatLevel.Ok : t.Status is SlimeVrLink.Busy or SlimeVrLink.Occluded ? StatLevel.Warn : StatLevel.Bad;
                SvDriftTexts(r, t, culture);
                _svRows.Add(r);
            }
        for (int i = 0; i < _svRows.Count; i++)
            if (_svRows[i].On && _svRows[i].Battery >= 0 && (_svLow < 0 || _svRows[i].Battery < _svRows[_svLow].Battery)) _svLow = i;
        SvWorstNow(listed ? s : null);
        int n = _svRows.Count, on = listed ? s.Connected : 0;
        (_svMsg, _svHint, _svHintShort, _svNote[0], _svNote[1]) =
            !listed && (s == null || st == SlimeVrLink.State.NotRunning) ? ("SlimeVR not running", "Start SlimeVR to see your trackers", "Start SlimeVR", "not running", "off")
            : !listed && (st != SlimeVrLink.State.Ok || s.Dialect == SolarXr.Dialect.Unknown) ? ("Looking for SlimeVR", "", "", "looking", "…")
            : !listed ? ("No trackers", "Turn your trackers on", "Turn them on", "no trackers", "none")
            : (null, null, null, "connected", "online");
        (_svOnNote[0], _svOnNote[1]) = ("connected", "online");
        _svCount = listed ? on.ToString(culture) + "/" + n.ToString(culture) : "–";
        (_svCountNote[0], _svCountNote[1], _svCountNote[2]) = (Lang.F("{0} connected", _svCount), Lang.F("{0} up", _svCount), _svCount);
        _svOfN = listed ? Lang.F("{0} of {1} connected", on, n) : "";
        _svOfN95 = new[] { _svOfN, _svCountNote[0], _svCount };
        _svCy = listed ? Upper(_svOfN) : Upper(_svNote[0]);
        _svCyHead = listed ? _svCy + "  //  SOLARXR" : Upper(_svMsg);
        _svCyLie = Upper(LieHint);
        for (int k = 0; k < 3; k++) _svCyLead[k] = Upper(SvLeadWords[k]);
        SvTermTexts(culture);                  // the Terminal's lines (WristSlimeVr.Term.cs)
        SvPartLevels(listed ? s : null);       // each bone's colour on the Body side (WristSlimeBody.cs)
    }

    // "~2 h left" / "~2h" (the retro list, the Terminal): whole hours from 2 h, halves under, tens of minutes under 1 h, "~5 min"
    static (string, string) SvLeftText(int min)
    {
        if (min >= 60)
        {
            double h = min / 60.0;
            return (Lang.F("~{0} h left", h), Lang.F("~{0}h", h));
        }
        return (Lang.F("~{0} min left", min), Lang.F("~{0}m", min));
    }

    // which rows fit: all of them, or the emptiest connected ones first (kept in their order). The list is the same one every call (no
    // garbage a frame): read it before the next call.
    List<int> SvPick(int k)
    {
        _svAll.Clear();
        for (int i = 0; i < _svRows.Count; i++) _svAll.Add(i);
        if (_svRows.Count <= k) return _svAll;
        _svAll.Sort(_svByCharge ??= (a, b) =>
        {
            int ka = _svRows[a].On && _svRows[a].Battery >= 0 ? _svRows[a].Battery : 999, kb = _svRows[b].On && _svRows[b].Battery >= 0 ? _svRows[b].Battery : 999;
            return ka != kb ? ka.CompareTo(kb) : a.CompareTo(b);
        });
        _svKeep.Clear();
        for (int i = 0; i < k; i++) _svKeep.Add(_svAll[i]);
        _svKeep.Sort();
        return _svKeep;
    }

    readonly List<int> _svAll = new(), _svKeep = new();
    Comparison<int> _svByCharge;               // (made once: a lambda here was made every call)

    // ================= the resets: asked first, then sent =================

    const float SvArmLen = 4;                  // s a first tap's "Reset?" stays
    const string ResetAsk = "Reset?";
    // (the retro buttons' third is shorter: "Mounting Reset" does not fit the Mac's Chicago in a third of the window)
    static readonly string[] SvResetNames = { "Yaw reset", "Full reset", "Mounting reset" }, SvResetNames95 = { "&Yaw Reset", "&Full Reset", "&Mounting" };
    static readonly string[] SvIds = { "wsvr0", "wsvr1", "wsvr2" };       // (the same in every style: the tools tap them by these)
    static readonly string[] SvIcons = { "\uE7AD", "\uE72C", "\uE77B" };  // Segoe's rotate, refresh, a person
    int _svArmed = -1, _svSent = -1;
    double _svArmAt, _svSentAt = -10;

    bool SvArmed(int k) => _svArmed == k && Clock.Now - _svArmAt <= SvArmLen;

    // --snapshot's hook: the reset asking now (-1: none)
    public int SlimeArmed => _svArmed >= 0 && Clock.Now - _svArmAt <= SvArmLen ? _svArmed : -1;

    // a tap on reset k (g: the trackers - SlimeGroups; view: in the opened view, where the guide can show): the first asks, the second
    // sends - a reset the server would not take now shows the guide instead of asking (WristSlimeBody.cs)
    void SvResetTap(int k, PanelData d, int g = SlimeGroups.All, bool view = true)
    {
        _dirty = true;
        if (view && SvGuideTap(k, d)) { _svArmed = -1; return; }
        // (the second tap only for the trackers asked about: a guide come or gone under the first puts another row of buttons there - for
        // every tracker or for the Body side's group - and a tap on that asks again, in its own words; review 10-24)
        if (!SvArmed(k) || _svArmGroup != g) { _svArmed = k; _svArmGroup = g; _svArmAt = Clock.Now; return; }
        _svArmed = -1;
        (LastSlimeReset, LastSlimeGroup) = (k, g);
        bool went = g == SlimeGroups.All ? OnSlimeReset?.Invoke(k) ?? true : OnSlimeResetParts?.Invoke(k, g) ?? true;
        if (went) (_svSent, _svSentAt) = (k, Clock.Now);
        if (k == _svNext) _svNext = -1;
    }

    void SvDisarm() { _svArmed = _svSent = -1; _svBodyDrawn = false; SvGuideReset(); }          // (opened afresh: nothing drawn yet)

    // a reset button now: asking ("Reset?"), the server counting its delay down ("3 s"), done a moment ("Done"), sent and not answered yet
    // ("Sent"), else its name
    (string label, bool asking, bool counting) SvButton(int k, PanelData d, bool retro)
    {
        if (SvArmed(k)) return (Lang.T(retro ? ResetAsk : SvAskGroup[Math.Clamp(_svArmGroup, 0, SlimeGroups.Count - 1)]), true, false);
        var s = d.SlimeVr;
        double now = Clock.Now;
        if (s != null && s.ResetKind == k && s.ResetAt >= _svSentAt - 30)
        {
            double left = s.ResetLeftMs / 1000.0 - (now - s.ResetAt);
            if (s.ResetState == 0 && left > 0) return (SvSecs((int)Math.Ceiling(left)), false, true);
            // (the step: no countdown - lit while it runs; a retro label without its access key, as the countdown's)
            if (s.ResetState == 0 && k == 2 && SvStep(d) && now - s.ResetAt < 20) return (retro ? Ui.Amp(SvResetNames95[2]).text : Lang.T(SvResetNames[2]), false, true);
            if (s.ResetState == 1 && now - s.ResetAt < 2.5) return (Lang.T("Done"), false, false);
        }
        if (_svSent == k && now - _svSentAt < 2.5 && (s == null || s.ResetAt < _svSentAt)) return (Lang.T("Sent"), false, false);
        return (Lang.T(retro ? SvResetNames95[k] : SvResetNames[k]), false, false);
    }

    // "3 s", made once per number and language (the first one of a countdown makes every one down to 0)
    readonly Dictionary<int, string> _svSecs = new();
    int _svSecsLang = -1;
    string SvSecs(int n)
    {
        if (_svSecsLang != Lang.Version) { _svSecs.Clear(); _svSecsLang = Lang.Version; }
        if (!_svSecs.TryGetValue(n, out var t))
            for (int i = Math.Max(n, 9); i >= 0; i--)
                if (!_svSecs.ContainsKey(i)) _svSecs[i] = Lang.F("{0} s", i);
        return _svSecs[n];
    }

    bool SvCan(PanelData d) => d.SlimeVr is { State: SlimeVrLink.State.Ok, Dialect: not SolarXr.Dialect.Unknown } && _svRows.Count > 0;

    // ================= the reset first: lying down (yaw), the trackers just put on (full, then the mounting) =================

    const string LieHint = "Lying down? Yaw reset";
    // the strip's words, a 1x1's line, a retro window's button - each the first that fits whole - by the reset first (SvLead): lying's
    // yaw, the full reset of trackers just put on, the mounting after it
    static readonly string[] SvLieStrips = { LieHint, "Lying? Yaw reset", "Yaw reset?" }, SvLieNotes = { "Lying? Yaw reset", "Yaw reset?", "Yaw?" },
        SvLie95 = { "Lying? &Yaw Reset", "&Yaw Reset?" }, SvLieNotes95 = { "Yaw reset?", "Yaw?" };
    static readonly string[][] SvLeadStrips = { SvLieStrips, new[] { "Trackers on? Full reset", "Put on? Full reset", "Full reset?" },
            new[] { "Now the mounting reset", "Now mounting", "Mounting?" } },
        SvLeadNotes = { SvLieNotes, new[] { "On? Full reset", "Full reset?", "Full?" }, new[] { "Now mounting", "Mounting?", "Mount?" } },
        SvLead95 = { SvLie95, new[] { "On? &Full Reset", "&Full Reset?" }, new[] { "Now &Mounting", "&Mounting?" } },
        SvLeadNotes95 = { SvLieNotes95, new[] { "Full reset?", "Full?" }, new[] { "Mounting?", "Mount?", "Mount" } };
    static readonly string[] SvLeadWords = { "Yaw?", "Full?", "Mount?" };      // Cyber's and the Terminal's 1x1: under the value
    readonly string[] _svCyLead = { "", "", "" };
    string _svCyLie = "";
    int _svHints;                              // the hints drawn so far - lying's, put on's (the tools read it)

    // (after SvNow: its rows)
    bool SvLying(PanelData d) => d.SlimeLying && SvCan(d);

    // which reset the face puts first: 0 the yaw (lying down - first: a full or mounting reset lying is no good), 1 the full reset (the
    // trackers just put on: Sys/SlimePutOn.cs), 2 the mounting after it (a tap opens the view: its guide says how); -1 none. A put-on the
    // view's Later sent away is not put first again.
    int SvLead(PanelData d)
    {
        if (!SvCan(d)) return -1;
        if (d.SlimeLying) return 0;
        if (_svLaterAt >= 0 && d.SlimePutOnAt == _svLaterAt) return -1;
        return d.SlimePutOn switch { SlimePutOn.Step.Full => 1, SlimePutOn.Step.Mount => 2, _ => -1 };
    }

    // the card's strip: the reset first as a button the width of the card - the accent (Cyber cyan), amber while it asks; its words the
    // hint at rest, else the button's ("Reset?", "3 s", "Done"). The mounting: a tap opens the view (the step's guide is there)
    void SvLieStrip(RectangleF b, PanelData d, int id, int k, WatchWidget w)
    {
        _svHints++;
        var (label, asking, counting) = SvButton(k, d, false);
        float ls = MathF.Min(18, MathF.Max(SmallText, b.Height * 0.3f)), room = b.Width - 20 - 8 - 16 - 2;
        if (!asking && !counting && label == Lang.T(SvResetNames[k])) label = SvFirstFit(SvLeadStrips[k], room, ls);
        label = SvCut(label, room, ls, FontWeight.SemiBold);      // (kept: Press would cut it on every frame)
        if (Press(Ui.Id("wsvl", id), b, SvIcons[k], label, true, SvCan(d), 20, false, accentFill: !Theme.Cyber && !asking,
                fill: asking ? Bento.Warn : CyberHud.Cyan))
            SvLeadTap(k, d, w);
    }

    // a tap on the reset first: the yaw or full reset asks, the second sends it; the mounting opens the view
    void SvLeadTap(int k, PanelData d, WatchWidget w)
    {
        if (k == 2) OpenDetail(w);
        else SvResetTap(k, d, view: false);
    }

    // a 1x1's line under its value: "Lying? Yaw reset" / "On? Full reset" / "Now mounting" (shorter where it does not fit) in the accent - a
    // tap opens the view, that reset lit
    void SvLieNote(float x, float by, float iw, int k)
    {
        _svHints++;
        TextAt(SvFirstFit(SvLeadNotes[k], iw, 15), x, by, iw + 2, Bento.Accent, 15, FontWeight.SemiBold);
    }

    // the first of the forms that fits w whole (semibold; the last one else)
    string SvFirstFit(string[] forms, float w, float size)
    {
        foreach (var f in forms) if (_p.MeasureWidth(f, size, FontWeight.SemiBold) <= w) return f;
        return forms[^1];
    }

    // the same in the 95 font (a label's '&' not counted)
    string SvFirstFit95(string[] forms, float w, bool bold = false)
    {
        foreach (var f in forms) if (_ui.LabelWidth95(f, bold) <= w) return f;
        return forms[^1];
    }

    // the opened view's line over the resets: the rotate icon and the hint in the accent (Cyber: its yellow monospace capitals)
    void SvLieLine(RectangleF r)
    {
        _svHints++;
        if (Theme.Cyber) { CyMono(SvCut(_svCyLie, r.Width, CyNote, FontWeight.SemiBold, CyberHud.Mono), r.X, r.Bottom - 8, r.Width + 2, CyY); return; }
        _p.Icon(SvIcons[0], new RectangleF(r.X - 2, r.Y, 26, r.Height), Bento.Accent, 20);
        TextAt(SvCut(LieHint, r.Width - 32, 19, FontWeight.SemiBold), r.X + 30, r.Bottom - 8, r.Width - 30, Bento.Accent, 19, FontWeight.SemiBold);
    }

    // ================= Modern =================

    void SlimeOrbit(RectangleF r, WatchWidget w, PanelData d, int id)
    {
        SvNow(d);
        int n = _svRows.Count, lead = SvLead(d);
        bool lie = lead >= 0;
        float pad = PadX(r), iw = r.Width - 2 * pad, x = r.X + pad;
        if (w.W == 1 && w.H == 1)
        {
            Caption(r, iw, CapSlime);
            if (_svLow < 0)
            {
                // no battery to show: the count (or "–") and why under it
                ValueUnit(x, r.Y + SBase, iw, n > 0 ? _svCount : "–", null, Hero, 20, n > 0 ? Bento.Text : Bento.Faint);
                if (lie) SvLieNote(x, r.Y + NoteBase, iw, lead);
                else Note(x, r.Y + NoteBase, iw, n > 0 ? _svOnNote : _svNote);
                return;
            }
            // the emptiest one's percentage as big as every 1x1's value (amber / red when low; on a coloured card a badge), how many are
            // connected under it ("6/6 connected", "6/6 up", "6/6": the caption and the count do not fit one row)
            var e = _svRows[_svLow];
            float dw = e.Lv != StatLevel.Ok && Bento.Badge ? DotW : 0, vs = HeroFit(e.Pct, null, iw - dw).vs;
            float vw = ValueText(x, r.Y + SBase, e.Pct, vs, Bento.Level(e.Lv, Bento.Text), null);
            if (dw > 0) StatusDot(x + vw + 11, r.Y + SBase - vs * DigitH / 2, e.Lv);
            if (lie) SvLieNote(x, r.Y + NoteBase, iw, lead);
            else Note(x, r.Y + NoteBase, iw, _svCountNote);
            return;
        }
        CaptionRow(r, n > 0 ? _svCount : null, CapSlime);
        if (n == 0)
        {
            if (w.H == 1) TextAt(SvCut(_svMsg, iw, SmallText, FontWeight.SemiBold), x, r.Y + 58 + (_big ? 20 : 0), iw + 2, Sub, SmallText, FontWeight.SemiBold);
            else SvEmpty(new RectangleF(x, r.Y + 40, iw, r.Bottom - 8 - (r.Y + 40)), _big ? 19 : SmallText, true);
            return;
        }
        // lying: one row high, the strip in the bars' place; taller, the strip first and the rows under it
        if (lie && w.H == 1) { SvLieStrip(new RectangleF(x, r.Y + 38, iw, r.Bottom - 10 - (r.Y + 38)), d, id, lead, w); return; }
        if (w.H == 1)
        {
            // (Header's band ends at 34 px: the bars a little lower, not on its edge - the styles' check, seen 10-25)
            float bt = r.Y + (Bento.StyleIndex(w.Style) == 4 ? 40 : 36);
            SvBars(new RectangleF(x, bt, iw, r.Bottom - 10 - bt), id);
            return;
        }
        float top = r.Y + 34;
        if (lie) { float sh = _big ? 50 : 38; SvLieStrip(new RectangleF(x, top + 2, iw, sh), d, id, lead, w); top += sh + 10; }
        // tall: a row each - where (a bolt in front while charging), the battery at the right, its line under them
        var area = new RectangleF(x, top, iw, r.Bottom - 10 - top);
        const float gapX = 12;
        int maxRows = Math.Max(1, (int)(area.Height / (_big ? 34 : 26))), maxCols = Math.Max(1, (int)((area.Width + gapX) / (100 + gapX)));
        var pick = SvPick(Math.Min(maxRows * maxCols, 12));
        int m = pick.Count, cols = 1;
        while ((m + cols - 1) / cols > maxRows) cols++;
        int rows = (m + cols - 1) / cols;
        float cw2 = (area.Width - (cols - 1) * gapX) / cols, ch = MathF.Min(_big ? 52 : 30, area.Height / rows);
        for (int j = 0; j < m; j++)
            SvCell(new RectangleF(area.X + j % cols * (cw2 + gapX), area.Y + j / cols * ch, cw2, ch), _svRows[pick[j]], Ui.Id("wsvc", id * 16 + j), _big);
    }

    // every tracker's battery as a small bar (the emptiest ones when not all fit), where it is worn under it in two letters
    void SvBars(RectangleF a, int id)
    {
        float lab = _big ? 22 : 18;
        int fit = Math.Max(1, (int)(a.Width / (_big ? 30 : 24)));
        var pick = SvPick(Math.Min(fit, 12));
        int m = pick.Count;
        float pitch = a.Width / m, bw = MathF.Floor(MathF.Min(_big ? 24 : 16, pitch - 8)), bh = a.Height - lab - 4;
        if (bh < 8) return;
        for (int j = 0; j < m; j++)
        {
            var e = _svRows[pick[j]];
            float cx = a.X + pitch * (j + 0.5f);
            var bar = new RectangleF(MathF.Round(cx - bw / 2), a.Y, bw, bh);
            _p.Fill(bar, Bento.Track, MathF.Min(4, bw / 2));
            float f = _ui.Spring(Ui.Id("wsvb", id * 16 + j), e.On && e.Frac >= 0 ? e.Frac : 0, 140, 20, 0.08f);
            if (f > 0.01f)
            {
                float h = MathF.Max(bw, bh * MathF.Min(f, 1));
                _p.Fill(new RectangleF(bar.X, bar.Bottom - h, bw, h), Bento.Level(e.Lv, Bento.Ok), MathF.Min(4, bw / 2));
            }
            if (e.Charging && e.On) _p.Icon(Bolt, new RectangleF(bar.X - 4, bar.Y + 2, bw + 8, 16), BoltInk(Bento.Text), 13);
            TextAt(e.Short, cx - pitch / 2, a.Bottom - 1, pitch, e.On ? Sub : Bento.Faint, CapSize, FontWeight.SemiBold, TextAlignment.Center);
        }
    }

    // a tracker on a tall card: its place (UPPERCASE grey; a bolt in front while charging) and its battery (amber / red when low; "off"
    // when not connected) on one baseline, its line under them
    void SvCell(RectangleF c, SvRow e, string key, bool big)
    {
        float lt = big ? 6 : 4, ps = big ? 20 : CapSize;
        var bar = new RectangleF(c.X, c.Bottom - lt - 3, c.Width, lt);
        float by = bar.Y - (big ? 7 : 5);
        float pw = _p.MeasureWidth(e.Value, ps, FontWeight.Bold, Theme.Display);
        uint pc = !e.On || e.Battery < 0 ? Bento.Faint : Bento.Level(e.Lv, Bento.Text);
        bool dot = e.On && e.Battery >= 0 && e.Lv != StatLevel.Ok && Bento.Badge;
        TextAt(e.Value, c.Right - pw - 4, by, pw + 4, pc, ps, FontWeight.Bold, TextAlignment.Trailing, Theme.Display);
        if (dot) StatusDot(c.Right - pw - 4 - 10, by - ps * DigitH / 2, e.Lv);
        float nx = c.X, nr = c.Right - pw - 10 - (dot ? 22 : 0), ns = big ? 17 : CapSize;
        if (e.Charging && e.On) { _p.Icon(Bolt, new RectangleF(nx - 2, by - 16, 16, 17), BoltInk(Bento.Text), 15); nx += 14; }
        if (nr - nx > 12) TextAt(SvCut(e.NameUp, nr - nx, ns, FontWeight.SemiBold), nx, by, nr - nx + 2, e.On ? Sub : Bento.Faint, ns, FontWeight.SemiBold);
        Meter(bar, e.On ? e.Frac : -1, Bento.Level(e.Lv, Bento.Ok), key);
    }

    // nothing to list: why (SlimeVR not running, looking for it, no trackers) and what would help, in the middle of r (card: a widget's -
    // its shorter hint)
    void SvEmpty(RectangleF r, float size, bool card = false)
    {
        string why = _svMsg ?? "No trackers", h = card ? _svHintShort : _svHint;
        bool hint = !string.IsNullOrEmpty(h) && r.Height >= 70;
        float my = r.Y + (r.Height - (hint ? size + 34 : size + 6)) / 2;
        _p.Text(SvCut(why, r.Width, size, FontWeight.SemiBold), new RectangleF(r.X, my, r.Width, size + 10), Bento.Text, size, FontWeight.SemiBold, TextAlignment.Center);
        if (hint)
            _p.Text(SvCut(h, r.Width, SmallText, FontWeight.SemiBold), new RectangleF(r.X, my + size + 10, r.Width, 26), Sub, SmallText, FontWeight.SemiBold,
                TextAlignment.Center);
    }

    // Opened: how many are connected after the name; a tile per tracker in two columns - where (or its own name), the battery big, the
    // signal and the ping, the status, the battery's line; the three resets along the bottom
    void SlimeDetail(RectangleF E, PanelData d)
    {
        _svBodyDrawn = false;                      // (the Body side sets it again: WristSlimeBody.cs)
        if (Theme.Cyber) { CyberSlimeDetail(E, d); return; }
        SvNow(d);
        SvPlanNow(d);                              // (the charge plan: WristSlimeCharge.cs)
        int n = _svRows.Count;
        bool lie = SvLying(d), plan = !lie && SvPlan;
        var guide = SvGuideNow(d, out int gk);
        bool body = _svBody && n > 0 && guide == Guide.None;
        // Trackers | Body left of the X (WristSlimeBody.cs); how many are connected and the last reset after the name (the Body side: without
        // the part of the body - its column says it whole)
        float nx = E.X + 24 + _p.MeasureWidth(Lang.T(WatchWidgets.Find("slimevr").Name), 24, FontWeight.SemiBold) + 14, nr = SvTabs(E.Right - 22 - 46 - 14, E.Y + 17) - 14;
        if (n > 0 && nr - nx > 40) TextAt(SvCut(SvHead(d, nr - nx, !body), nr - nx, 19, FontWeight.Normal), nx, E.Y + 45, nr - nx + 2, Sub, 19, FontWeight.Normal);
        var B = new RectangleF(E.X + 24, E.Bottom - 22 - 56, E.Width - 48, 56);
        if (guide != Guide.None) { SvGuideCard(new RectangleF(E.X + 24, E.Y + 78, E.Width - 48, B.Y - 16 - (E.Y + 78)), d, guide, gk); SvButtons(B, d); return; }
        if (body) { SvBody(E, B, d); return; }
        if (_svDrift && n > 0) { SvDrift(new RectangleF(E.X + 24, E.Y + 78, E.Width - 48, B.Y - 16 - (E.Y + 78)), d); SvButtons(B, d); return; }
        var L = new RectangleF(E.X + 24, E.Y + 78, E.Width - 48, B.Y - 16 - (lie || plan ? 36 : 0) - (E.Y + 78));      // (lying: the hint's line over the buttons; else the charge plan's)
        if (n == 0) SvEmpty(L, 22);
        else
        {
            const float gap = 24;
            int cols = n <= 3 ? 1 : 2, rows = Math.Min((n + cols - 1) / cols, Math.Max(1, (int)(L.Height / 56)));
            float cw = (L.Width - (cols - 1) * gap) / cols, rh = MathF.Min(84, L.Height / rows);
            int shown = Math.Min(n, rows * cols);
            if (shown < n) shown--;                    // the last place says how many more
            for (int i = 0; i < shown; i++) SvTile(new RectangleF(L.X + i % cols * (cw + gap), L.Y + i / cols * rh, cw, rh), _svRows[i], Ui.Id("wdsv", i));
            if (shown < n)
            {
                var mr = new RectangleF(L.X + shown % cols * (cw + gap), L.Y + shown / cols * rh, cw, rh);
                TextAt(SvCut(MoreText(n - shown), cw, SmallText, FontWeight.SemiBold), mr.X, mr.Y + 30, cw + 2, Sub, SmallText, FontWeight.SemiBold);
            }
        }
        if (lie) SvLieLine(new RectangleF(E.X + 24, B.Y - 44, E.Width - 48, 32));
        else if (plan) SvPlanLine(new RectangleF(E.X + 24, B.Y - 44, E.Width - 48, 32));
        SvButtons(B, d);
    }

    void SvTile(RectangleF c, SvRow e, string key)
    {
        uint ink = e.On ? Bento.Text : Bento.Faint;
        // the battery at the right (a bolt before it while charging), the place beside it
        float vs = 24, pw = _p.MeasureWidth(e.Value, vs, FontWeight.Bold, Theme.Display), right = c.Right;
        TextAt(e.Value, right - pw - 2, c.Y + 28, pw + 4, !e.On || e.Battery < 0 ? Bento.Faint : Bento.Level(e.Lv, Bento.Text), vs, FontWeight.Bold,
            TextAlignment.Leading, Theme.Display);
        right -= pw + 6;
        if (e.Charging && e.On) { _p.Icon(Bolt, new RectangleF(right - 18, c.Y + 8, 18, 24), BoltInk(Bento.Text), 16); right -= 20; }
        float nw = right - 10 - c.X;
        if (nw > 20) TextAt(SvCut(e.Name, nw, 20, FontWeight.SemiBold), c.X, c.Y + 28, nw + 2, ink, 20, FontWeight.SemiBold);
        // the signal: bars and dBm (the ping after it); the status at the right
        float sy = c.Y + 54;
        float stw = _p.MeasureWidth(e.Status, SmallText, FontWeight.SemiBold);
        uint stc = !e.On && e.StLv == StatLevel.Ok ? Sub : e.StLv == StatLevel.Ok ? Bento.Ok : Bento.Level(e.StLv, Sub);
        TextAt(e.Status, c.Right - stw - 2, sy, stw + 4, stc, SmallText, FontWeight.SemiBold);
        SvSignal(c.X, sy, e);
        float tx = c.X + 26, tw = c.Right - stw - 12 - tx;
        // (the time left whole where the line does not fit: without the ping - review 10-24, Magyar's "~2 óra va…")
        string sl = e.Left.Length > 0 && _p.MeasureWidth(e.SigLine, SmallText, FontWeight.Normal) > tw ? e.SigLeft : e.SigLine;
        if (tw > 24) TextAt(SvCut(sl, tw, SmallText, FontWeight.Normal), tx, sy, tw + 2, Sub, SmallText, FontWeight.Normal);
        Meter(new RectangleF(c.X, c.Y + 64, c.Width, 5), e.On ? e.Frac : -1, Bento.Level(e.Lv, Bento.Ok), key);
    }

    // four rising bars, lit by the signal (-95 dBm none, -40 all), in its level's colour
    void SvSignal(float x, float by, SvRow e)
    {
        int lit = !e.On || e.SigFrac < 0 ? 0 : Math.Clamp((int)MathF.Ceiling(e.SigFrac * 4), 1, 4);
        uint on = Bento.Level(e.SigLv, Bento.Text);
        for (int i = 0; i < 4; i++)
        {
            float h = 5 + 3.5f * i;
            _p.Fill(new RectangleF(x + i * 5, by - h, 3.5f, h), i < lit ? on : Bento.Track, 1);
        }
    }

    // the three resets: Press - a first tap asks (amber), the second sends, the server's countdown on it (the accent); lying, the Yaw
    // reset lit (the accent; Cyber cyan)
    void SvButtons(RectangleF B, PanelData d)
    {
        bool can = SvCan(d), lie = SvLying(d);
        const float gap = 12;
        float bw = (B.Width - 2 * gap) / 3;
        for (int k = 0; k < 3; k++)
        {
            var (label, asking, counting) = SvButton(k, d, false);
            bool hi = ((k == 0 && lie) || SvGuideLit(k, d)) && !asking && !counting;
            var rb = new RectangleF(B.X + k * (bw + gap), B.Y, bw, B.Height);
            // (cut here to what Press has beside its icon - 17 px text - and kept: Press would cut it again on every frame)
            label = SvCut(label, bw - 20 - 8 - 16 - 2, MathF.Min(18, MathF.Max(SmallText, B.Height * 0.3f)), FontWeight.SemiBold);
            if (Press(SvIds[k], rb, SvIcons[k], label, asking || counting || hi, can, 20, false, accentFill: counting || (hi && !Theme.Cyber),
                    fill: hi ? CyberHud.Cyan : Bento.Warn))
                SvResetTap(k, d);
        }
    }

    // the header's words: how many are connected and the last reset ("6 of 6 connected · Yaw reset 12 min ago"; shorter: "6/6 · ...")
    string SvHead(PanelData d, float w, bool part = true)
    {
        string last = SvLast(d, false, part);
        if (last == null) return _svOfN;
        string full = SvJoin(_svOfN, last);
        return _p.MeasureWidth(full, 19, FontWeight.Normal) <= w ? full : SvJoin(_svCount, last);
    }

    // ================= Cyber =================
    // SLIMEVR on its tag, "5 OF 6 CONNECTED" the cyan note; the emptiest battery in the condensed bold with its segments; the bars as
    // stacks of blocks; a tall card a row each; opened, plates - the place in the condensed capitals, the status a chip, the battery and
    // its segments, the signal in monospace; the resets the HUD's buttons.

    void CyberSlime(RectangleF r, WatchWidget w, PanelData d, int id)
    {
        SvNow(d);
        int n = _svRows.Count;
        float pad = PadX(r), x = r.X + pad, right = r.Right - pad, iw = right - x;
        if (w.W == 1 && w.H == 1)
        {
            CyberCaption(x, r, iw + pad - CyTagX, CapSlime);
            float barY0 = r.Bottom - (_big ? 18 : 15) - (_big ? 6 : 5), by0 = barY0 - (_big ? 13 : 9);
            var bar0 = new RectangleF(x, barY0, iw, _big ? 6 : 5);
            int lead1 = SvLead(d);                  // lying: "YAW?" in the yellow where the count was (just put on: "FULL?", then "MOUNT?")
            bool lie1 = lead1 >= 0;
            if (lie1) _svHints++;
            if (_svLow < 0)
            {
                string v = n > 0 ? _svCount : "–";
                float vw0 = CyValue(x, by0, v, MathF.Min(34, (by0 - r.Y - 33) / CyCap), n > 0 ? CyW : CyberHud.Faint);
                string why = lie1 ? _svCyLead[lead1] : Upper(n > 0 ? _svOnNote[1] : _svNote[1]);
                if (right - (x + vw0 + 8) >= CyMonoW(why)) CyMono(why, x + vw0 + 8, by0, right - x - vw0 - 8, lie1 ? CyY : CyG);
                CyberMeter(bar0, -1, CyberHud.Faint, Ui.Id("wsv", id * 16), 5);
                return;
            }
            var e = _svRows[_svLow];
            string tail = lie1 ? _svCyLead[lead1] : _svCount;
            float nw = CyMonoW(tail);
            float vs = CyFit(e.Pct, iw - nw - 6, MathF.Min((by0 - r.Y - 33) / CyCap, _big ? 58 : 40));
            if (vs < 24) { nw = 0; vs = CyFit(e.Pct, iw, MathF.Min((by0 - r.Y - 33) / CyCap, 40)); }
            CyValue(x, by0, e.Pct, vs, e.Lv == StatLevel.Ok ? CyW : CyWarn(), Ui.Id("wsv", id * 16));
            if (nw > 0) CyMono(tail, right, by0, nw + 2, lie1 ? CyY : CyG, CyNote, FontWeight.SemiBold, TextAlignment.Trailing);
            CyberMeter(bar0, e.Frac, CyBattery(e.Frac, e.Lv), Ui.Id("wsv", id * 16), 5);
            return;
        }
        CyberCaptionRow(r, x, right, n > 0 ? _svCount : null, CyC, CapSlime);
        if (n == 0)
        {
            CyMono(SvCut(Upper(_svMsg), iw, CyNote, FontWeight.SemiBold, CyberHud.Mono), x, r.Y + MathF.Min(66, r.Height * 0.5f), iw + 2, CyG);
            if (w.H >= 2 && !string.IsNullOrEmpty(_svHint))
                CyMono(SvCut(Upper(_svHint), iw, CyNote, FontWeight.SemiBold, CyberHud.Mono), x, r.Y + MathF.Min(66, r.Height * 0.5f) + 20, iw + 2, CyberHud.Faint);
            return;
        }
        int lead = SvLead(d);
        bool lie = lead >= 0;
        if (lie && w.H == 1) { SvLieStrip(new RectangleF(x, r.Y + 38, iw, r.Bottom - 12 - (r.Y + 38)), d, id, lead, w); return; }
        if (w.H == 1)
        {
            // a stack of blocks per tracker, its two letters under it
            var a = new RectangleF(x, r.Y + 36, iw, r.Bottom - 12 - (r.Y + 36));
            int fit = Math.Max(1, (int)(a.Width / (_big ? 30 : 24)));
            var pick = SvPick(Math.Min(fit, 12));
            int m = pick.Count, blocks = _big ? 8 : 5;
            float pitch = a.Width / m, bw = MathF.Floor(MathF.Min(_big ? 22 : 16, pitch - 8)), bh = a.Height - 18;
            float gap = 2, blh = MathF.Floor((bh - (blocks - 1) * gap) / blocks);
            if (blh < 2) return;
            for (int j = 0; j < m; j++)
            {
                var e = _svRows[pick[j]];
                float cx = a.X + pitch * (j + 0.5f), bx = MathF.Round(cx - bw / 2);
                float f = _ui.Spring(Ui.Id("wsvb", id * 16 + j), e.On && e.Frac >= 0 ? e.Frac : 0, 140, 20, 0.08f) * CyIn(0.28f, 0.3f);
                int lit = f <= 0.005f ? 0 : Math.Max(1, (int)MathF.Round(f * blocks));
                uint c = e.Charging ? CyC : CyBattery(e.Frac, e.Lv);
                for (int b = 0; b < blocks; b++)
                {
                    float by = a.Y + bh - (b + 1) * blh - b * gap;
                    _p.Fill(new RectangleF(bx, by, bw, blh), b < lit ? c : CyberHud.Track);
                }
                CyMono(e.Short, cx - CyMonoW(e.Short) / 2, a.Bottom, pitch, e.On ? CyG : CyberHud.Faint);
            }
            return;
        }
        // tall: a row each (lying: the strip first)
        float top = r.Y + 34, bottom = r.Bottom - 12;
        if (lie) { float sh = _big ? 50 : 38; SvLieStrip(new RectangleF(x, top + 2, iw, sh), d, id, lead, w); top += sh + 10; }
        int rows = Math.Max(1, (int)((bottom - top) / (_big ? 36 : 26)));
        var pk = SvPick(Math.Min(rows, 12));
        float rh = MathF.Min(_big ? 54 : 30, (bottom - top) / pk.Count);
        for (int j = 0; j < pk.Count; j++)
        {
            var e = _svRows[pk[j]];
            var c = new RectangleF(x, top + j * rh, iw, rh);
            float barH = _big ? 6 : 4, ts = _big ? 22 : 17;
            float barY = c.Bottom - 3 - barH, by = barY - 6;
            float pw = CyValueW(e.Value, ts);
            CyValue(c.Right - pw, by, e.Value, ts, !e.On ? CyberHud.Faint : e.Lv == StatLevel.Ok ? CyW : CyWarn(), Ui.Id("wsvc", id * 16 + j));
            float nx = c.X;
            if (e.Charging && e.On) { _p.Icon(Bolt, new RectangleF(nx - 2, by - 14, 14, 15), CyC, 12); nx += 12; }
            float room = c.Right - pw - 10 - nx, ns = _big ? 19 : 16;
            if (room > 12) TextAt(SvCut(e.NameUp, room, ns, FontWeight.SemiBold, Theme.Display), nx, by, room + 2, e.On ? CyW : CyberHud.Faint, ns,
                FontWeight.SemiBold, TextAlignment.Leading, Theme.Display);
            CyberMeter(new RectangleF(c.X, barY, c.Width, barH), e.On ? e.Frac : -1, CyBattery(e.Frac, e.Lv), Ui.Id("wsvm", id * 16 + j),
                Math.Max(5, Math.Min(12, (int)(c.Width / 17))));
        }
    }

    void CyberSlimeDetail(RectangleF E, PanelData d)
    {
        SvNow(d);
        SvPlanNow(d);
        CyFrame();
        int n = _svRows.Count;
        var guide = SvGuideNow(d, out int gk);
        bool body = _svBody && n > 0 && guide == Guide.None;
        float nx = E.X + 24 + CyberHud.TagWidth(_p, Upper(WatchWidgets.Find("slimevr").Name), 18) + 14, nr = SvTabs(E.Right - 22 - 46 - 14, E.Y + 17) - 14;
        string head = n > 0 && SvLast(d, true, !body) is { } last ? SvJoin(_svCy, last, "  //  ") : _svCyHead;
        if (nr - nx > 40) CyMono(SvCut(head, nr - nx, CyNote, FontWeight.SemiBold, CyberHud.Mono), nx, E.Y + 23 + (26 + CyberHud.CapH(_p, CyNote)) / 2,
            nr - nx, n > 0 ? CyC : CyG);
        bool lie = SvLying(d), plan = !lie && SvPlan;
        var B = new RectangleF(E.X + 24, E.Bottom - 22 - 56, E.Width - 48, 56);
        if (guide != Guide.None) { SvGuideCard(new RectangleF(E.X + 24, E.Y + 74, E.Width - 48, B.Y - 14 - (E.Y + 74)), d, guide, gk); SvButtons(B, d); return; }
        if (body) { SvBody(E, B, d); return; }
        if (_svDrift && n > 0) { SvDrift(new RectangleF(E.X + 24, E.Y + 74, E.Width - 48, B.Y - 14 - (E.Y + 74)), d); SvButtons(B, d); return; }
        var L = new RectangleF(E.X + 24, E.Y + 74, E.Width - 48, B.Y - 14 - (lie || plan ? 30 : 0) - (E.Y + 74));
        if (n == 0)
        {
            CyMono(SvCut(Upper(_svMsg ?? "No trackers"), L.Width, 17, FontWeight.SemiBold, CyberHud.Mono), L.X, L.Y + L.Height / 2, L.Width + 2, CyG, 17);
            if (!string.IsNullOrEmpty(_svHint))
                CyMono(SvCut(Upper(_svHint), L.Width, CyNote, FontWeight.SemiBold, CyberHud.Mono), L.X, L.Y + L.Height / 2 + 24, L.Width + 2, CyberHud.Faint);
        }
        else
        {
            const float pg = 10, gap = 12;
            int cols = n <= 3 ? 1 : 2, rows = Math.Min((n + cols - 1) / cols, Math.Max(1, (int)((L.Height + pg) / (62 + pg))));
            float cw = (L.Width - (cols - 1) * gap) / cols, ph = MathF.Min(76, (L.Height + pg) / rows - pg);
            int shown = Math.Min(n, rows * cols);
            for (int i = 0; i < shown; i++)
            {
                var e = _svRows[i];
                var p = new RectangleF(L.X + i % cols * (cw + gap), L.Y + i / cols * (ph + pg), cw, ph);
                CyberHud.CardShape(_p, p, CyberHud.Card2, e.On ? CyberHud.Edge : CyberHud.Line);
                float x = p.X + 14, right = p.Right - 12;
                // the battery at the right, the place beside it; the status chip and the signal under them; the segments along the bottom
                float pw = CyValueW(e.Value, 24);
                CyValue(right - pw, p.Y + 30, e.Value, 24, !e.On ? CyberHud.Faint : e.Lv == StatLevel.Ok ? CyW : CyWarn(), Ui.Id("wdsv", i));
                float nr2 = right - pw - 10;
                if (e.Charging && e.On) { _p.Icon(Bolt, new RectangleF(nr2 - 14, p.Y + 12, 14, 18), CyC, 13); nr2 -= 18; }
                if (nr2 - x > 20) TextAt(SvCut(Upper(e.Name), nr2 - x, 19, FontWeight.SemiBold, Theme.Display), x, p.Y + 30, nr2 - x + 2, e.On ? CyW : CyberHud.Faint, 19,
                    FontWeight.SemiBold, TextAlignment.Leading, Theme.Display);
                string chip = Upper(e.Status);
                float chw = CyMonoW(chip) + 10, cy = p.Y + 38;
                uint cc = e.StLv == StatLevel.Ok ? (e.On ? CyC : CyG) : CyR;
                _p.Stroke(RectangleF.Inflate(new RectangleF(x, cy, chw, 19), -0.6f, -0.6f), cc, 1.25f);
                CyMono(chip, x + 5, cy + 14, chw, cc);
                float sx = x + chw + 10;
                string sl = Upper(e.Left.Length > 0 && CyMonoW(Upper(e.SigLine)) > right - sx ? e.SigLeft : e.SigLine);     // (the time left whole: SvTile)
                if (right - sx > 30) CyMono(SvCut(sl, right - sx, CyNote, FontWeight.SemiBold, CyberHud.Mono), sx, cy + 14, right - sx, e.SigLv == StatLevel.Ok ? CyG : CyWarn());
                if (ph >= 68) CyberMeter(new RectangleF(x, p.Bottom - 10, right - x, 4), e.On ? e.Frac : -1, CyBattery(e.Frac, e.Lv), Ui.Id("wdsvm", i), 10);
            }
            if (shown < n) CyMono(SvCut(Upper(MoreText(n - shown)), L.Width, CyNote, FontWeight.SemiBold, CyberHud.Mono), L.X, L.Bottom + 10, L.Width, CyG);
        }
        if (lie) SvLieLine(new RectangleF(E.X + 24, B.Y - 34, E.Width - 48, 30));
        else if (plan) SvPlanLine(new RectangleF(E.X + 24, B.Y - 34, E.Width - 48, 30));
        SvButtons(B, d);                           // (Press draws the HUD's buttons in Cyber)
    }

    // ================= the retro styles (the shared 95 windows: 95, XP, 7, the Mac) =================

    // c: the window's inside (the style's frame is drawn). light: 7's glass (white words). A 1x1: the emptiest battery bold, how many are
    // connected under it; one row: an LED bar each (the style's highlight colour, red when low) with its two letters; taller: Power Meter's
    // rows - the place, a progress bar, the percentage
    void Slime95(RectangleF c, WatchWidget w, PanelData d, bool light = false, int id = 0)
    {
        SvNow(d);
        int n = _svRows.Count;
        uint ink = light ? 0xFFFFFFFF : Blk95, grey = light ? 0xFFD6E4F5 : Gry95, low95 = light ? 0xFFFFA48F : 0xFF800000;
        if (w.W == 1 && w.H == 1 || c.Width < 70)
        {
            float vy = MathF.Floor(c.Y + (c.Height - 28) / 2);
            var e = _svLow >= 0 ? _svRows[_svLow] : null;
            string v = e != null ? e.Pct : n > 0 ? _svCount : "--";
            int lead1 = SvLead(d);                  // lying: "Yaw reset?" bold in the highlight colour under the value (put on: "Full reset?")
            bool lie1 = lead1 >= 0;
            if (lie1) _svHints++;
            _ui.Text95(SvFit95(v, c.Width - 2, true, 13), new RectangleF(c.X, vy, c.Width, 15), e != null && e.Lv != StatLevel.Ok ? low95 : ink, true, TextAlignment.Center, size: 13);
            bool b1 = lie1 && lead1 != 2;           // (the mounting's words not bold: "Mounting?" is long for a 1x1)
            _ui.Text95(SvFit95(lie1 ? SvFirstFit95(SvLeadNotes95[lead1], c.Width - 2, b1) : e != null ? _svCount : n > 0 ? _svOnNote[1] : _svNote[1], c.Width - 2, b1),
                new RectangleF(c.X, vy + 15, c.Width, 13),
                lie1 ? (light ? 0xFFFFFFFF : Theme.W95Navy) : grey, b1, TextAlignment.Center);
            return;
        }
        if (n == 0)
        {
            // why, and what would help - a narrow window: "SlimeVR" over "not running" (cut, the first would lose what it is)
            string msg = _svMsg ?? "No trackers", hint = c.Height >= 44 ? _svHint : null;
            bool whole = _ui.Width95(Lang.T(msg), true) <= c.Width - 6;
            if (!whole) (msg, hint) = ("SlimeVR", _svNote[0]);
            float my = MathF.Floor(c.Y + (c.Height - (!string.IsNullOrEmpty(hint) ? 28 : 13)) / 2);
            _ui.Text95(SvFit95(msg, c.Width - 6, true), new RectangleF(c.X + 3, my, c.Width - 6, 13), ink, true, TextAlignment.Center);
            if (!string.IsNullOrEmpty(hint))
                _ui.Text95(SvFit95(hint, c.Width - 6), new RectangleF(c.X + 3, my + 15, c.Width - 6, 13), grey, false, TextAlignment.Center);
            return;
        }
        if (SvLead(d) is var lk and >= 0)
        {
            // lying: the Yaw reset first - the window's default button (its outline), held in while it asks; what fits under it (just put
            // on: the Full reset, then the Mounting - that one opens the window)
            _svHints++;
            var (label, asking, counting) = SvButton(lk, d, true);
            if (!asking && !counting && label == Lang.T(SvResetNames95[lk])) label = SvFirstFit95(SvLead95[lk], c.Width - 14);
            // (a form that fits by its label's width whole - its '&' is no letter: cut by the plain text's, it lost its end and its key)
            label = Lang.T(label);
            if (_ui.LabelWidth95(label) > c.Width - 14) label = SvFit95(label, c.Width - 14);
            float bh = MathF.Min(23, MathF.Floor(c.Height - 4));
            if (_ui.Button95(Ui.Id("wsvl", id), new RectangleF(c.X + 2, c.Y + 2, c.Width - 4, bh), label, SvCan(d), !asking && !counting,
                    asking || counting))
                SvLeadTap(lk, d, w);
            c = new RectangleF(c.X, c.Y + bh + 4, c.Width, c.Height - bh - 4);
            if (c.Height < 20) return;
        }
        if (c.Height < 56)
        {
            // an LED bar each - with its two letters where they have room; else the emptiest battery and the count at the left of them
            var pick = SvPick(Math.Min(12, Math.Max(1, (int)((c.Width - 4) / 7))));
            int m = pick.Count;
            bool labels = (c.Width - 4) / m >= 18;
            float left = c.X + 2, top = c.Y + 3, bh = MathF.Floor(c.Height - 6 - (labels ? 14 : 0));
            if (!labels && _svLow >= 0)
            {
                var low = _svRows[_svLow];
                float vw = MathF.Max(_ui.Width95(low.Pct, true), _ui.Width95(_svCount)) + 4, vy = MathF.Floor(c.Y + (c.Height - 28) / 2);
                _ui.Text95(low.Pct, new RectangleF(left, vy, vw, 14), low.Lv != StatLevel.Ok ? low95 : ink, true, TextAlignment.Center);
                _ui.Text95(_svCount, new RectangleF(left, vy + 15, vw, 13), grey, false, TextAlignment.Center);
                left += vw + 2;
            }
            float pitch = (c.Right - 2 - left) / m, bw = MathF.Floor(MathF.Min(12, pitch - 3));
            for (int j = 0; j < m; j++)
            {
                var e = _svRows[pick[j]];
                float cx = left + pitch * (j + 0.5f);
                Led95(new RectangleF(MathF.Floor(cx - bw / 2), top, bw, bh), e.On ? e.Frac : 0, e.Lv == StatLevel.Bad ? 0xFF800000 : Led95Ink);
                if (labels) _ui.Text95(e.Short, new RectangleF(MathF.Floor(cx - pitch / 2), top + bh + 1, MathF.Ceiling(pitch), 13), e.On ? ink : grey, false, TextAlignment.Center);
            }
            return;
        }
        // (rows of 13 px, 12 when that fits them all; the emptiest ones when not even that does)
        float rh = Math.Clamp(MathF.Floor((c.Height - 2) / n), 12, 13);
        var all = SvPick(Math.Min(12, (int)((c.Height - 2) / rh)));
        float y0 = MathF.Floor(c.Y + (c.Height - all.Count * rh) / 2);
        for (int i = 0; i < all.Count; i++)
        {
            var e = _svRows[all[i]];
            float y = y0 + i * rh;
            bool warn = e.On && e.Battery >= 0 && e.Lv == StatLevel.Bad;
            _ui.Text95(e.Short, new RectangleF(c.X + 3, y, 22, 12), e.On ? ink : grey);
            var bar = new RectangleF(c.X + 26, y + 1, c.Width - 26 - 32, 10);
            if (bar.Width >= 12) _ui.Progress95(bar, e.On && e.Frac >= 0 ? e.Frac : 0, warn ? 0xFF800000 : Theme.W95Navy);
            _ui.Text95(e.Value, new RectangleF(c.Right - 32, y, 30, 12), !e.On ? grey : warn ? low95 : ink, e.On, TextAlignment.Trailing);
        }
    }

    // the LED's lit colour: the style's progress blocks - XP's and 7's green, 95's and the Mac's selection colour
    static uint Led95Ink => Theme.Retro is RetroStyle.XP or RetroStyle.Aero ? 0xFF2FB52F : Theme.RetroSkin.Highlight;

    // an LED bar: a sunken well, lit blocks from the bottom (red when low)
    void Led95(RectangleF r, float frac, uint lit)
    {
        _p.Fill(r, Theme.RetroSkin.Window);
        _p.Bevel(r, Painter.Edge.Sunken);
        var b = RectangleF.Inflate(r, -2, -2);
        if (b.Height < 4) return;
        int blocks = Math.Max(2, (int)((b.Height + 1) / 4));
        float bh = (b.Height - (blocks - 1)) / blocks;
        int on = frac <= 0.005f ? 0 : Math.Max(1, (int)MathF.Round(Math.Clamp(frac, 0, 1) * blocks));
        for (int i = 0; i < on; i++) _p.Fill(new RectangleF(b.X, MathF.Round(b.Bottom - (i + 1) * bh - i), b.Width, MathF.Max(1, MathF.Round(bh))), lit);
    }

    // Opened, in the window the style draws (title, X, OK): c is its inside, the OK row under it. A details list under its column
    // headers - the tracker, its battery (a progress bar and the percentage), the signal, the status - then the three resets as push
    // buttons (asking: held in, "Reset?"); what is asked or counted, else how many are connected, on the status line beside OK.
    SvRow[] _svDraw95 = Array.Empty<SvRow>();
    Action<int, RectangleF, bool> _svRow95;
    float _svCol95A, _svCol95B, _svCol95C;
    const string SlimeList95 = "wsv95list";

    void Slime95Detail(RectangleF c, PanelData d)
    {
        SvNow(d);
        SvPlanNow(d);
        _svBodyDrawn = false;                  // (SvBody95 sets it again)
        int n = _svRows.Count;
        // the Body button left of OK, pushed in while the window shows the body (the recap's Today; WristSlimeBody.cs); the status line
        // between them
        if (_ui.Button95("wsv95body", new RectangleF(c.X, c.Bottom + 5, 60, 23), "Body", n > 0, false, _svBody && n > 0)) SvSetBody(!_svBody);
        if (_ui.Button95("wsv95drift", new RectangleF(c.X + 64, c.Bottom + 5, 60, 23), "Drift", n > 0, false, _svDrift && n > 0)) SvSetDrift(!_svDrift);
        float sx = c.X + 124 + 8, sw = c.Right - 75 - 8 - sx;
        var guide = SvGuideNow(d, out int gk);
        bool body = _svBody && n > 0 && guide == Guide.None;
        // lying: the hint on the status line (bold), Yaw Reset the default button; the Body side's pose on a side: to lie on the back first
        // (dark red, bold), Yaw Reset not the default - review 10-24: it lit Yaw for a reset on a side, the pose the hint is there for
        bool roll = body && SvPose(d) is { Rolled: true }, lie = SvLying(d) && !roll;
        if (lie) _svHints++;
        bool armed = SvArmed95();
        var st = SvStatus95(d, roll);
        bool rolled = ReferenceEquals(st, _svRoll95), bold = (lie || rolled) && !armed;
        _ui.Text95(SvFit95(SvFirstFit95(st, sw, bold), sw, bold), new RectangleF(sx, c.Bottom + 10, sw, 13), armed || rolled ? 0xFF800000 : Blk95, bold);
        if (body) { SvBody95(c, d); return; }
        // the resets along the bottom of the inside
        bool can = SvCan(d);
        float bw = MathF.Floor((c.Width - 12) / 3), by = c.Bottom - 23;
        for (int k = 0; k < 3; k++)
        {
            var (label, asking, counting) = SvButton(k, d, true);
            bool hi = ((k == 0 && lie) || SvGuideLit(k, d)) && !asking && !counting;
            if (_ui.Button95(SvIds[k], new RectangleF(c.X + k * (bw + 6), by, bw, 23), label, can, hi, asking || counting))
                SvResetTap(k, d);
        }
        if (guide != Guide.None) { SvGuide95(new RectangleF(c.X, c.Y, c.Width, by - 6 - c.Y), d, guide, gk); return; }
        var box = new RectangleF(c.X, c.Y, c.Width, by - 6 - c.Y);
        if (_svDrift && n > 0) { SvDrift95(box); return; }
        if (n == 0)
        {
            W95Icons.Draw(_p, W95Icons.Id.Info32, c.X + 12, c.Y + 18);
            _ui.Text95(SvFit95(_svMsg ?? "No trackers", c.Width - 64, true), new RectangleF(c.X + 56, c.Y + 20, c.Width - 60, 15), Blk95, true);
            if (!string.IsNullOrEmpty(_svHint)) _ui.Text95(SvFit95(_svHint, c.Width - 64), new RectangleF(c.X + 56, c.Y + 38, c.Width - 60, 13), Blk95);
            return;
        }
        float nameW = MathF.Floor(c.Width * 0.36f), batW = 74, sigW = MathF.Floor((c.Width - nameW - batW) * 0.45f);
        Head95(new RectangleF(box.X, box.Y, nameW, 16), Lang.T("Tracker"));
        Head95(new RectangleF(box.X + nameW, box.Y, batW, 16), Lang.T("Battery"));
        Head95(new RectangleF(box.X + nameW + batW, box.Y, sigW, 16), Lang.T("Signal"));
        Head95(new RectangleF(box.X + nameW + batW + sigW, box.Y, box.Width - nameW - batW - sigW, 16), Lang.T("Status"));
        if (_svDraw95.Length < n) _svDraw95 = new SvRow[Math.Max(n, 16)];
        _svRows.CopyTo(_svDraw95);
        (_svCol95A, _svCol95B, _svCol95C) = (nameW, batW, sigW);
        _svRow95 ??= SvRow95;
        // (rows of 16 px, down to 14 when that shows them all - 7's window is a little lower than 95's)
        float lh = box.Height - 16, rowH = Math.Clamp(MathF.Floor((lh - 4) / n), 14, 16);
        _ui.List95(SlimeList95, new RectangleF(box.X, box.Y + 16, box.Width, lh), n, -1, _svRow95, rowH);
    }

    // a row of the opened list (a method of its own, kept as one delegate: a lambda here was made every frame)
    void SvRow95(int i, RectangleF r, bool on)
    {
        var e = _svDraw95[i];
        uint ink = e.On ? Blk95 : Gry95;
        bool warn = e.On && e.Battery >= 0 && e.Lv == StatLevel.Bad;
        float x = r.X + 3;
        _ui.Text95(SvFit95(e.Name, _svCol95A - 6), new RectangleF(x, r.Y, _svCol95A - 4, r.Height), ink);
        x = r.X + _svCol95A;
        if (e.On && e.Frac >= 0) _ui.Progress95(new RectangleF(x + 2, r.Y + 3, 34, r.Height - 6), e.Frac, warn ? 0xFF800000 : Theme.W95Navy);
        _ui.Text95(e.Value, new RectangleF(x + 38, r.Y, _svCol95B - 40, r.Height), warn ? 0xFF800000 : ink, false, TextAlignment.Trailing);
        x += _svCol95B;
        _ui.Text95(SvFit95(e.Signal, _svCol95C - 6), new RectangleF(x + 3, r.Y, _svCol95C - 4, r.Height), ink);
        x += _svCol95C;
        float tw = MathF.Min(r.Right - x - 4, 200);
        if (tw > 8) _ui.Text95(SvFit95(e.Status, tw), new RectangleF(x + 3, r.Y, tw, r.Height), e.StLv == StatLevel.Bad ? 0xFF800000 : ink);
        // its battery's time left after the status, where it fits whole ("OK  ~2h")
        if (e.LeftShort.Length > 0 && tw > 8)
        {
            float stw = _ui.Width95(Lang.T(e.Status)), lw = _ui.Width95(e.LeftShort);
            if (stw + 8 + lw <= tw) _ui.Text95(e.LeftShort, new RectangleF(x + 3 + stw + 8, r.Y, lw + 2, r.Height), Gry95);
        }
    }

    bool SvArmed95() => _svArmed >= 0 && Clock.Now - _svArmAt <= SvArmLen;

    // the status line: what is asked ("Click Full Reset again to reset" - "... the left leg"), counted ("Full reset in 3 s"), the step
    // mounting's phase, else (roll: the Body side's pose on a side) to lie on the back, (lying) the hint, the last reset ("Yaw reset 12 min
    // ago"), how many are connected - the forms longest first: the first that fits is shown (SvFirstFit95)
    string[] SvStatus95(PanelData d, bool roll = false)
    {
        if (_svAskLang != Lang.Version) { _svIn95.Clear(); Array.Clear(_svAsk95); _svRoll95 = null; _svAskLang = Lang.Version; }
        if (SvArmed95())
        {
            int g = Math.Clamp(_svArmGroup, 0, SlimeGroups.Count - 1), i = _svArmed * SlimeGroups.Count + g;
            return _svAsk95[i] ??= g == SlimeGroups.All
                ? new[] { Lang.F(SvClickGroup[g], Lang.T(SvResetNames[_svArmed])), Lang.T("Click again to reset"), Lang.T(SvAskGroup[g]) }
                : new[] { Lang.F(SvClickGroup[g], Lang.T(SvResetNames[_svArmed])), Lang.T(SvAskGroup[g]) };
        }
        var s = d.SlimeVr;
        if (s != null && s.ResetKind is >= 0 and <= 2 && s.ResetState == 0)
        {
            if (s.ResetKind == 2 && SvStep(d)) return SvOne(Lang.T(GuidePhases[Math.Clamp(s.ResetPhase, 0, 4)]));
            int left = (int)Math.Ceiling(s.ResetLeftMs / 1000.0 - (Clock.Now - s.ResetAt));
            if (left > 0)
            {
                if (!_svIn95.TryGetValue((s.ResetKind, left), out var t))
                    for (int i = left; i >= 1; i--)                // (the rest of the countdown with it)
                        if (!_svIn95.ContainsKey((s.ResetKind, i))) _svIn95[(s.ResetKind, i)] = new[] { Lang.F("{0} in {1} s", Lang.T(SvResetNames[s.ResetKind]), i), SvSecs(i) };
                return _svIn95[(s.ResetKind, left)];
            }
        }
        if (roll) return _svRoll95 ??= Array.ConvertAll(SvRollHints, Lang.T);
        if (SvLying(d)) return SvOne(Lang.T(LieHint));
        if (_svPlanShort && _svRows.Count > 0) return _svPlanLines;       // (a tracker that would not last the session: WristSlimeCharge.cs)
        if (_svRows.Count > 0 && SvLast(d) is { } last) return SvOne(last);
        return _svRows.Count > 0 ? _svOfN95 : SvOne(Lang.T(_svMsg ?? "No trackers"));
    }

    // a text (translated) as the status line's one form (kept)
    readonly Dictionary<string, string[]> _svOnes = new();
    string[] SvOne(string s)
    {
        if (_svOnes.TryGetValue(s, out var a)) return a;
        if (_svOnes.Count > 128) _svOnes.Clear();
        return _svOnes[s] = new[] { s };
    }

    readonly string[][] _svAsk95 = new string[3 * SlimeGroups.Count][];
    string[] _svRoll95;                        // SvRollHints in the language picked
    readonly Dictionary<(int, int), string[]> _svIn95 = new();
    int _svAskLang = -1;

    // ---- --snapshot's hooks ----

    public int SlimeShown(PanelData d) { SvNow(d); return _svRows.Count; }
    public string SlimeRow(PanelData d, int i) { SvNow(d); return i < _svRows.Count ? $"{_svRows[i].Name} {_svRows[i].Value} {_svRows[i].Signal} {_svRows[i].Status}" : null; }
    public string SlimeLowest(PanelData d) { SvNow(d); return _svLow >= 0 ? _svRows[_svLow].Pct : "–"; }
    public string SlimeMessage(PanelData d) { SvNow(d); return _svMsg; }

    // the lying hints drawn so far (face or opened, any style); where the face's Yaw reset strip / button is (null: none drawn)
    public int SlimeHints => _svHints;
    public System.Numerics.Vector2? SlimeLiePoint(PanelData d)
    {
        RectangleF? at = null;
        _ui.HitSpy = (k, r) => { if (at == null && k.StartsWith("wsvl", StringComparison.Ordinal)) at = r; };
        try { Draw(d); }
        finally { _ui.HitSpy = null; }
        if (at is not { } a) return null;
        float s = Theme.Classic ? 2 : 1;
        return new System.Numerics.Vector2((a.X + a.Width / 2) * s, (a.Y + a.Height / 2) * s);
    }
}
