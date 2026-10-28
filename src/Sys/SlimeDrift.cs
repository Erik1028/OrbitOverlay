using System;
using System.Collections.Generic;

namespace Orbit;

// How fast each SlimeVR tracker drifts (Erik 10-25, the SlimeVR widget's Drift side: "melyik tracker mennyit és milyen gyorsan fordul
// el"). SlimeVR's Stay Aligned keeps every IMU tracker's heading true by turning it back a little at a time, and says how far it has
// turned each one since the last reset (StayAlignedTracker.yaw_correction_in_deg - the server's StayAlignedTrackerState.yawCorrection,
// which a reset sets to 0). That correction is the tracker's drift. The link keeps the last 10 minutes of it per tracker - a sample
// every 10 s - and says how fast it moved: degrees per 10 minutes, from the oldest sample in the window to the newest, once 2 minutes
// of them are there. A reset clears them (the correction starts from 0 again), as does the correction falling back to about 0 by
// itself (a reset the link did not hear of). Pure: the time comes in (the tools feed made-up minutes of it).
public sealed class SlimeDrift
{
    const int Ring = 64;
    const double Every = 10, Window = 10 * 60, MinSpan = 2 * 60;

    sealed class Track
    {
        public readonly double[] T = new double[Ring];
        public readonly float[] Y = new float[Ring];
        public int N, Head;                       // samples kept, where the next goes
        public float Last = float.NaN;            // the last correction seen
    }

    readonly Dictionary<(int, int), Track> _tracks = new();

    // a tracker's correction now (the link's 1 Hz updates; only every 10 s is kept)
    public void Add(double now, int device, int num, float yaw)
    {
        if (float.IsNaN(yaw)) return;
        if (!_tracks.TryGetValue((device, num), out var t)) _tracks[(device, num)] = t = new Track();
        if (!float.IsNaN(t.Last) && MathF.Abs(yaw) < 0.5f && MathF.Abs(t.Last) > 2) { t.N = 0; t.Head = 0; }
        t.Last = yaw;
        int newest = (t.Head - 1 + Ring) % Ring;
        if (t.N > 0 && now - t.T[newest] < Every) return;
        t.T[t.Head] = now;
        t.Y[t.Head] = yaw;
        t.Head = (t.Head + 1) % Ring;
        t.N = Math.Min(Ring, t.N + 1);
    }

    // degrees per 10 minutes (signed: the way the correction turns); NaN: not 2 minutes of it yet
    public float Rate(double now, int device, int num)
    {
        if (!_tracks.TryGetValue((device, num), out var t) || t.N < 2) return float.NaN;
        int newest = (t.Head - 1 + Ring) % Ring, oldest = -1;
        for (int k = 0; k < t.N; k++)
        {
            int i = (t.Head - t.N + k + Ring) % Ring;
            if (now - t.T[i] <= Window) { oldest = i; break; }
        }
        if (oldest < 0 || oldest == newest) return float.NaN;
        double span = t.T[newest] - t.T[oldest];
        return span < MinSpan ? float.NaN : (float)((t.Y[newest] - t.Y[oldest]) / span * 600);
    }

    public void Clear() => _tracks.Clear();
}
