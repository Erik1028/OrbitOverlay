using System;
using System.Collections.Generic;

namespace Orbit;

// The charge plan (Erik 10-26, the SlimeVR widget: "ezeket töltsd fel a következő menet előtt" - which tracker would not last a usual
// session). Orbit learns two numbers and keeps them in its settings (SlimeVrConfig; OrbitApp.SlimeVr.cs saves them):
//  - how long a session lasts: from the first tracker on (connected, not charging) to the last one seen on, over once none has been on for
//    EndAfter (10 min - SlimeVR restarted, a battery swapped: still the same session). One of MinSession (20 min) or more counts: the usual
//    length eases a third of the way towards it (the first one sets it);
//  - how fast the batteries fall: each board's fall as SlimeBattery measures it (a steady 10 minutes, % an hour); at a session's end their
//    average eases the usual drain a third of the way (the first sets it).
// Until learned: DefaultMin (3 h) and DefaultDrain (12 % an hour; a SlimeVR tracker lasts some 8-10 h).
// The plan: a tracker lasts its own time left (SlimeBattery's, the server's) while it is on, else its charge at its own fall or the usual
// one; it is short when that is under what is left of the usual session (between sessions - its last charge as SlimeVR still lists it - all
// of it) and Spare (10 min). On its charger: not short. Pure: the time and the snapshots come in (the tools feed made-up hours).
public sealed class SlimeCharge
{
    public const double EndAfter = 600, MinSession = 1200;
    public const float DefaultMin = 180, DefaultDrain = 12, Spare = 10;

    public float UsualMin, UsualDrain;                    // learned (0: not yet)
    public double SessionAt { get; private set; } = -1;   // the session now: since when (-1: none)
    public bool Learned { get; private set; }             // a number changed: the app saves them (Saved clears it)
    double _lastOn = -1;
    bool _anyOn;
    readonly Dictionary<int, float> _drain = new();       // this session: each board's last measured fall
    SlimeVrLink.Snapshot _of;

    public SlimeCharge(float usualMin = 0, float usualDrain = 0) => (UsualMin, UsualDrain) = (usualMin, usualDrain);

    // every frame: the snapshot (null: none - SlimeVR not followed)
    public void Update(double now, SlimeVrLink.Snapshot s)
    {
        bool up = s != null && s.State == SlimeVrLink.State.Ok && s.Dialect != SolarXr.Dialect.Unknown;
        if (!up) _anyOn = false;
        else if (!ReferenceEquals(s, _of))
        {
            _of = s;
            _anyOn = false;
            foreach (var t in s.Trackers)
            {
                if (!t.Connected || t.Charging) continue;
                _anyOn = true;
                if (!float.IsNaN(t.Drain)) _drain[t.Device] = t.Drain;
            }
        }
        if (_anyOn)
        {
            if (SessionAt < 0) SessionAt = now;
            _lastOn = now;
        }
        else if (SessionAt >= 0 && now - _lastOn > EndAfter) End();
    }

    // SteamVR went (quit or gone): the session is over now - Orbit leaves with SteamVR, so the 10 minutes' wait never came and nothing was
    // ever learned (review 10-29)
    public void EndNow()
    {
        if (SessionAt >= 0) End();
    }

    void End()
    {
        if (_lastOn - SessionAt >= MinSession) { UsualMin = Ease(UsualMin, (float)((_lastOn - SessionAt) / 60)); Learned = true; }
        if (_drain.Count > 0)
        {
            float sum = 0;
            foreach (var v in _drain.Values) sum += v;
            UsualDrain = Ease(UsualDrain, sum / _drain.Count);
            Learned = true;
        }
        _drain.Clear();
        SessionAt = -1;
    }

    static float Ease(float old, float v) => old <= 0 ? v : old + (v - old) / 3;

    public void Saved() => Learned = false;

    public float Usual => UsualMin > 0 ? UsualMin : DefaultMin;

    // minutes a tracker lasts (-1: its charge not told)
    public float Lasts(SlimeVrLink.Tracker t)
    {
        if (t.Battery < 0) return -1;
        if (t.Connected && t.LeftMin > 0) return t.LeftMin;
        float drain = !float.IsNaN(t.Drain) ? t.Drain : UsualDrain > 0 ? UsualDrain : DefaultDrain;
        return t.Battery / drain * 60;
    }

    // what is left of the usual session now, minutes (between sessions: all of it)
    public float Left(double now) => SessionAt < 0 ? Usual : Math.Max(0, Usual - (float)(now - SessionAt) / 60);

    // it would run out before then (on its charger: no)
    public bool Short(SlimeVrLink.Tracker t, double now)
    {
        if (t.Charging) return false;
        float m = Lasts(t);
        return m >= 0 && m < Left(now) + Spare;
    }
}
