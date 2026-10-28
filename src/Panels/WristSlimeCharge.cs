using System;
using System.Drawing;
using System.Globalization;
using Vortice.DirectWrite;

namespace Orbit;

// The charge plan on the SlimeVR widget (Erik 10-26: "ezeket töltsd fel a következő menet előtt"; the numbers: Sys/SlimeCharge.cs): the
// trackers that would not last the usual session named over the resets on the opened Trackers side - "Won't last the session: Right
// ankle, Left ankle" (between sessions: "Charge before the next session: ..."), amber with a bolt; none: "Every tracker lasts your usual
// ~3 h" in grey. The retro status line and the Terminal's prompt say it only when one is short (before the last reset); the put-on
// guide's note says it too. The texts are made again when the snapshot, the numbers or the language change, or every 5 minutes of the
// session (what is left of it): nothing allocated a frame.
public sealed partial class WristPanel
{
    SlimeVrLink.Snapshot _svPlanOf;
    SlimeCharge _svPlanBy;
    int _svPlanLang = -1, _svPlanBucket = int.MinValue;
    bool _svPlanShort;                           // a tracker would not last
    string _svPlanCy = "", _svPlanT = "";       // Cyber's line in capitals, the Terminal's prompt ("": nothing)
    string _svPlanNote;                          // the put-on guide's note: who is short (null: none)
    string[] _svPlanLines = Array.Empty<string>();   // the line's forms, longest first (the retro status line's too; none: nothing to say)

    void SvPlanNow(PanelData d)
    {
        var c = d.SlimeCharge;
        var s = d.SlimeVr;
        double now = Clock.Now;
        int bucket = c == null ? -1 : (int)(c.Left(now) / 5) + (c.SessionAt < 0 ? 100000 : 0);
        if (ReferenceEquals(s, _svPlanOf) && ReferenceEquals(c, _svPlanBy) && _svPlanLang == Lang.Version && bucket == _svPlanBucket) return;
        (_svPlanOf, _svPlanBy, _svPlanLang, _svPlanBucket) = (s, c, Lang.Version, bucket);
        (_svPlanShort, _svPlanCy, _svPlanT, _svPlanNote, _svPlanLines) = (false, "", "", null, Array.Empty<string>());
        if (c == null || s == null || s.State != SlimeVrLink.State.Ok || s.Dialect == SolarXr.Dialect.Unknown) return;
        string names = null, shorts = null;
        int told = 0;
        foreach (var t in s.Trackers)
        {
            if (t.Battery < 0) continue;
            told++;
            if (!c.Short(t, now)) continue;
            string nm = SlimeName(t), sh = t.Part != SlimeVrLink.Part.None ? Lang.C("slimevr", PartShort(t.Part)) : nm;
            names = names == null ? nm : names + ", " + nm;
            shorts = shorts == null ? sh : shorts + ", " + sh;
        }
        if (told == 0) return;
        var culture = CultureInfo.CurrentCulture;
        if (names != null)
        {
            _svPlanShort = true;
            string head = Lang.F(c.SessionAt < 0 ? "Charge before the next session: {0}" : "Won't last the session: {0}", names);
            _svPlanLines = new[] { head, Lang.F("Charge: {0}", names), Lang.F("Charge: {0}", shorts) };
            _svPlanCy = head.ToUpper(culture);
            _svPlanT = "> " + Lang.F("Charge: {0}", names).ToUpper(culture);
            _svPlanNote = Lang.F("Won't last the session: {0}", names);
            return;
        }
        object h = Math.Round(c.Usual / 30.0) / 2;               // (hours, to a half)
        _svPlanLines = new[] { Lang.F("Every tracker lasts your usual ~{0} h", h), Lang.F("All last ~{0} h", h) };
        _svPlanCy = _svPlanLines[0].ToUpper(culture);
    }

    bool SvPlan => _svPlanLines.Length > 0;

    // the opened Trackers side's line over the resets: a bolt and who would not last (amber), or that all of them last (grey); Cyber: its
    // monospace capitals, yellow when one is short
    void SvPlanLine(RectangleF r)
    {
        if (Theme.Cyber)
        {
            CyMono(SvCut(_svPlanCy, r.Width, CyNote, FontWeight.SemiBold, CyberHud.Mono), r.X, r.Bottom - 8, r.Width + 2, _svPlanShort ? CyY : CyG);
            return;
        }
        uint c = _svPlanShort ? Bento.Warn : Sub;
        _p.Icon(Bolt, new RectangleF(r.X - 2, r.Y, 24, r.Height), c, 17);
        float w = r.Width - 30;
        TextAt(SvCut(SvFirstFit(_svPlanLines, w, SmallText), w, SmallText, FontWeight.SemiBold), r.X + 28, r.Bottom - 9, w + 2, c, SmallText, FontWeight.SemiBold);
    }

    // ---- --snapshot's hooks ----

    public string SlimePlanText(PanelData d) { SvNow(d); SvPlanNow(d); return _svPlanLines.Length > 0 ? _svPlanLines[0] : ""; }
    public bool SlimePlanShort(PanelData d) { SvNow(d); SvPlanNow(d); return _svPlanShort; }
    public int SlimeLeadNow(PanelData d) { SvNow(d); return SvLead(d); }
}
