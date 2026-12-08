using System;
using System.Drawing;
using System.Globalization;
using Vortice.DirectWrite;
using T = Orbit.TerminalSkin;

namespace Orbit;

// The Unity widget ("unity": Sys/UnityLink.cs; Erik 11-28 "3 is"): Unity's VRChat build and upload - building, uploading and how far, done,
// failed. 1x1: the word (the upload's percent while it uploads) and a note; 2x1: the project in the caption row, the note beside the word,
// the upload's line along the bottom; 2x2: today's builds and uploads under it. A tap opens it: the state big, the project and its scene,
// the upload's step, a build's or an upload's error in a few lines, the line; today's builds and uploads at the right, the cards' switch.
// Nothing comes before the bridge is in the Unity project (unity/OrbitBridge): the view says where it is. Modern (Cyber through the
// same helpers); the retro styles: a window of lines with a progress bar; the Terminal's `unity status`.
// The texts are made when a report's words change (UnityReport.TextSeq) or the language does: a frame at rest makes nothing.
public sealed partial class WristPanel
{
    public const string UnityKindIcon = "";        // Segoe's Upload: the widget in the editor's palette
    static readonly string[] CapUnity = { "Unity", "Unity" };
    const int UnityRows = 6;
    int _unSeen = int.MinValue;

    sealed class UnityText
    {
        public int TextSeq = int.MinValue, Lang = -1;
        public bool HadReport;
        public UnityReport R;
        public StatLevel Level;
        public bool Live, Faint, Good;
        public float Frac = -1;
        public string Value, Unit, Value95, Status, Hint, Project, Error, Right, Today, Head95, TBig, TCap;
        public string[] Note = new string[2];
        public string[] RowTime = new string[UnityRows], RowText = new string[UnityRows], RowLine = new string[UnityRows], TLines = new string[4];
        public bool[] RowWarn = new bool[UnityRows];
        public uint[] TInk = new uint[4];
        public int Rows;
    }
    readonly UnityText _unt = new();

    // a step's time: "45 s", "2 min 13 s" (the cards' too)
    public static string UnityDuration(double secs)
    {
        int s = (int)Math.Round(Math.Max(0, secs));
        return s < 60 ? Lang.F("{0} s", s) : Lang.F("{0} min {1:00} s", s / 60, s % 60);
    }

    UnityText UnityTexts(PanelData d)
    {
        var r = d.Unity;
        var t = _unt;
        int ts = r?.TextSeq ?? int.MinValue + 1;
        if (ts == t.TextSeq && t.Lang == Lang.Version && t.HadReport == (r != null)) { t.R = r; return t; }
        (t.TextSeq, t.Lang, t.HadReport, t.R) = (ts, Lang.Version, r != null, r);
        var st = r?.State ?? UnityState.None;
        bool stale = r?.Stale == true;
        t.Live = st is UnityState.Building or UnityState.Uploading && !stale;
        t.Good = st is UnityState.Built or UnityState.Uploaded;
        t.Faint = st == UnityState.None || stale;
        t.Level = st is UnityState.BuildFailed or UnityState.UploadFailed ? StatLevel.Bad : stale ? StatLevel.Warn : StatLevel.Ok;
        t.Frac = st == UnityState.Uploading && r.Pct >= 0 ? r.Pct : st == UnityState.Uploaded ? 1 : -1;
        int pct = t.Frac >= 0 ? (int)MathF.Round(t.Frac * 100) : -1;
        (t.Value, t.Unit) = st switch
        {
            UnityState.Uploading when pct >= 0 && !stale => (pct.ToString(CultureInfo.CurrentCulture), "%"),
            UnityState.Uploading => (Lang.T("Upload"), null),
            UnityState.Building => (Lang.T("Building"), null),
            UnityState.Built or UnityState.Uploaded => (Lang.C("unity", "Done"), null),
            UnityState.BuildFailed or UnityState.UploadFailed => (Lang.T("Failed"), null),
            _ => ("–", null),
        };
        t.Value95 = t.Unit != null ? t.Value + t.Unit : t.Value;
        t.Project = r?.Project;
        t.Error = r?.Error is { Length: > 0 } e ? e : null;
        string took = r != null && r.Secs >= 1 ? UnityDuration(r.Secs) : null;
        string at = r != null && r.Since != DateTime.MinValue ? When(r.Since) : null;
        (t.Note[0], t.Note[1]) = st switch
        {
            _ when stale => (Lang.T("No word from Unity"), Lang.T("No word")),
            UnityState.Building => (Lang.T("Building in Unity"), Lang.T("In Unity")),
            UnityState.Uploading => (r.Status != null ? Lang.T(r.Status) : Lang.T("Uploading to VRChat"), Lang.T("Uploading")),
            UnityState.Built => (took != null ? Lang.F("Built in {0}", took) : Lang.T("Built"), Lang.T("Built")),
            UnityState.Uploaded => (took != null ? Lang.F("Uploaded in {0}", took) : Lang.T("Uploaded"), Lang.T("Uploaded")),
            UnityState.BuildFailed => (Lang.T("The build failed"), Lang.T("Build")),
            UnityState.UploadFailed => (Lang.T("The upload failed"), Lang.C("unity", "Upload")),
            _ => (Lang.T("No builds yet"), Lang.T("No builds")),
        };
        t.Right = st == UnityState.None ? null : at;
        t.Status = st switch
        {
            _ when stale => Lang.T("No word from Unity for 10 minutes"),
            UnityState.Building => Lang.T("Building for VRChat"),
            UnityState.Uploading => Lang.T("Uploading to VRChat"),
            UnityState.Built => took != null ? Lang.F("Built in {0}", took) : Lang.T("Built"),
            UnityState.Uploaded => took != null ? Lang.F("Uploaded in {0}", took) : Lang.T("Uploaded"),
            UnityState.BuildFailed => Lang.T("The build failed"),
            UnityState.UploadFailed => Lang.T("The upload failed"),
            _ => Lang.T("No builds yet"),
        };
        t.Hint = st == UnityState.None ? Lang.T("The Unity bridge tells the watch about builds and uploads: OrbitBridge in the project's Assets folder (from OrbitOverlay's unity folder).")
            : stale ? Lang.T("Unity may have been closed, or it is still busy.")
            : st == UnityState.Uploaded ? Lang.T("It is live in VRChat.") : null;
        // today's builds and uploads
        var today = r?.Today ?? Array.Empty<UnityStep>();
        int n = today.Length;
        t.Today = n == 0 ? Lang.T("Nothing today") : n == 1 ? Lang.T("1 today") : Lang.F("{0} today", n);
        t.Rows = Math.Min(UnityRows, n);
        for (int i = 0; i < t.Rows; i++)
        {
            var s = today[i];
            t.RowTime[i] = When(s.At);
            string what = Lang.T(s.Upload ? "Upload" : "Build");
            t.RowText[i] = s.Ok ? (s.Secs >= 1 ? Lang.F("{0} · {1}", what, UnityDuration(s.Secs)) : what) : Lang.F("{0} failed", what);
            t.RowWarn[i] = !s.Ok;
            t.RowLine[i] = t.RowTime[i] + "  " + t.RowText[i];
        }
        t.Head95 = Lang.F("Status: {0}", t.Value95);
        string up = t.Value95.ToUpper(CultureInfo.CurrentCulture);
        t.TBig = t.Value == "–" ? "--" : up.Length <= 6 ? up : st switch
        {
            UnityState.Building => "MAKE", UnityState.Uploading => "UPL", UnityState.Built or UnityState.Uploaded => "DONE",
            UnityState.BuildFailed or UnityState.UploadFailed => "FAIL", _ => up[..6],
        };
        t.TCap = "UNITY";          // (under a 1x1's big word: one that fits its 6 cells in every language - "UPLOAD" is FELTÖLTÉS, cut every frame)
        t.TLines[0] = t.Value95;
        t.TInk[0] = t.Level == StatLevel.Ok ? (t.Faint ? T.DIM : T.INK) : T.HOT;
        t.TLines[1] = t.Note[0];
        t.TInk[1] = T.MID;
        t.TLines[2] = t.Project ?? "";
        t.TInk[2] = T.DIM;
        t.TLines[3] = t.Error ?? t.Today;
        t.TInk[3] = t.Error != null ? T.HOT : T.DIM;
        return t;
    }

    // every Update: a new report - redrawn when a Unity widget or its opened view is there
    bool UnityChanged(PanelData d)
    {
        int s = d.Unity?.Seq ?? int.MinValue + 1;
        if (s == _unSeen) return false;
        _unSeen = s;
        return C.Face == "custom" && (HasWidget(UnityLink.Kind) || DetailIs("unity"));
    }

    bool UnityAlertsOn => UnityLink.AlertsOn(_cfg.Data);

    void SetUnityAlerts(bool on)
    {
        (_cfg.Data.Unity ??= new UnityConfig()).Alerts = on;
        _cfg.MarkDirty();
        _dirty = true;
    }

    // --snapshot's hooks
    public string UnityShown(PanelData d) => UnityTexts(d).Value95;
    public string UnityStatusShown(PanelData d) => UnityTexts(d).Status;

    uint UnityInk(UnityText t) =>
        t.Faint ? (Theme.Cyber ? CyberHud.Faint : Bento.Faint)
        : t.Live ? (Theme.Cyber ? CyC : Bento.Cur.AccentText)
        : t.Good ? (Theme.Cyber ? CyC : Bento.Ok)
        : Theme.Cyber ? (t.Level == StatLevel.Ok ? CyW : t.Level == StatLevel.Warn ? CyY : CyR) : Bento.Level(t.Level, Bento.Text);

    uint UnityWarnInk => Theme.Cyber ? CyR : Readable(Bento.Level(StatLevel.Bad, Bento.Text), 0, true);
    uint UnityGrey => Theme.Cyber ? Sub : ReadableSub();

    // ================= Modern (and Cyber) =================

    void UnityOrbit(RectangleF r, WatchWidget w, PanelData d, int id)
    {
        var t = UnityTexts(d);
        uint vc = UnityInk(t);
        float pad = PadX(r), x = r.X + pad, iw = r.Width - 2 * pad;
        if (w.W == 1 && w.H == 1)
        {
            Caption(r, iw, CapUnity, t.Level);
            ValueUnit(x, r.Y + SBase, iw, t.Value, t.Unit, Hero, 20, vc);
            Note(x, r.Y + NoteBase, iw, t.Note);
            return;
        }
        CaptionRow(r, t.Right, CapUnity, t.Level, t.Right);
        float vw = ValueUnit(x, r.Y + MBase, iw * 0.55f, t.Value, t.Unit, _big ? 52 : 40, 24, vc);
        if (w.H < 2)
        {
            float nx = x + vw + 12, nw = r.Right - pad - nx;
            string note = t.Project != null && t.Live ? t.Project : t.Note[0];
            if (nw > 30) TextAt(PhotoCut(note, nw, SmallText), nx, r.Y + MBase, nw + 2, UnityGrey, SmallText, FontWeight.SemiBold);
            if (t.Frac >= 0) Meter(new RectangleF(x, r.Bottom - 17, iw, 6), t.Frac, t.Good ? Bento.Ok : RoleColor("unity"), Ui.Id("wun", id));
            return;
        }
        // tall: the note, the project; today's last ones under them
        float step = _big ? 26 : 22, y = r.Y + MBase + (_big ? 32 : 28), bottom = r.Bottom - (t.Frac >= 0 ? 26 : 10);
        uint text = Theme.Cyber ? CyW : Bento.Text;
        Line(t.Note[0], t.Error != null ? UnityWarnInk : text, FontWeight.SemiBold, 0);
        Line(t.Project, UnityGrey, FontWeight.Normal, 0);
        for (int i = 0; i < t.Rows && y <= bottom; i++) Line(t.RowLine[i], t.RowWarn[i] ? UnityWarnInk : UnityGrey, FontWeight.Normal, i + 1);
        if (t.Frac >= 0) Meter(new RectangleF(x, r.Bottom - 17, iw, 6), t.Frac, t.Good ? Bento.Ok : RoleColor("unity"), Ui.Id("wun", id));

        void Line(string s, uint c, FontWeight wt, int row)
        {
            if (string.IsNullOrEmpty(s) || y > bottom) return;
            TextAt(PhotoCut(s, iw, SmallText, wt), x, y, iw + 2, c, SmallText, wt);
            y += step;
        }
    }

    // E: the opened card. Left: the state big, what it is, the project and scene, an error in a few lines, the line; right: today's
    // builds and uploads, the cards' switch at the top
    void UnityDetail(RectangleF c, PanelData d)
    {
        var t = UnityTexts(d);
        bool cy = Theme.Cyber;
        uint text = cy ? CyW : Bento.Text;
        float lw = MathF.Floor(c.Width * 0.52f), rx = c.X + lw + 22, rw = c.Right - rx;
        ValueUnit(c.X, c.Y + 46, lw, t.Value, t.Unit, t.Unit != null ? 58 : 44, 30, UnityInk(t));
        TextAt(PhotoCut(t.Status, lw, 20), c.X, c.Y + 76, lw + 2, t.Level == StatLevel.Ok && !t.Live ? text : UnityInk(t), 20, FontWeight.SemiBold);
        float y = c.Y + 104;
        if (t.Project != null)
        {
            TextAt(PhotoCut(t.Project, lw, SmallText), c.X, y, lw + 2, text, SmallText, FontWeight.SemiBold);
            y += 24;
        }
        if (t.R?.State == UnityState.Uploading && t.Note[0] != null)
        {
            TextAt(PhotoCut(t.Note[0], lw, SmallText, FontWeight.Normal), c.X, y, lw + 2, Sub, SmallText, FontWeight.Normal);
            y += 24;
        }
        if (t.Frac >= 0) { Meter(new RectangleF(c.X, y - 6, lw, 8), t.Frac, t.Good ? Bento.Ok : RoleColor("unity"), "wdunm"); y += 18; }
        string para = t.Error ?? t.Hint;
        if (para != null)
            _p.Text(para, new RectangleF(c.X, y - 14, lw, MathF.Max(24, c.Bottom - (y - 14))), t.Error != null ? UnityWarnInk : Sub, SmallText, FontWeight.Normal,
                TextAlignment.Leading, ParagraphAlignment.Near, null, true);
        // the day; the cards' switch
        bool on = UnityAlertsOn;
        const float aw = 124;
        if (Press("wdunal", new RectangleF(c.Right - aw, c.Y - 4, aw, 36), "", "Alerts", on, true, 18)) SetUnityAlerts(!on);
        CapText(Upper("Today"), rx, c.Y + 18, rw - aw - 8, Sub);
        TextAt(PhotoCut(t.Today, rw, SmallText), rx, c.Y + 54, rw + 2, text, SmallText, FontWeight.SemiBold);
        float ty = c.Y + 82, tw = 0;
        for (int i = 0; i < t.Rows; i++) tw = MathF.Max(tw, _p.MeasureWidth(t.RowTime[i], SmallText, FontWeight.SemiBold));
        tw += 10;
        for (int i = 0; i < t.Rows && ty <= c.Bottom - 4; i++, ty += 26)
        {
            TextAt(t.RowTime[i], rx, ty, tw, Sub, SmallText, FontWeight.SemiBold);
            TextAt(PhotoCut(t.RowText[i], rw - tw, SmallText, FontWeight.Normal), rx + tw, ty, rw - tw + 2, t.RowWarn[i] ? UnityWarnInk : text, SmallText, FontWeight.Normal);
        }
    }

    // ================= the retro styles =================

    void Unity95(RectangleF c, PanelData d, WatchWidget w, bool light = false)
    {
        var t = UnityTexts(d);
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
            float size = _ui.Width95(t.Value95, true, 13) <= c.Width - 2 ? 13 : Ui.F95;
            _ui.Text95(PhotoCut(t.Value95, c.Width - 2, size, FontWeight.Bold, null, 1), new RectangleF(c.X, vy + (13 - size) / 2, c.Width, 15), warm, true, TextAlignment.Center, size: size);
            _ui.Text95(PhotoCut(t.Note[1], c.Width - 2, Ui.F95, FontWeight.Normal, null, 1), new RectangleF(c.X, vy + 15, c.Width, 13), grey, false, TextAlignment.Center);
            return;
        }
        float y = c.Y + 2;
        Line95(t.Head95, warm, true);
        Line95(t.Note[0], t.Error != null ? warm : ink);
        Line95(t.Project, grey);
        for (int i = 0; i < t.Rows; i++) Line95(t.RowLine[i], t.RowWarn[i] ? warm : grey);
        if (t.Frac >= 0 && y + 14 <= c.Bottom) _ui.Progress95(new RectangleF(c.X + 4, MathF.Max(y + 1, c.Bottom - 16), c.Width - 8, 13), t.Frac, Theme.W95Navy);

        void Line95(string s, uint col, bool bold = false)
        {
            if (string.IsNullOrEmpty(s) || y + 13 > c.Bottom - (t.Frac >= 0 ? 16 : 0)) return;
            _ui.Text95(PhotoCut(s, c.Width - 8, Ui.F95, bold ? FontWeight.Bold : FontWeight.Normal, null, 1), new RectangleF(c.X + 4, y, c.Width - 8, 13), col, bold);
            y += 14;
        }
    }

    void Unity95Detail(RectangleF c, PanelData d)
    {
        var t = UnityTexts(d);
        bool on = UnityAlertsOn, was = on;
        _ui.Check95("wdun95al", c.X, c.Bottom + 13, "&Alerts", ref on);
        if (on != was) SetUnityAlerts(on);
        uint warm = t.Level switch { StatLevel.Bad => 0xFF800000, StatLevel.Warn => 0xFF806000, _ => t.Live ? 0xFF000080 : Blk95 };
        float y = c.Y + 1;
        Line(t.Head95, warm, true);
        Line(t.Status, Blk95);
        Line(t.Project, Blk95);
        if (t.Frac >= 0) { _ui.Progress95(new RectangleF(c.X, y + 2, c.Width, 16), t.Frac, Theme.W95Navy); y += 22; }
        string para = t.Error ?? t.Hint;
        float boxTop = y + 4;
        if (para != null)
        {
            _ui.Text95(para, new RectangleF(c.X + 2, y, c.Width - 4, 42), t.Error != null ? 0xFF800000 : Blk95, wrap: true);
            boxTop = y + 46;
        }
        // the list box: today's builds and uploads
        var box = new RectangleF(c.X, boxTop, c.Width, c.Bottom - boxTop);
        if (box.Height < 20) return;
        _p.Fill(box, Wht95);
        _p.Bevel(box, Painter.Edge.Sunken);
        var b = RectangleF.Inflate(box, -3, -2);
        if (t.Rows == 0) { _ui.Text95(PhotoCut(t.Today, b.Width - 4, Ui.F95, FontWeight.Normal, null, 1), new RectangleF(b.X + 2, b.Y + 1, b.Width - 4, 13), Gry95); return; }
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

    // ================= the Terminal: `unity status` =================

    void TUnity(RectangleF c, PanelData d, WatchWidget w)
    {
        var t = UnityTexts(d);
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
        TCaps("$ UNITY STATUS", x, y, T.DIM);
        float ly = y + 11;
        for (int i = 0; i < 4 && ly + 7 <= c.Bottom; i++)
        {
            if (string.IsNullOrEmpty(t.TLines[i])) continue;
            TCaps(PhotoCut(t.TLines[i], cw, Ui.F95, FontWeight.Normal, null, 2), x, ly, t.TInk[i]);
            ly += 11;
        }
    }
}
