using System;
using System.Drawing;
using System.Globalization;
using Vortice.Direct2D1;
using Vortice.DirectWrite;
using T = Orbit.TerminalSkin;

namespace Orbit;

// The printer widget ("printer": Sys/BambuLink.cs; Erik 11-28 "3D-nyomtató widget" - his Bambu Lab A1 mini): how far the print is, how
// long it still takes, the layer, the temperatures, a finished / failed / paused print; the printer's camera where there is room. 1x1:
// the percent big and the time left; 2x1: the time it will be ready in the caption row, the print's name beside the percent, a line
// filling along the bottom; 2x2: the camera's picture filling the card (its words over a fade), without a picture the print's lines.
// A tap opens it: the picture (a tap on it: the whole card), the percent, the stage, the name, the time left and when it will be ready,
// the layer, the line, the nozzle's and the bed's temperatures, the filament, an error or HMS code, the cards' switch. Not set up yet:
// what to do (the access code is typed in the desktop window's watch editor - SettingsView.Printer.cs). Modern (Cyber through the same
// helpers); the retro styles: a window of lines with a progress bar, the picture in a sunken box (XP, 7 and the Mac in their frames);
// the Terminal's `bambu status`.
// The texts are made when the printer's words change (PrinterReport.TextSeq - not for a camera frame) or the language does: a frame at
// rest makes nothing; a new picture is one bitmap.
public sealed partial class WristPanel
{
    public const string PrinterKindIcon = "";      // Segoe's Print: the widget in the editor's palette
    static readonly string[] CapPrinter = { "3D printer", "Printer" };
    int _prSeen = int.MinValue;
    bool _prZoom;                                        // the opened view's picture over the whole card
    ID2D1Bitmap _prBmp;
    int _prBmpSeq = int.MinValue;

    // the app: when the printer's picture was last in view (its camera runs while it is: OrbitApp.Printer.cs)
    public double PrinterCameraAt { get; private set; } = double.NegativeInfinity;

    sealed class PrinterText
    {
        public int TextSeq = int.MinValue, Lang = -1;
        public bool HadReport;
        public PrinterReport R;
        public StatLevel Level;
        public bool Live, Faint, Good;              // printing (the accent); nothing going on; a finished print (Ok)
        public float Frac = -1;                     // the print's part done (-1: no line)
        public string Value, Unit, Value95, Status, Hint, Job, Left, LeftShort, Ready, ReadyShort, Layer, Nozzle, Bed, Filament, FilamentLine, Footer,
            Problem, Head95, Head95Row, TBig, TCap, Camera, NozzleV, BedV, NozzleCap, BedCap, Took;
        public string[] Note = new string[2];
        public string[] Right = new string[2];      // the caption row's right (its short form second)
        public string[] Caps = new string[2];
        public string[] TLines = new string[4];
        public uint[] TInk = new uint[4];
    }
    readonly PrinterText _prt = new();

    // a print's time: "1 h 12 min", "12 min", "< 1 min" (the cards' too)
    public static string PrinterDuration(int min) =>
        min < 1 ? Lang.T("< 1 min") : min < 60 ? Lang.F("{0} min", min) : Lang.F("{0} h {1:00} min", min / 60, min % 60);

    static string Deg(double v) => double.IsFinite(v) ? Math.Round(v).ToString(CultureInfo.CurrentCulture) + "°" : "–";

    static string PrTemp(double now, double target) =>
        !double.IsFinite(now) ? "–" : double.IsFinite(target) && target > 0 ? Deg(now) + " / " + Deg(target) : Deg(now);

    // the short word of a print getting ready (its stage)
    static string PrepWord(int stage) => stage switch
    {
        1 => "Leveling", 2 or 7 => "Heating", 13 => "Homing", 14 => "Cleaning", 8 or 19 or 25 => "Calibrating", 9 => "Scanning",
        22 => "Unloading", 24 => "Loading", _ => "Starting",
    };

    // the texts of these words of the printer's (made again only when they or the language change)
    PrinterText PrinterTexts(PanelData d)
    {
        var r = d.Printer;
        var t = _prt;
        int ts = r?.TextSeq ?? int.MinValue + 1;
        if (ts == t.TextSeq && t.Lang == Lang.Version && t.HadReport == (r != null)) { t.R = r; return t; }
        (t.TextSeq, t.Lang, t.HadReport, t.R) = (ts, Lang.Version, r != null, r);
        var st = r?.State ?? PrinterState.Unknown;
        int pct = r?.Percent ?? -1, left = r?.Remaining ?? -1;
        bool printing = st is PrinterState.Printing or PrinterState.Preparing or PrinterState.Paused;
        t.Live = st is PrinterState.Printing or PrinterState.Preparing;
        t.Good = st == PrinterState.Finished;
        t.Faint = st is PrinterState.Unknown or PrinterState.NoPrinter or PrinterState.Connecting or PrinterState.Offline or PrinterState.Idle;
        t.Level = st switch
        {
            PrinterState.Failed => StatLevel.Bad,
            PrinterState.Paused or PrinterState.Refused or PrinterState.NoCode => StatLevel.Warn,
            _ => StatLevel.Ok,
        };
        t.Frac = printing && pct >= 0 ? pct / 100f : st == PrinterState.Finished ? 1 : -1;
        (t.Caps[0], t.Caps[1]) = r?.Model is { Length: > 0 } m && m != "Bambu Lab" ? (m, CapPrinter[1]) : (CapPrinter[0], CapPrinter[1]);
        // the big word: the percent while it prints
        (t.Value, t.Unit) = st switch
        {
            PrinterState.Printing when pct >= 0 => (pct.ToString(CultureInfo.CurrentCulture), "%"),
            PrinterState.Printing => (Lang.T("Printing"), null),
            PrinterState.Preparing => (Lang.T(PrepWord(r.Stage)), null),
            PrinterState.Paused => (Lang.T("Paused"), null),
            PrinterState.Finished => (Lang.C("printer", "Done"), null),
            PrinterState.Failed => (Lang.T("Failed"), null),
            PrinterState.Cancelled => (Lang.T("Cancelled"), null),
            PrinterState.Idle => (Lang.T("Idle"), null),
            PrinterState.Offline => (Lang.T("Offline"), null),
            PrinterState.NoCode => (Lang.T("Set up"), null),
            PrinterState.Refused => (Lang.T("Refused"), null),
            _ => ("–", null),
        };
        t.Value95 = t.Unit != null ? t.Value + t.Unit : t.Value;
        t.Job = r?.Job;
        t.Left = printing && left >= 0 ? Lang.F("{0} left", PrinterDuration(left)) : null;
        t.LeftShort = printing && left >= 0 ? PrinterDuration(left) : null;
        t.Ready = printing && st != PrinterState.Paused && r.ReadyAt != DateTime.MinValue ? Lang.F("Ready at {0}", When(r.ReadyAt)) : null;
        t.ReadyShort = printing && st != PrinterState.Paused && r.ReadyAt != DateTime.MinValue ? When(r.ReadyAt) : null;
        t.Layer = r != null && r.Layer >= 0 && r.Layers > 0 && printing ? Lang.F("Layer {0} / {1}", r.Layer, r.Layers) : null;
        t.Nozzle = r != null && double.IsFinite(r.Nozzle) ? Lang.F("Nozzle {0}", PrTemp(r.Nozzle, r.NozzleTarget)) : null;
        t.Bed = r != null && double.IsFinite(r.Bed) ? Lang.F("Bed {0}", PrTemp(r.Bed, r.BedTarget)) : null;
        t.NozzleV = r != null && double.IsFinite(r.Nozzle) ? PrTemp(r.Nozzle, r.NozzleTarget) : null;
        t.BedV = r != null && double.IsFinite(r.Bed) ? PrTemp(r.Bed, r.BedTarget) : null;
        (t.NozzleCap, t.BedCap) = (Upper(Lang.C("printer", "Nozzle")), Upper(Lang.C("printer", "Bed")));      // ("Bed" alone is a layout's)
        t.Filament = r?.FilamentType;
        t.FilamentLine = t.Filament != null ? Lang.F("{0} filament", t.Filament) : null;
        string stage = r != null ? BambuLink.StageName(r.Stage) : null;
        string err = r != null && r.Error != 0 && st is PrinterState.Failed or PrinterState.Paused ? Lang.F("Error {0}", BambuLink.ErrorText(r.Error)) : null;
        t.Problem = err ?? (r?.HmsCode != null && st >= PrinterState.Idle ? Lang.F("HMS {0}", r.HmsCode) : null);
        // what it means, short (the 1x1's note) and long
        string done = r != null && r.Ended != DateTime.MinValue ? Lang.F("at {0}", When(r.Ended)) : null;
        t.Took = st == PrinterState.Finished && r.Started != DateTime.MinValue && r.Ended > r.Started && !r.StartGuessed
            ? Lang.F("Took {0}", PrinterDuration((int)Math.Round((r.Ended - r.Started).TotalMinutes))) : null;
        (t.Note[0], t.Note[1]) = st switch
        {
            PrinterState.Printing => (t.Left ?? t.Job ?? Lang.T("Printing"), t.LeftShort ?? t.Job ?? Lang.T("Printing")),
            PrinterState.Preparing => (stage != null ? Lang.T(stage) : t.Job ?? Lang.T("Getting ready"), t.Job ?? Lang.T("Getting ready")),
            PrinterState.Paused => (stage != null ? Lang.T(stage) : pct >= 0 ? Lang.F("At {0}%", pct) : Lang.T("See the printer"),
                pct >= 0 ? Lang.F("At {0}%", pct) : Lang.T("See the printer")),
            PrinterState.Finished => (t.Job ?? done ?? Lang.T("Take it off the plate"), t.Job ?? Lang.T("Take it off")),
            PrinterState.Failed => (err ?? t.Job ?? Lang.T("See the printer"), err != null ? Lang.T("Error") : Lang.T("See the printer")),
            PrinterState.Cancelled => (t.Job ?? Lang.T("Stopped"), t.Job ?? Lang.T("Stopped")),
            PrinterState.Idle => (r?.Model ?? Lang.T("Ready to print"), r?.Model ?? Lang.T("Ready")),
            PrinterState.Offline => (Lang.T("Not answering"), Lang.T("No answer")),
            PrinterState.NoCode => (Lang.T("Access code needed"), Lang.T("Access code")),
            PrinterState.Refused => (r?.PinChanged == true ? Lang.T("Another printer?") : Lang.T("Check the code"), Lang.T("Check the code")),
            PrinterState.Connecting => (Lang.T("Connecting..."), Lang.T("Connecting...")),
            PrinterState.NoPrinter => (Lang.T("No printer found"), Lang.T("No printer")),
            _ => (Lang.T("Looking..."), Lang.T("Looking...")),
        };
        (t.Right[0], t.Right[1]) = st switch
        {
            PrinterState.Printing or PrinterState.Preparing when t.Ready != null => (t.Ready, t.ReadyShort),
            PrinterState.Paused when t.LeftShort != null => (t.Left, t.LeftShort),
            PrinterState.Finished or PrinterState.Failed or PrinterState.Cancelled when done != null => (done, When(r.Ended)),
            _ => (null, null),
        };
        t.Status = st switch
        {
            PrinterState.Printing => t.Layer ?? Lang.T("Printing"),
            PrinterState.Preparing => stage != null ? Lang.T(stage) : Lang.T("Getting ready"),
            PrinterState.Paused => stage != null && r.Stage != 16 ? Lang.T(stage) : Lang.T("Paused on the printer"),
            PrinterState.Finished => done != null ? Lang.F("Finished {0}", done) : Lang.T("Finished"),
            PrinterState.Failed => Lang.T("The print failed"),
            PrinterState.Cancelled => Lang.T("The print was cancelled"),
            PrinterState.Idle => Lang.T("Ready to print"),
            PrinterState.Offline => Lang.T("The printer does not answer"),
            PrinterState.NoCode => Lang.T("Access code needed"),
            PrinterState.Refused => Lang.T(r?.PinChanged == true ? "Not the printer remembered" : "The access code was refused"),
            PrinterState.Connecting => Lang.T("Connecting..."),
            PrinterState.NoPrinter => Lang.T("No printer found"),
            _ => Lang.T("Looking for the printer..."),
        };
        t.Hint = st switch
        {
            PrinterState.NoCode => Lang.T("Type its access code in the desktop window: the watch editor, this widget. The printer shows it in Settings > Network."),
            PrinterState.Refused when r?.PinChanged == true => Lang.T("This printer's certificate is not the one Orbit remembers. Reset or replaced it? Type its access code again in the desktop window."),
            PrinterState.Refused => Lang.T("Check the code on the printer (Settings > Network) and type it again in the desktop window. Some firmware lets other apps in only with LAN Only Mode and Developer Mode on."),
            PrinterState.Offline => Lang.T("Is it on, and on this network?"),
            PrinterState.NoPrinter => Lang.T("No Bambu Lab printer announced itself on this network. Is it on, and on the same network as this PC?"),
            PrinterState.Unknown => Lang.T("Printers announce themselves every few seconds."),
            PrinterState.Finished => Lang.T("Take it off the plate."),
            PrinterState.Failed or PrinterState.Paused => Lang.T("See the printer's screen or Bambu Handy."),
            _ => null,
        };
        // the line under the opened view: the printer, its address, its Wi-Fi
        t.Footer = r?.Model == null ? null : r.Ip == null ? r.Model : r.Signal > -200 && r.Signal < 0 ? Lang.F("{0} · {1} · Wi-Fi {2} dBm", r.Model, r.Ip, r.Signal)
            : Lang.F("{0} · {1}", r.Model, r.Ip);
        t.Camera = (r?.Camera ?? PrinterCamera.Off) switch
        {
            PrinterCamera.Connecting => Lang.T("Connecting..."),
            PrinterCamera.NoPicture => Lang.T("No picture: is the camera's LAN liveview on?"),
            PrinterCamera.Failed => Lang.T("The camera does not answer"),
            PrinterCamera.Unsupported => Lang.T("This printer's camera is not supported"),
            _ => st >= PrinterState.Idle ? Lang.T("Connecting...") : null,
        };
        t.Head95 = Lang.F("Status: {0}", t.Value95);
        t.Head95Row = t.Unit != null && t.LeftShort != null ? t.Value95 + "  " + t.LeftShort : t.Value95;
        // the Terminal's `bambu status` (a 1x1's width: 6 cells): its big word the language's when it fits; else words of its own that no line
        // of the language's table has (the Terminal's text goes through the table: PRINT would come back NYOMTATÁS, cut every frame)
        string up = t.Value95.ToUpper(CultureInfo.CurrentCulture);
        t.TBig = t.Value == "–" ? "--" : up.Length <= 6 ? up : st switch
        {
            PrinterState.Printing => "PRN", PrinterState.Preparing => "PREP", PrinterState.Paused => "PAUSE", PrinterState.Finished => "DONE",
            PrinterState.Failed => "FAIL", PrinterState.Cancelled => "STOP", PrinterState.Offline => "OFF", PrinterState.NoCode => "SETUP",
            PrinterState.Refused => "DENIED", _ => up[..6],
        };
        // (under a 1x1's big percent: what fits its 6 cells whole - a cut one would be cut again every frame)
        t.TCap = st == PrinterState.Printing && left >= 0 ? (left < 1 ? "<1M" : left < 60 ? left.ToString(CultureInfo.InvariantCulture) + "M"
            : (left / 60).ToString(CultureInfo.InvariantCulture) + "H" + (left % 60).ToString("00", CultureInfo.InvariantCulture)) : "BAMBU";
        t.TLines[0] = t.Unit != null ? Lang.F("{0}% · {1}", t.Value, t.LeftShort ?? "") : t.Value;
        t.TInk[0] = t.Level == StatLevel.Ok ? (t.Faint ? T.DIM : T.INK) : T.HOT;
        t.TLines[1] = t.Job ?? t.Note[1];
        t.TInk[1] = T.MID;
        t.TLines[2] = t.Layer ?? t.Ready ?? "";
        t.TInk[2] = T.DIM;
        t.TLines[3] = r != null && double.IsFinite(r.Nozzle) ? Lang.F("N {0} B {1}", Deg(r.Nozzle), Deg(r.Bed)) : t.Problem ?? "";
        t.TInk[3] = t.Problem != null && t.Level != StatLevel.Ok ? T.HOT : T.DIM;
        if (t.TLines[0].EndsWith(" · ", StringComparison.Ordinal)) t.TLines[0] = t.TLines[0][..^3];
        return t;
    }

    // every Update: new words (redrawn when a printer widget or its opened view is there), a new picture (only where it shows); the
    // picture in view (the app runs the camera)
    bool PrinterChanged(PanelData d)
    {
        bool shown = Alpha > 0.02f && PrinterPictureShown();
        if (shown) PrinterCameraAt = Clock.Now;
        var r = d.Printer;
        int s = r == null ? int.MinValue + 1 : r.Seq;
        if (s == _prSeen) return false;
        int old = _prSeen;
        _prSeen = s;
        if (C.Face != "custom") return false;
        if (DetailIs("printer")) return true;
        if (!HasWidget(BambuLink.Kind)) return false;
        // only a new frame: redrawn only where the picture shows
        return r == null || r.TextSeq != _prDrawnText || shown || old == int.MinValue;
    }

    int _prDrawnText = int.MinValue;

    // the picture is on the page in view: the opened view's, a 2x2 card's (not the Terminal's: no picture there)
    bool PrinterPictureShown()
    {
        if (C.Face != "custom" || Theme.Classic && Theme.Retro == RetroStyle.Terminal) return false;
        if (DetailIs("printer")) return true;
        if (_open != null || Theme.Classic) return false;          // (a retro card keeps its lines: the picture is its opened view's)
        var list = WatchPages.Widgets(C, CurPage);
        if (list == null) return false;
        foreach (var w in list) if (w?.Type == BambuLink.Kind && w.W >= 2 && w.H >= 2) return true;
        return false;
    }

    // the newest picture as a bitmap (made again only for a new frame)
    ID2D1Bitmap PrinterBitmap(PrinterReport r)
    {
        if (r?.Frame == null || r.FrameW <= 0 || r.FrameH <= 0 || r.Frame.Length < r.FrameW * r.FrameH) return null;
        if (_prBmp == null || r.FrameSeq != _prBmpSeq)
        {
            _prBmp?.Dispose();
            _prBmp = _p.CreateBitmap(r.Frame, r.FrameW, r.FrameH);
            _prBmpSeq = r.FrameSeq;
        }
        return _prBmp;
    }

    void PrinterDispose()
    {
        _prBmp?.Dispose();
        (_prBmp, _prBmpSeq) = (null, int.MinValue);
    }

    // its cards' switch (the opened view's): on unless switched off (PrinterConfig.Alerts)
    bool PrinterAlertsOn => BambuLink.AlertsOn(_cfg.Data);

    void SetPrinterAlerts(bool on)
    {
        (_cfg.Data.Printer ??= new PrinterConfig()).Alerts = on;
        _cfg.MarkDirty();
        _dirty = true;
    }

    // --snapshot's hooks: what the widget writes as its value; the opened view's status line; the picture zoomed
    public string PrinterShown(PanelData d) => PrinterTexts(d).Value95;
    public string PrinterStatusShown(PanelData d) => PrinterTexts(d).Status;
    internal void PrinterZoomForTest(bool on) => _prZoom = on;

    // the word's colour: printing = the accent; a finished print Ok; a level's colour; nothing going on: faint
    uint PrinterInk(PrinterText t) =>
        t.Faint ? (Theme.Cyber ? CyberHud.Faint : Bento.Faint)
        : t.Live ? (Theme.Cyber ? CyC : Bento.Cur.AccentText)
        : t.Good ? (Theme.Cyber ? CyC : Bento.Ok)
        : Theme.Cyber ? (t.Level == StatLevel.Ok ? CyW : t.Level == StatLevel.Warn ? CyY : CyR) : Bento.Level(t.Level, Bento.Text);

    uint PrinterBar(PrinterText t) =>
        Theme.Cyber ? (t.Level == StatLevel.Ok ? CyC : t.Level == StatLevel.Warn ? CyY : CyR)
        : t.Level != StatLevel.Ok ? Bento.Level(t.Level, RoleColor("printer")) : t.Good ? Bento.Ok : RoleColor("printer");

    uint PrinterWarnInk => Theme.Cyber ? CyR : Readable(Bento.Level(StatLevel.Warn, Bento.Text), 0, true);
    uint PrinterGrey => Theme.Cyber ? Sub : ReadableSub();

    // ================= Modern (and Cyber, through the same helpers) =================

    void PrinterOrbit(RectangleF r, WatchWidget w, PanelData d, int id)
    {
        var t = PrinterTexts(d);
        _prDrawnText = t.TextSeq;
        uint vc = PrinterInk(t);
        float pad = PadX(r), x = r.X + pad, iw = r.Width - 2 * pad;
        if (w.W == 1 && w.H == 1)
        {
            Caption(r, iw, t.Caps, t.Level);
            ValueUnit(x, r.Y + SBase, iw, t.Value, t.Unit, Hero, 20, vc);
            Note(x, r.Y + NoteBase, iw, t.Note);
            return;
        }
        if (w.H < 2)
        {
            // when it will be ready at the caption row's right; the print's name beside the percent; the line along the bottom
            CaptionRow(r, t.Right[0], t.Caps, t.Level, t.Right[1]);
            float vw = ValueUnit(x, r.Y + MBase, iw * 0.55f, t.Value, t.Unit, _big ? 52 : 40, 24, vc);
            float nx = x + vw + 12, nw = r.Right - pad - nx;
            string note = t.Job != null && t.Unit != null ? t.Job : t.Note[0];
            if (nw > 30 && note != null) TextAt(PhotoCut(note, nw, SmallText), nx, r.Y + MBase, nw + 2, PrinterGrey, SmallText, FontWeight.SemiBold);
            if (t.Frac >= 0) Meter(new RectangleF(x, r.Bottom - 17, iw, 6), t.Frac, PrinterBar(t), Ui.Id("wpr", id));
            return;
        }
        var bmp = PrinterBitmap(t.R);
        if (bmp != null) { PrinterPictureCard(r, w, t, bmp, id); return; }
        // tall, no picture: the percent, then the print's lines; the line along the bottom
        CaptionRow(r, t.Right[0], t.Caps, t.Level, t.Right[1]);
        ValueUnit(x, r.Y + MBase, iw, t.Value, t.Unit, _big ? 52 : 40, 24, vc);
        float step = _big ? 26 : 22, y = r.Y + MBase + (_big ? 32 : 28), bottom = r.Bottom - (t.Frac >= 0 ? 26 : 10);
        uint text = Theme.Cyber ? CyW : Bento.Text;
        bool printing = t.R?.Active == true;
        Line(printing ? t.Job : t.Note[0], text, FontWeight.SemiBold);
        if (printing)
        {
            Line(t.Left, PrinterGrey, FontWeight.Normal);
            Line(t.Layer, PrinterGrey, FontWeight.Normal);
            Line(t.Nozzle, PrinterGrey, FontWeight.Normal);
        }
        else
        {
            Line(t.Problem ?? t.Took, t.Problem != null ? PrinterWarnInk : PrinterGrey, FontWeight.Normal);
            Line(t.R?.State >= PrinterState.Idle && t.Took == null ? t.Nozzle : null, PrinterGrey, FontWeight.Normal);
        }
        if (t.Frac >= 0) Meter(new RectangleF(x, r.Bottom - 17, iw, 6), t.Frac, PrinterBar(t), Ui.Id("wpr", id));

        void Line(string s, uint c, FontWeight wt)
        {
            if (string.IsNullOrEmpty(s) || y > bottom) return;
            TextAt(PhotoCut(s, iw, SmallText, wt), x, y, iw + 2, c, SmallText, wt);
            y += step;
        }
    }

    // a 2x2 with the camera's picture: the picture fills the card, a fade at the top for the caption and one at the bottom for the
    // percent, the time left beside it and the line
    void PrinterPictureCard(RectangleF r, WatchWidget w, PrinterText t, ID2D1Bitmap bmp, int id)
    {
        var p = t.R;
        _p.PushRoundedClip(r, CardRadius);
        _p.ImagePart(bmp, r, PhotoCover(p.FrameW, p.FrameH, r));
        _p.FillGradient(new RectangleF(r.X, r.Y, r.Width, 46), 0x80000000, 0x00000000, 0f, 90f);
        _p.FillGradient(new RectangleF(r.X, r.Y + r.Height * 0.45f, r.Width, r.Height * 0.55f + 1), 0x00000000, 0x30000000, 0xD0000000, 0, 90);
        if (p.Camera != PrinterCamera.Live) _p.Fill(r, 0x50000000);           // a picture kept while the camera comes back
        _p.PopRoundedClip();
        float pad = PadX(r), x = r.X + pad, iw = r.Width - 2 * pad;
        CapText(Upper(t.Caps[0]), x, r.Y + CapBase, iw, 0xD0FFFFFF);
        float by = r.Bottom - (t.Frac >= 0 ? 26 : 16);
        uint vc = t.Level == StatLevel.Ok ? 0xFFFFFFFF : Theme.Cyber ? (t.Level == StatLevel.Warn ? CyY : CyR) : Bento.Level(t.Level, 0xFFFFFFFF);
        float vw = ValueUnit(x, by, iw * 0.6f, t.Value, t.Unit, _big ? 52 : 40, 24, vc);
        string note = t.Unit != null ? t.LeftShort : t.Note[1];
        float nx = x + vw + 10, nw = r.Right - pad - nx;
        if (note != null && nw > 24) TextAt(PhotoCut(note, nw, SmallText), nx, by, nw + 2, 0xE0FFFFFF, SmallText, FontWeight.SemiBold);
        if (t.Frac >= 0)
        {
            var bar = new RectangleF(x, r.Bottom - 14, iw, 4);
            float f = _ui.Spring(Ui.Id("wprp", id), Math.Clamp(t.Frac, 0, 1), 140, 20, 0.08f) * IntroFill();
            _p.Fill(bar, 0x40FFFFFF, 2);
            if (f > 0.002f) _p.Fill(new RectangleF(bar.X, bar.Y, MathF.Max(4, bar.Width * MathF.Min(f, 1)), 4), Theme.Cyber ? CyC : 0xFFFFFFFF, 2);
        }
        _p.Stroke(RectangleF.Inflate(r, -0.6f, -0.6f), 0x1AFFFFFF, Bento.EdgeWidth, CardRadius - 0.6f);
        (_halo, _haloCard) = (0, RectangleF.Empty);
    }

    // the picture in a box of the opened view's (or its placeholder: the camera's glyph and what it does)
    void PrinterPictureBox(RectangleF box, PrinterText t, float radius)
    {
        var bmp = PrinterBitmap(t.R);
        bool cy = Theme.Cyber;
        if (bmp != null)
        {
            _p.PushRoundedClip(box, radius);
            _p.ImagePart(bmp, box, PhotoCover(t.R.FrameW, t.R.FrameH, box));
            if (t.R.Camera != PrinterCamera.Live) _p.Fill(box, 0x50000000);
            _p.PopRoundedClip();
            return;
        }
        _p.Fill(box, cy ? CyberHud.Card2 : Bento.Tile, radius);
        _p.Icon("", new RectangleF(box.X, box.Y + box.Height / 2 - 34, box.Width, 40), cy ? CyberHud.Faint : Bento.Faint, 30);
        if (t.Camera != null)
            _p.Text(t.Camera, new RectangleF(box.X + 12, box.Y + box.Height / 2 + 10, box.Width - 24, 44), cy ? Sub : Bento.Faint, SmallText,
                FontWeight.Normal, TextAlignment.Center, ParagraphAlignment.Near, null, true);
    }

    // E: the opened card. Its heading is DrawDetail's. Left: the picture (a tap: over the whole card, a tap there: back), the temperatures
    // and the filament under it; right: the percent big, the stage or the layer, the name, the time left and when it will be ready, the
    // line; along the bottom the printer, its address and its Wi-Fi (an error or HMS code in its place). Not set up / not answering:
    // what it means in place of the print. The cards' switch at the top right.
    void PrinterDetail(RectangleF c, PanelData d)
    {
        var t = PrinterTexts(d);
        bool cy = Theme.Cyber;
        uint text = cy ? CyW : Bento.Text;
        bool can = t.R?.State >= PrinterState.Idle;
        if (_prZoom && (!can || PrinterBitmap(t.R) == null)) _prZoom = false;
        if (_prZoom)
        {
            // the picture over the card, the percent and the time left over its fade; a tap anywhere on it: back
            var box = new RectangleF(c.X - 8, c.Y - 4, c.Width + 16, c.Height + 8);
            var bmp = PrinterBitmap(t.R);
            _p.PushRoundedClip(box, CardRadius);
            _p.ImagePart(bmp, box, PhotoCover(t.R.FrameW, t.R.FrameH, box));
            _p.FillGradient(new RectangleF(box.X, box.Bottom - 90, box.Width, 91), 0x00000000, 0xC0000000, 0f, 90f);
            _p.PopRoundedClip();
            float vw = ValueUnit(box.X + 18, box.Bottom - 22, box.Width * 0.4f, t.Value, t.Unit, 40, 24, 0xFFFFFFFF);
            string s = t.Left ?? t.Status;
            if (s != null) TextAt(PhotoCut(s, box.Width - vw - 48, SmallText), box.X + 18 + vw + 12, box.Bottom - 22, box.Width - vw - 46, 0xE0FFFFFF,
                SmallText, FontWeight.SemiBold);
            if (_ui.Clickable("wdprz", box, out _, out _)) { _prZoom = false; _dirty = true; }
            return;
        }
        bool on = PrinterAlertsOn;
        const float aw = 124;
        if (Press("wdpral", new RectangleF(c.Right - aw, c.Y - 4, aw, 36), "", "Alerts", on, true, 18)) SetPrinterAlerts(!on);
        float lw = MathF.Floor(c.Width * 0.5f), ph = MathF.Floor(lw * 9 / 16), rx = c.X + lw + 22, rw = c.Right - rx;
        // the picture, and under it the temperatures and the filament
        var pic = new RectangleF(c.X, c.Y, lw, ph);
        PrinterPictureBox(pic, t, cy ? 0 : 14);
        if (can && PrinterBitmap(t.R) != null && _ui.Clickable("wdprpic", pic, out _, out _)) { _prZoom = true; _dirty = true; }
        // under the picture: the nozzle's and the bed's temperatures (now / set), the filament under them
        float ty = c.Y + ph + 16;
        if (can)
        {
            float half = MathF.Floor(lw / 2);
            if (t.NozzleV != null)
            {
                CapText(t.NozzleCap, c.X, ty + 14, half - 8, Sub);
                TextAt(PhotoCut(t.NozzleV, half - 8, 20), c.X, ty + 42, half - 6, text, 20, FontWeight.SemiBold);
            }
            if (t.BedV != null)
            {
                CapText(t.BedCap, c.X + half, ty + 14, lw - half, Sub);
                TextAt(PhotoCut(t.BedV, lw - half, 20), c.X + half, ty + 42, lw - half + 2, text, 20, FontWeight.SemiBold);
            }
            if (t.FilamentLine != null || t.R.Filament >> 24 != 0)
            {
                float fx = c.X, fy = ty + 74;
                if (t.R.Filament >> 24 != 0)
                {
                    _p.Fill(new RectangleF(fx, fy - 13, 16, 16), t.R.Filament | 0xFF000000, 8);
                    _p.Stroke(new RectangleF(fx + 0.5f, fy - 12.5f, 15, 15), 0x40FFFFFF, 1, 7.5f);
                    fx += 24;
                }
                if (t.FilamentLine != null) TextAt(PhotoCut(t.FilamentLine, c.X + lw - fx, SmallText, FontWeight.Normal), fx, fy, c.X + lw - fx + 2, Sub,
                    SmallText, FontWeight.Normal);
            }
        }
        // the right, under the cards' switch: the percent big (a word smaller), the stage / the layer; the print's name, its time, the line
        float vy = c.Y + 92;
        ValueUnit(rx, vy, rw, t.Value, t.Unit, t.Unit != null ? 58 : 40, 26, PrinterInk(t));
        TextAt(PhotoCut(t.Status, rw, 20), rx, vy + 30, rw + 2, t.Level == StatLevel.Ok ? text : PrinterInk(t), 20, FontWeight.SemiBold);
        float y = vy + 60;
        if (t.R?.Active == true || t.R?.State is PrinterState.Finished or PrinterState.Failed or PrinterState.Cancelled)
        {
            if (t.Job != null) { TextAt(PhotoCut(t.Job, rw, SmallText), rx, y, rw + 2, text, SmallText, FontWeight.SemiBold); y += 26; }
            if ((t.Left ?? t.Took) is { } lt) { TextAt(PhotoCut(lt, rw, SmallText, FontWeight.Normal), rx, y, rw + 2, Sub, SmallText, FontWeight.Normal); y += 24; }
            if (t.Ready != null) { TextAt(PhotoCut(t.Ready, rw, SmallText, FontWeight.Normal), rx, y, rw + 2, Sub, SmallText, FontWeight.Normal); y += 24; }
            if (t.Frac >= 0) Meter(new RectangleF(rx, y + 2, rw, 8), t.Frac, PrinterBar(t), "wdprm");
            y += 22;
        }
        if (t.Hint != null)
            _p.Text(t.Hint, new RectangleF(rx, y - 16, rw, MathF.Max(24, c.Bottom - 30 - (y - 16))), Sub, SmallText, FontWeight.Normal,
                TextAlignment.Leading, ParagraphAlignment.Near, null, true);
        // along the bottom: an error / HMS code, else the printer itself
        string foot = t.Problem ?? t.Footer;
        if (foot != null) TextAt(PhotoCut(foot, c.Width, SmallText, FontWeight.Normal), c.X, c.Bottom - 2, c.Width + 2, t.Problem != null ? PrinterWarnInk : Sub,
            SmallText, FontWeight.Normal);
    }

    // ================= the retro styles: a window of lines (95; XP, 7 and the Mac in their skins) =================

    // c: the window's inside. light: 7's glass (white words)
    void Printer95(RectangleF c, PanelData d, WatchWidget w, bool light = false)
    {
        var t = PrinterTexts(d);
        _prDrawnText = t.TextSeq;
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
            // one row: the word and its note, a progress bar under them when it prints
            float vy = MathF.Floor(c.Y + (c.Height - 28) / 2);
            _ui.Text95(PhotoCut(t.Head95Row, c.Width - 8, 13, FontWeight.Bold, null, 1), new RectangleF(c.X + 4, vy - 2, c.Width - 8, 15), warm, true, size: 13);
            if (t.Frac >= 0) _ui.Progress95(new RectangleF(c.X + 4, vy + 15, c.Width - 8, 12), t.Frac, t.Level == StatLevel.Bad ? 0xFF800000 : Theme.W95Navy);
            else _ui.Text95(PhotoCut(t.Note[0], c.Width - 8, Ui.F95, FontWeight.Normal, null, 1), new RectangleF(c.X + 4, vy + 15, c.Width - 8, 13), grey);
            return;
        }
        // taller: the picture in a sunken box over the lines (when there is one), else the lines and the bar
        float y = c.Y + 2;
        Line95(t.Head95, warm, true);
        Line95(t.Job ?? t.Note[0], ink);
        Line95(t.Left ?? t.Took, grey);
        Line95(t.Layer, grey);
        Line95(t.R?.Active == true ? t.Nozzle : t.Problem, t.Problem != null && t.R?.Active != true ? warm : grey);
        if (t.Frac >= 0 && y + 14 <= c.Bottom) _ui.Progress95(new RectangleF(c.X + 4, MathF.Max(y + 1, c.Bottom - 16), c.Width - 8, 13), t.Frac,
            t.Level == StatLevel.Bad ? 0xFF800000 : Theme.W95Navy);

        void Line95(string s, uint col, bool bold = false)
        {
            if (string.IsNullOrEmpty(s) || y + 13 > c.Bottom - (t.Frac >= 0 ? 16 : 0)) return;
            _ui.Text95(PhotoCut(s, c.Width - 8, Ui.F95, bold ? FontWeight.Bold : FontWeight.Normal, null, 1), new RectangleF(c.X + 4, y, c.Width - 8, 13), col, bold);
            y += 14;
        }

        void Big(string s, float x, float cw, uint col)
        {
            float vy = MathF.Floor(c.Y + (c.Height - 28) / 2), size = _ui.Width95(s, true, 13) <= cw - 2 ? 13 : Ui.F95;
            _ui.Text95(PhotoCut(s, cw - 2, size, FontWeight.Bold, null, 1), new RectangleF(x, vy + (13 - size) / 2, cw, 15), col, true, TextAlignment.Center, size: size);
        }
    }

    // Opened, in the window the style draws around it (title, X, OK): the lines at the left - the state, the name, the time left, when it
    // will be ready, the layer, the temperatures, the filament - a progress bar under them; the picture in a sunken box at the right; the
    // cards' switch on the status line beside OK
    void Printer95Detail(RectangleF c, PanelData d)
    {
        var t = PrinterTexts(d);
        bool on = PrinterAlertsOn, was = on;
        _ui.Check95("wdpr95al", c.X, c.Bottom + 13, "&Alerts", ref on);
        if (on != was) SetPrinterAlerts(on);
        uint warm = t.Level switch { StatLevel.Bad => 0xFF800000, StatLevel.Warn => 0xFF806000, _ => t.Live ? 0xFF000080 : Blk95 };
        float bw = MathF.Floor(c.Width * 0.5f), bh = MathF.Floor(bw * 9 / 16), lw = c.Width - bw - 10;
        var box = new RectangleF(c.Right - bw, c.Y + 1, bw, bh);
        var inner = RectangleF.Inflate(box, -2, -2);
        var bmp = t.R?.State >= PrinterState.Idle ? PrinterBitmap(t.R) : null;
        _p.Fill(inner, bmp != null ? 0xFF808080 : Wht95);
        if (bmp != null) _p.ImagePart(bmp, inner, PhotoCover(t.R.FrameW, t.R.FrameH, inner));
        else if (t.Camera != null)
            _ui.Text95(PhotoCut(t.Camera, inner.Width - 8, Ui.F95, FontWeight.Normal, null, 1), new RectangleF(inner.X + 4, inner.Y + inner.Height / 2 - 7, inner.Width - 8, 13),
                Gry95, false, TextAlignment.Center);
        _p.Bevel(box, Painter.Edge.Sunken);
        float y = c.Y + 1;
        Line(t.Head95, warm, true);
        Line(t.Status, Blk95);
        if (t.R?.State >= PrinterState.Idle)
        {
            Line(t.Job, Blk95);
            Line(t.Left, Blk95);
            Line(t.Ready, Blk95);
            Line(t.Nozzle, Blk95);
            Line(t.Bed, Blk95);
            Line(t.FilamentLine, Blk95);
        }
        else if (t.Hint != null)
        {
            var hr = new RectangleF(c.X + 2, y, lw - 4, c.Bottom - y - 18);
            _ui.Text95(t.Hint, hr, Blk95, wrap: true);
        }
        if (t.Frac >= 0) _ui.Progress95(new RectangleF(c.X, MathF.Max(box.Bottom + 6, y + 4), c.Width, 16), t.Frac, t.Level == StatLevel.Bad ? 0xFF800000 : Theme.W95Navy);
        string foot = t.Problem ?? t.Footer;
        if (foot != null) _ui.Text95(PhotoCut(foot, c.Width - 4, Ui.F95, FontWeight.Normal, null, 1), new RectangleF(c.X + 2, c.Bottom - 14, c.Width - 4, 13),
            t.Problem != null ? 0xFF800000 : Gry95);

        void Line(string s, uint col, bool bold = false)
        {
            if (string.IsNullOrEmpty(s) || y + 13 > c.Bottom - 34) return;
            _ui.Text95(PhotoCut(s, lw - 4, Ui.F95, bold ? FontWeight.Bold : FontWeight.Normal, null, 1), new RectangleF(c.X + 2, y, lw - 4, 13), col, bold);
            y += 15;
        }
    }

    // ================= the Terminal: `bambu status` =================

    void TPrinter(RectangleF c, PanelData d, WatchWidget w)
    {
        var t = PrinterTexts(d);
        _prDrawnText = t.TextSeq;
        uint ink = t.Level == StatLevel.Ok ? (t.Faint ? T.DIM : T.INK) : T.HOT;
        if (w.W == 1 && w.H == 1 || c.Width < 70) { TValue(c, t.TBig, t.TCap, ink); return; }
        float x = c.X + 2, y = c.Y + 2, cw = c.Width - 4;
        if (c.Height < 56)
        {
            float cy = MathF.Floor(c.Y + (c.Height - 18) / 2);
            TCaps(PhotoCut(t.TLines[0], cw, Ui.F95, FontWeight.Normal, null, 2), x, cy, t.TInk[0]);
            TCaps(PhotoCut(t.TLines[1] ?? "", cw, Ui.F95, FontWeight.Normal, null, 2), x, cy + 11, T.MID);
            return;
        }
        TCaps("$ BAMBU STATUS", x, y, T.DIM);
        float ly = y + 11;
        for (int i = 0; i < 4 && ly + 7 <= c.Bottom; i++)
        {
            if (string.IsNullOrEmpty(t.TLines[i])) continue;
            TCaps(PhotoCut(t.TLines[i], cw, Ui.F95, FontWeight.Normal, null, 2), x, ly, t.TInk[i]);
            ly += 11;
        }
        // the print's part done as the Terminal draws a bar: [#####.....]
        if (t.Frac >= 0 && ly + 7 <= c.Bottom)
        {
            int cells = Math.Clamp((int)(cw / 6) - 2, 4, 30), full = (int)MathF.Round(cells * Math.Clamp(t.Frac, 0, 1));
            if (_prTBar == null || _prTBarKey != (cells, full)) (_prTBar, _prTBarKey) = ("[" + new string('#', full) + new string('.', cells - full) + "]", (cells, full));
            TCaps(_prTBar, x, ly, ink);
        }
    }

    string _prTBar;
    (int, int) _prTBarKey;
}
