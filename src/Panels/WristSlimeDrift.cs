using System;
using System.Drawing;
using System.Globalization;
using Vortice.DirectWrite;

namespace Orbit;

// The SlimeVR widget's Drift side (Erik 10-25: "az utolsó reset óta melyik tracker mennyit és milyen gyorsan fordul el (fok / 10 perc), a
// rossz kiemelve"): beside Trackers and Body, a row per tracker - how far SlimeVR's Stay Aligned has turned it back since the last reset
// (StayAlignedTracker.yaw_correction_in_deg, Sys/SlimeVrLink.cs: the tracker's drift) as a bar to 30° and the degrees, and how fast that
// moved over the last 10 minutes ("4°/10 min"; "measuring" its first 2 minutes - Sys/SlimeDrift.cs). Amber from 10° or 5°/10 min, red from
// 20° or 10°/10 min; the one drifting most highlighted and named under them ("Left thigh drifts the most"; all fine: "Every tracker holds
// steady"). No readings (Stay Aligned off in SlimeVR, a server without it): what to turn on. The resets stay along the bottom.
// Modern: rows on the card, the worst on a band of its level's colour; Cyber: the condensed capitals and segments, the worst on a plate
// outlined in its level's colour; the retro styles (95, XP, 7, the Mac): a details list - Tracker, Drift, Per 10 min - the worst one
// selected; the Terminal: `slimevr drift` (WristSlimeVr.Term.cs). The texts are made with the rows (SvNow): nothing allocated a frame.
public sealed partial class WristPanel
{
    int _svWorst = -1, _svDrifts;                // the row drifting most when it needs attention (-1: none), how many have a reading
    StatLevel _svWorstLv;
    string _svWorstLine = "", _svWorstT = "";    // "Left thigh drifts the most" / "Every tracker holds steady" ("": no readings); the Terminal's

    const string SvNoDrift = "No drift readings", SvNoDriftHint = "Turn on Stay Aligned in SlimeVR";
    int _svOnRows;                             // trackers on now (none: the empty side says to turn them on, not Stay Aligned - review 10-29)
    string SvNoDriftNow => _svOnRows == 0 ? "No trackers" : SvNoDrift;
    string SvNoDriftHintNow => _svOnRows == 0 ? "Turn your trackers on" : SvNoDriftHint;

    // a number of degrees as the side writes it: a decimal under 10 ("3.4"), whole from 10 ("12") - the culture's separator
    static object SvNum(float v) => v < 9.95f ? Math.Round(v, 1) : (int)MathF.Round(v);

    // a row's drift texts (SvNow)
    void SvDriftTexts(SvRow r, SlimeVrLink.Tracker t, CultureInfo culture)
    {
        r.HasDrift = !float.IsNaN(t.Yaw);
        float a = r.HasDrift ? MathF.Abs(t.Yaw) : 0, v = float.IsNaN(t.Rate) ? float.NaN : MathF.Abs(t.Rate);
        r.DriftAbs = a;
        r.DriftFrac = r.HasDrift ? Math.Clamp(a / 30, 0, 1) : -1;
        r.DLv = !r.HasDrift ? StatLevel.Ok : a >= 20 || v >= 10 ? StatLevel.Bad : a >= 10 || v >= 5 ? StatLevel.Warn : StatLevel.Ok;
        if (!r.HasDrift) { (r.Drift, r.DriftRate, r.DriftT, r.RateT) = ("–", "", "-", "-"); return; }
        r.Drift = Lang.F("{0}°", SvNum(a));
        r.DriftT = string.Format(culture, "{0}", SvNum(a));
        r.DriftRate = float.IsNaN(v) ? Lang.T("measuring") : Lang.F("{0}°/10 min", SvNum(v));
        r.RateT = float.IsNaN(v) ? Lang.T("WAIT") : Lang.F("{0}/10M", SvNum(v));
    }

    // the row drifting most (after the rows): its level, its line
    void SvWorstNow(SlimeVrLink.Snapshot s)
    {
        (_svWorst, _svDrifts, _svWorstLv, _svWorstLine, _svWorstT, _svOnRows) = (-1, 0, StatLevel.Ok, "", "", 0);
        if (s == null) return;
        int most = -1;
        for (int i = 0; i < _svRows.Count; i++)
        {
            var e = _svRows[i];
            if (e.On) _svOnRows++;
            if (!e.On || !e.HasDrift) continue;
            _svDrifts++;
            if (most < 0 || e.DLv > _svRows[most].DLv || (e.DLv == _svRows[most].DLv && e.DriftAbs > _svRows[most].DriftAbs)) most = i;
        }
        if (most < 0) return;
        var w = _svRows[most];
        _svWorstLv = w.DLv;
        if (w.DLv == StatLevel.Ok) _svWorstLine = Lang.T("Every tracker holds steady");
        else
        {
            _svWorst = most;
            _svWorstLine = Lang.F("{0} drifts the most", w.Name);
        }
        _svWorstT = "> " + _svWorstLine.ToUpper(CultureInfo.CurrentCulture);
    }

    // ================= modern and Cyber =================

    // The Drift side in the list's place: the column heads, a row per tracker (as many as fit, the last place saying how many more), the
    // worst named under them
    void SvDrift(RectangleF R, PanelData d)
    {
        bool cy = Theme.Cyber;
        int n = _svRows.Count;
        if (_svDrifts == 0)
        {
            // nothing read: why, and what would help
            if (cy)
            {
                CyMono(SvCut(Upper(SvNoDriftNow), R.Width, 17, FontWeight.SemiBold, CyberHud.Mono), R.X, R.Y + R.Height / 2, R.Width + 2, CyG, 17);
                CyMono(SvCut(Upper(SvNoDriftHintNow), R.Width, CyNote, FontWeight.SemiBold, CyberHud.Mono), R.X, R.Y + R.Height / 2 + 24, R.Width + 2, CyberHud.Faint);
                return;
            }
            float my = R.Y + (R.Height - 56) / 2;
            _p.Text(SvCut(SvNoDriftNow, R.Width, 22, FontWeight.SemiBold), new RectangleF(R.X, my, R.Width, 32), Bento.Text, 22, FontWeight.SemiBold, TextAlignment.Center);
            _p.Text(SvCut(SvNoDriftHintNow, R.Width, SmallText, FontWeight.SemiBold), new RectangleF(R.X, my + 32, R.Width, 26), Sub, SmallText, FontWeight.SemiBold,
                TextAlignment.Center);
            return;
        }
        // the columns: the name, the bar to 30°, the degrees, the speed
        const float rateW = 132, valW = 62;
        float nameW = MathF.Floor(R.Width * 0.3f), bx = R.X + nameW + 10, br = R.Right - rateW - valW - 16, hy = R.Y + 14;
        uint head = cy ? CyG : Sub;
        CapText(Upper("Tracker"), R.X, hy, nameW, head);
        CapText(Upper("Drift"), bx, hy, br - bx, head);
        CapText(Upper("Per 10 min"), R.Right - rateW, hy, rateW, head);
        float top = R.Y + 26, bottom = R.Bottom - 30;
        int fit = Math.Max(1, (int)((bottom - top) / 30)), shown = Math.Min(n, fit);
        if (shown < n) shown--;                      // the last place says how many more
        float rh = MathF.Min(44, (bottom - top) / Math.Max(1, shown + (shown < n ? 1 : 0)));
        for (int i = 0; i < shown; i++)
        {
            var e = _svRows[i];
            var row = new RectangleF(R.X, top + i * rh, R.Width, rh);
            float by = row.Y + rh / 2 + 7, my = row.Y + rh / 2;
            bool has = e.On && e.HasDrift;
            if (cy)
            {
                uint c = !has ? CyberHud.Faint : e.DLv == StatLevel.Bad ? CyR : e.DLv == StatLevel.Warn ? CyY : CyC;
                if (i == _svWorst) CyberHud.CardShape(_p, new RectangleF(row.X - 10, row.Y + 1, row.Width + 20, rh - 2), CyberHud.Card2, c);
                TextAt(SvCut(e.NameUp, nameW, 17, FontWeight.SemiBold, Theme.Display), R.X, by, nameW + 2, e.On ? CyW : CyberHud.Faint, 17, FontWeight.SemiBold,
                    TextAlignment.Leading, Theme.Display);
                CyberHud.Segments(_p, new RectangleF(bx, my - 3, br - bx, 6), (has ? e.DriftFrac : 0) * CyIn(0.28f, 0.3f), c, CyberHud.Track, 15);
                float vw = CyValueW(e.Drift, 22);
                CyValue(br + 8 + valW - vw, by, e.Drift, 22, c, Ui.Id("wsvdv", i));
                if (e.DriftRate.Length > 0)
                    CyMono(SvCut(Upper(e.DriftRate), rateW, CyNote, FontWeight.SemiBold, CyberHud.Mono), R.Right - rateW, by - 2, rateW, has && e.DLv != StatLevel.Ok ? c : CyG);
                continue;
            }
            uint lc = !has ? Bento.Faint : Bento.Level(e.DLv, Bento.Text);
            if (i == _svWorst) _p.Fill(new RectangleF(row.X - 10, row.Y + 1, row.Width + 20, rh - 2), Theme.WithAlpha(Bento.Level(e.DLv, Bento.Warn), 0.16f), 10);
            TextAt(SvCut(e.Name, nameW, 19, FontWeight.SemiBold), R.X, by, nameW + 2, e.On ? Bento.Text : Bento.Faint, 19, FontWeight.SemiBold);
            Meter(new RectangleF(bx, my - 3, br - bx, 6), has ? e.DriftFrac : -1, Bento.Level(e.DLv, Bento.Ok), Ui.Id("wsvd", i));
            TextAt(e.Drift, br + 8, by + 1, valW, lc, 22, FontWeight.Bold, TextAlignment.Trailing, Theme.Display);
            if (e.DriftRate.Length > 0)
                TextAt(SvCut(e.DriftRate, rateW, SmallText, FontWeight.SemiBold), R.Right - rateW, by, rateW + 2, has && e.DLv != StatLevel.Ok ? lc : Sub, SmallText,
                    FontWeight.SemiBold);
        }
        if (shown < n)
        {
            float y = top + shown * rh + rh / 2 + 6;
            if (cy) CyMono(SvCut(Upper(MoreText(n - shown)), R.Width, CyNote, FontWeight.SemiBold, CyberHud.Mono), R.X, y, R.Width, CyG);
            else TextAt(SvCut(MoreText(n - shown), R.Width, SmallText, FontWeight.SemiBold), R.X, y, R.Width + 2, Sub, SmallText, FontWeight.SemiBold);
        }
        // the one drifting most, under them
        bool bad = _svWorst >= 0;
        if (cy) CyMono(SvCut(Upper(_svWorstLine), R.Width, CyNote, FontWeight.SemiBold, CyberHud.Mono), R.X, R.Bottom - 6, R.Width,
            !bad ? CyG : _svWorstLv == StatLevel.Bad ? CyR : CyY);
        else TextAt(SvCut(_svWorstLine, R.Width, SmallText, FontWeight.SemiBold), R.X, R.Bottom - 6, R.Width + 2, bad ? Bento.Level(_svWorstLv, Bento.Text) : Sub,
            SmallText, FontWeight.SemiBold);
    }

    // ================= the retro styles (95, XP, 7, the Mac) =================

    Action<int, RectangleF, bool> _svDriftRow95;
    const string SlimeDriftList95 = "wsv95dlist";

    // The Drift tab of the window, over the resets: a details list - Tracker, Drift (a progress bar to 30° and the degrees), Per 10 min -
    // the one drifting most selected; nothing read: the info icon, why and what to turn on
    void SvDrift95(RectangleF box)
    {
        int n = _svRows.Count;
        if (_svDrifts == 0)
        {
            W95Icons.Draw(_p, W95Icons.Id.Info32, box.X + 12, box.Y + 18);
            _ui.Text95(SvFit95(SvNoDriftNow, box.Width - 64, true), new RectangleF(box.X + 56, box.Y + 20, box.Width - 60, 15), Blk95, true);
            var ls = SvLines95(SvNoDriftHintNow, box.Width - 64);
            for (int i = 0; i < ls.Length; i++) _ui.Text95(ls[i], new RectangleF(box.X + 56, box.Y + 38 + 13 * i, box.Width - 60, 13), Blk95);
            return;
        }
        float nameW = MathF.Floor(box.Width * 0.38f), driftW = 92;
        Head95(new RectangleF(box.X, box.Y, nameW, 16), Lang.T("Tracker"));
        Head95(new RectangleF(box.X + nameW, box.Y, driftW, 16), Lang.T("Drift"));
        Head95(new RectangleF(box.X + nameW + driftW, box.Y, box.Width - nameW - driftW, 16), Lang.T("Per 10 min"));
        if (_svDraw95.Length < n) _svDraw95 = new SvRow[Math.Max(n, 16)];
        _svRows.CopyTo(_svDraw95);
        (_svCol95A, _svCol95B) = (nameW, driftW);
        _svDriftRow95 ??= SvDriftRow95;
        float lh = box.Height - 16, rowH = Math.Clamp(MathF.Floor((lh - 4) / n), 14, 16);
        _ui.List95(SlimeDriftList95, new RectangleF(box.X, box.Y + 16, box.Width, lh), n, _svWorst, _svDriftRow95, rowH);
    }

    // a row of the Drift list (selected: the one drifting most, in the selection's colours)
    void SvDriftRow95(int i, RectangleF r, bool on)
    {
        var e = _svDraw95[i];
        bool has = e.On && e.HasDrift, hot = has && e.DLv != StatLevel.Ok;
        uint ink = on ? Theme.RetroSkin.HighlightText : e.On ? Blk95 : Gry95;
        uint lc = on || !hot ? ink : e.DLv == StatLevel.Bad ? 0xFF800000 : 0xFF808000;
        _ui.Text95(SvFit95(e.Name, _svCol95A - 6), new RectangleF(r.X + 3, r.Y, _svCol95A - 4, r.Height), ink);
        float x = r.X + _svCol95A;
        if (has) _ui.Progress95(new RectangleF(x + 2, r.Y + 3, 40, r.Height - 6), e.DriftFrac, e.DLv == StatLevel.Bad ? 0xFF800000 : Theme.W95Navy);
        _ui.Text95(e.Drift, new RectangleF(x + 44, r.Y, _svCol95B - 48, r.Height), lc, hot, TextAlignment.Trailing);
        x += _svCol95B;
        float tw = r.Right - x - 6;
        if (tw > 8 && e.DriftRate.Length > 0) _ui.Text95(SvFit95(e.DriftRate, tw), new RectangleF(x + 3, r.Y, tw, r.Height), has ? lc : Gry95);
    }

    // ---- --snapshot's hooks ----

    public string SlimeDriftRow(PanelData d, int i) { SvNow(d); return i < _svRows.Count ? $"{_svRows[i].Name} {_svRows[i].Drift} {_svRows[i].DriftRate} {_svRows[i].DLv}" : null; }
    public string SlimeDriftWorst(PanelData d) { SvNow(d); return _svWorstLine; }
    public int SlimeDriftWorstRow(PanelData d) { SvNow(d); return _svWorst; }
}
