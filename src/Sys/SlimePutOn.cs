using System;
using System.Collections.Generic;

namespace Orbit;

// The trackers just put on (Erik 10-26, the SlimeVR widget's put-on helper: "amikor a trackerek bekapcsolás után csatlakoznak, felajánlja
// a sorrendet: teljes reset, aztán felhelyezés-reset"): the widget then offers SlimeVR's order of things - a full reset first (standing
// straight), then the mounting reset - each still two taps (WristSlimeVr.cs; with the alerts on a card offers the full reset too).
// Put on means either
//  - SlimeVR v22 says no full reset since it started (its yaw reset guard, NEEDS_FULL_RESET) with a tracker on - the server started with
//    the trackers on (once per server: declined or given up, it is not offered again until the guard has been lifted or SlimeVR goes);
//  - or trackers come on after a while off: half of them or more (at least one; Erik's six: three) connected within Within (2 min),
//    each after OffFor (1 min) or more off - or new in SlimeVR's list after the first snapshot. Those already on in the first snapshot
//    are not new (Orbit started mid-session: nothing to offer).
// A tracker on its charger is not on; one asleep (v22's Sleeping: still a while) still is - waking up is not putting on. Then Full until a full reset of the whole body is done after it (Mount next, unless v22's mounting
// is manual), GiveUp (10 min) or every tracker off again; Mount until a mounting reset is done after the full one or MountFor (2 min).
// SlimeVR not connected: everything forgotten. Pure: the time and the snapshots come in (the tools feed made-up ones).
public sealed class SlimePutOn
{
    public const double OffFor = 60, Within = 120, GiveUp = 600, MountFor = 120;

    public enum Step { None, Full, Mount }

    public Step Now { get; private set; }
    public double At { get; private set; } = -1;     // when this step began

    sealed class Seen { public bool On; public double OffSince = -1; public bool InLast; }

    readonly Dictionary<(int, int), Seen> _seen = new();
    readonly List<double> _came = new();                // when trackers came on, the last Within
    SlimeVrLink.Snapshot _of;
    bool _first = true, _guardUsed;
    int _on, _listed;

    // every frame: the snapshot (null: none). true the frame the trackers count as put on (the alerts' card)
    public bool Update(double now, SlimeVrLink.Snapshot s)
    {
        if (s == null || s.State != SlimeVrLink.State.Ok || s.Dialect == SolarXr.Dialect.Unknown) { Forget(); return false; }
        if (!ReferenceEquals(s, _of))
        {
            _of = s;
            (_on, _listed) = (0, s.Trackers.Count);
            foreach (var x in _seen.Values) x.InLast = false;
            foreach (var t in s.Trackers)
            {
                bool on = (t.Connected || t.Status == SlimeVrLink.Sleeping) && !t.Charging;
                if (on) _on++;
                if (!_seen.TryGetValue((t.Device, t.Num), out var x))
                {
                    _seen[(t.Device, t.Num)] = x = new Seen { On = on, OffSince = on ? -1 : now };
                    if (on && !_first) _came.Add(now);
                }
                else if (on && !x.On)
                {
                    if (x.OffSince >= 0 && now - x.OffSince >= OffFor) _came.Add(now);
                    (x.On, x.OffSince) = (true, -1);
                }
                else if (!on && x.On) (x.On, x.OffSince) = (false, now);
                x.InLast = true;
            }
            foreach (var x in _seen.Values)                     // gone from the list: off since now
                if (!x.InLast && x.On) (x.On, x.OffSince) = (false, now);
            _first = false;
            if (s.YawGuard == 0) _guardUsed = false;            // (a full reset lifted it: the next server start may offer again)
        }
        while (_came.Count > 0 && now - _came[0] > Within) _came.RemoveAt(0);         // (oldest first; no lambda a frame)
        bool began = false;
        if (Now == Step.None)
        {
            int need = Math.Max(1, (_listed + 1) / 2);
            bool guard = s.Dialect == SolarXr.Dialect.V22 && s.YawGuard == 1 && _on > 0 && !_guardUsed;
            if (guard || (_came.Count >= need && _on >= need))
            {
                (Now, At, began) = (Step.Full, now, true);
                if (guard) _guardUsed = true;
                _came.Clear();
            }
        }
        else if (Now == Step.Full)
        {
            if (s.LastKind == 1 && s.LastAt >= At && SlimeGroups.Of(s.LastParts) == SlimeGroups.All)
            {
                bool manual = s.Dialect == SolarXr.Dialect.V22 && s.MountMethod is 0 or 1;
                (Now, At) = manual ? (Step.None, -1) : (Step.Mount, now);
            }
            else if (now - At > GiveUp || _on == 0) (Now, At) = (Step.None, -1);
        }
        else if ((s.LastKind == 2 && s.LastAt >= At) || now - At > MountFor || _on == 0) (Now, At) = (Step.None, -1);
        return began;
    }

    public void Forget()
    {
        if (_of == null && _seen.Count == 0 && Now == Step.None) return;
        _seen.Clear();
        _came.Clear();
        (_of, _first, _guardUsed, Now, At, _on, _listed) = (null, true, false, Step.None, -1, 0, 0);
    }
}
