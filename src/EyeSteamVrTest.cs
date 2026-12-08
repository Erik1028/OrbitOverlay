using System;
using System.Collections.Generic;
using System.IO;
using System.IO.MemoryMappedFiles;
using System.Linq;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Text.Json;
using Valve.VR;

namespace Orbit;

// --snapshot's checks of SteamVR's own eye tracking (Sys/EyeGaze.cs FeedSteamVr, VrSession.ReadEyes / SteamVrEyes; Erik 12-08: his
// partner's Steam Frame on Steam Link): VREyeTrackingData_t laid out as SteamVR 2.18's openvr.h (40 bytes, the openness at 28, its flag
// at 36); a look in the room turned into the head of its moment and back exactly; a blink by the openness; a reading repeated is no new
// look; Virtual Desktop first while it gives looks, SteamVR's after SteamVrAfter (a map name of the checks' own: never Virtual
// Desktop's real map); the action manifest's eyetracking action and the bindings that carry it (the Frame's headset, a headset on Steam
// Link, SteamVR's fallback), the Frame's controllers bound for every action of Orbit's - their paths checked against SteamVR's own
// profile of the controller when SteamVR is installed here.
static class EyeSteamVrTools
{
    static float YawOf(Vector3 d) => MathF.Atan2(d.X, -d.Z) * 180 / MathF.PI;
    static float PitchOf(Vector3 d) => MathF.Asin(Math.Clamp(d.Y, -1, 1)) * 180 / MathF.PI;

    // a look yaw / pitch degrees in the head (-Z ahead), as a unit vector
    static Vector3 Look(float yawDeg, float pitchDeg)
    {
        float y = yawDeg * MathF.PI / 180, p = pitchDeg * MathF.PI / 180;
        return Vector3.Normalize(new Vector3(MathF.Sin(y) * MathF.Cos(p), MathF.Sin(p), -MathF.Cos(y) * MathF.Cos(p)));
    }

    // what SteamVR would give for that look on that head: the ray in the room, its target 2 m out
    static VREyeTrackingData_t Data(in Matrix4x4 head, Vector3 look, Vector3 origin, float openL = 1, float openR = 1, bool lids = true)
    {
        var o = Vector3.Transform(origin, head);
        var t = o + Vector3.TransformNormal(look, head) * 2;
        return new VREyeTrackingData_t
        {
            bActive = true, bValid = true, bTracked = true,
            vGazeOrigin = new HmdVector3_t { v0 = o.X, v1 = o.Y, v2 = o.Z }, vGazeTarget = new HmdVector3_t { v0 = t.X, v1 = t.Y, v2 = t.Z },
            flEyeOpenness0 = openL, flEyeOpenness1 = openR, bEyeOpennessValid = lids,
        };
    }

    public static int Checks(Action<string, bool> Want)
    {
        int bad = 0;
        void W(string line, bool ok) { if (!ok) bad++; Want(line, ok); }

        // ---- the struct as SteamVR 2.18 has it ----
        int size = Marshal.SizeOf<VREyeTrackingData_t>();
        int oOrigin = (int)Marshal.OffsetOf<VREyeTrackingData_t>(nameof(VREyeTrackingData_t.vGazeOrigin));
        int oOpen = (int)Marshal.OffsetOf<VREyeTrackingData_t>(nameof(VREyeTrackingData_t.flEyeOpenness0));
        int oValid = (int)Marshal.OffsetOf<VREyeTrackingData_t>(nameof(VREyeTrackingData_t.bEyeOpennessValid));
        W($"steamvr eyes: VREyeTrackingData_t {size} bytes (want {VrSession.EyeDataSize}), the ray at {oOrigin} (want 4), the openness at {oOpen} (want 28), its flag " +
          $"at {oValid} (want 36), the old size {VrSession.EyeDataSizeOld} = the ray's end {oOpen}",
          size == VrSession.EyeDataSize && oOrigin == 4 && oOpen == 28 && oValid == 36 && oOpen == VrSession.EyeDataSizeOld);

        // ---- a look in the room onto the head of its moment, and back ----
        var head = Matrix4x4.CreateFromYawPitchRoll(30 * MathF.PI / 180, -10 * MathF.PI / 180, 5 * MathF.PI / 180);
        head.Translation = new Vector3(0.4f, 1.62f, -0.3f);
        var look = Look(12, -7);
        var between = new Vector3(0, 0.01f, -0.06f);
        bool from = SteamVrEyes.From(Data(head, look, between), head, true, out var e);
        var back = Vector3.Normalize(Vector3.TransformNormal(e.Dir, e.Head));
        var want = Vector3.Normalize(Vector3.TransformNormal(look, head));
        float err = MathF.Acos(Math.Clamp(Vector3.Dot(back, want), -1, 1)) * 180 / MathF.PI;
        var nan = Data(head, look, between);
        nan.vGazeTarget = nan.vGazeOrigin;
        bool noRay = !SteamVrEyes.From(nan, head, true, out _);
        nan.vGazeOrigin.v0 = float.NaN;
        bool noNumbers = !SteamVrEyes.From(nan, head, true, out _);
        W($"steamvr eyes: a look 12 deg right, 7 down on a head turned 30 / -10 / 5 deg -> {YawOf(e.Dir):0.00} / {PitchOf(e.Dir):0.00} in the head {from} (want 12.00 / " +
          $"-7.00 True), between the eyes {e.Origin.Y:0.000} {e.Origin.Z:0.000} (want 0.010 -0.060), back in the room {err:0.0000} deg off (want 0); no ray {noRay}, " +
          $"numbers that are none {noNumbers} (want True True)",
          from && MathF.Abs(YawOf(e.Dir) - 12) < 0.01f && MathF.Abs(PitchOf(e.Dir) + 7) < 0.01f && Vector3.Distance(e.Origin, between) < 1e-4f && err < 0.01f &&
          noRay && noNumbers);

        // ---- the reading's way through EyeGaze: a look (SteamVR's, no latency, its head kept), the same again, a blink, the lids unknown ----
        var g = new EyeGaze();
        double t = 10;
        SteamVrEyes.From(Data(head, Look(5, 0), between), head, true, out var r1);
        g.FeedSteamVr(r1, t);
        bool took = g.Valid && g.Fresh && g.Source == EyeSource.SteamVR && g.LatencyNow == 0 && g.SampleHead == head && MathF.Abs(YawOf(g.RawDir) - 5) < 0.01f;
        g.FeedSteamVr(r1, t += 0.011);
        bool again = !g.NewReading && !g.Fresh && g.Valid;
        SteamVrEyes.From(Data(head, Look(5, 0), between, 0.05f, 0.1f), head, true, out var shut);
        g.FeedSteamVr(shut, t += 0.011);
        bool blink = g.NewReading && !g.Fresh && g.Valid;
        SteamVrEyes.From(Data(head, Look(-8, 0), between), head, true, out var open);
        g.FeedSteamVr(open, t += 0.011);
        bool tail = !g.Fresh;                                               // (BlinkTail after the lids open)
        SteamVrEyes.From(Data(head, Look(-8.5f, 0), between), head, true, out var open2);
        g.FeedSteamVr(open2, t += EyeGaze.BlinkTail + 0.01);
        bool after = g.Fresh && MathF.Abs(YawOf(g.RawDir) + 8.5f) < 0.01f;
        SteamVrEyes.From(Data(head, Look(3, 0), between, 0.05f, 0.05f, lids: false), head, true, out var noLids);
        g.FeedSteamVr(noLids, t += 0.011);
        bool unknownLids = g.Fresh && MathF.Abs(YawOf(g.RawDir) - 3) < 0.01f;
        SteamVrEyes.From(Data(head, Look(3, 0), between, 0.05f, 0.05f), head, false, out var oldRuntime);
        bool oldNoLids = !oldRuntime.OpenValid && oldRuntime.OpenL == 1;
        double last = t;
        for (int i = 0; i < 300; i++) g.FeedSteamVr(noLids, t += 0.011);    // (the same again for 3.3 s: a stalled stream)
        bool stall = !g.Valid && t - last > EyeGaze.HoldShut;
        W($"steamvr eyes: a look taken {took} (SteamVR's, no latency, its head kept); the same reading again no new look {again}; shut eyes (open 0.05 / 0.10) " +
          $"no look, the last held {blink}; the first open reading skipped {tail}, then taken {after}; the lids not known: no blink {unknownLids}, an old " +
          $"SteamVR's 28 bytes: none {oldNoLids}; a stream that stalls let go after {EyeGaze.HoldShut} s {stall} (want True each)",
          took && again && blink && tail && after && unknownLids && oldNoLids && stall);

        // ---- the two sources: Virtual Desktop first while it gives looks, SteamVR's when it stops - a map of the checks' own written
        // as Virtual Desktop writes its (never its real map) ----
        var g2 = new EyeGaze { MapOf = $"Orbit.EyeSteamVrTest.{Environment.ProcessId}" };
        int asked = 0;
        bool give = true;
        g2.SteamVr = (out SteamVrEyes x) =>
        {
            asked++;
            x = default;
            return give && SteamVrEyes.From(Data(head, Look(-15, 2), between), head, true, out x);
        };
        static EyeGaze.FaceState Face(float yawDeg)
        {
            var s = new EyeGaze.FaceState { LeftEyeIsValid = 1, RightEyeIsValid = 1, LeftEyeConfidence = 1, RightEyeConfidence = 1 };
            var o = Quaternion.CreateFromAxisAngle(Vector3.UnitY, -yawDeg * MathF.PI / 180);
            s.LeftEyePose = new EyeGaze.Pose { Orientation = o, Position = new Vector3(-0.032f, 0, 0) };
            s.RightEyePose = new EyeGaze.Pose { Orientation = o, Position = new Vector3(0.032f, 0, 0) };
            return s;
        }
        double u = 100;
        // no map: SteamVR's look, asked each frame
        for (int i = 0; i < 5; i++) g2.Update(u += 0.011, true);
        bool viaSteamVr = g2.Valid && g2.Source == EyeSource.SteamVR && g2.SteamVrPresent && !g2.Present && MathF.Abs(YawOf(g2.RawDir) + 15) < 0.01f && asked == 5;
        // the map comes (found at the next look for it, 5 s on) and gives new looks each frame: SteamVR not asked
        bool vdFirst = false, vdBack = false;
        int askedVd = -1, lostAsks = -1;
        bool gone = false;
        using (var map = MemoryMappedFile.CreateNew(g2.MapOf, EyeGaze.Size))
        using (var acc = map.CreateViewAccessor(0, EyeGaze.Size))
        {
            var f = Face(20);
            acc.Write(0, ref f);
            for (int i = 0; i < 500 && !g2.Present; i++) g2.Update(u += 0.011, true);
            int asked0 = asked;
            for (int i = 0; i < 60; i++)
            {
                f = Face(20 + i * 0.01f);
                acc.Write(0, ref f);
                g2.Update(u += 0.011, true);
            }
            askedVd = asked - asked0;
            vdFirst = g2.Present && g2.Source == EyeSource.VirtualDesktop && MathF.Abs(YawOf(g2.RawDir) - 20.59f) < 0.05f && askedVd == 0;
            // Virtual Desktop stops writing (the streamer without a headset): SteamVR's again after SteamVrAfter
            for (int i = 0; i < 60; i++) g2.Update(u += 0.011, true);
            vdBack = g2.Source == EyeSource.SteamVR && g2.Valid;
            // SteamVR answering nothing either: asked each frame for 2 s, then once a second; the look let go
            give = false;
            int asked1 = asked;
            for (int i = 0; i < 300; i++) g2.Update(u += 0.011, true);      // 3.3 s
            lostAsks = asked - asked1;
            gone = !g2.Valid && !g2.SteamVrPresent;
        }
        g2.Dispose();
        W($"steamvr eyes: no Virtual Desktop - SteamVR's look {viaSteamVr}; Virtual Desktop's map giving looks - its looks, SteamVR asked {askedVd} times " +
          $"(want 0) {vdFirst}; the map gone still - SteamVR's again after {EyeGaze.SteamVrAfter} s {vdBack}; SteamVR answering nothing asked {lostAsks} times in " +
          $"3.3 s (want 2 s of frames, then once a second: 180-200), the look let go {gone}",
          viaSteamVr && vdFirst && vdBack && lostAsks is >= 150 and < 200 && gone);

        // ---- the action manifest and the bindings the app ships ----
        string assets = Path.Combine(AppContext.BaseDirectory, "assets");
        try
        {
            using var man = JsonDocument.Parse(File.ReadAllText(Path.Combine(assets, "actions.json")));
            var actions = man.RootElement.GetProperty("actions").EnumerateArray().Select(a => (a.GetProperty("name").GetString(), a.GetProperty("type").GetString())).ToList();
            bool eyesAction = actions.Contains(("/actions/orbit/in/eyes", "eyetracking"));
            var defaults = man.RootElement.GetProperty("default_bindings").EnumerateArray()
                .ToDictionary(b => b.GetProperty("controller_type").GetString(), b => b.GetProperty("binding_url").GetString());
            int eyeBound = 0;
            foreach (var hmd in new[] { "frame_hmd", "remote_hmd", "generic_hmd" })
            {
                if (!defaults.TryGetValue(hmd, out var url)) continue;
                using var b = JsonDocument.Parse(File.ReadAllText(Path.Combine(assets, url)));
                if (b.RootElement.GetProperty("controller_type").GetString() != hmd) continue;
                var eye = b.RootElement.GetProperty("bindings").GetProperty("/actions/orbit").GetProperty("eyetracking")[0];
                if (eye.GetProperty("path").GetString() == "/user/head/eyetracking" && eye.GetProperty("output").GetString() == "/actions/orbit/in/eyes") eyeBound++;
            }
            // the Frame's controllers: every action of Orbit's but the eyes bound, on paths its profile has (when SteamVR is here to ask)
            using var fc = JsonDocument.Parse(File.ReadAllText(Path.Combine(assets, defaults.GetValueOrDefault("frame_controller", "bindings_frame_controller.json"))));
            var set = fc.RootElement.GetProperty("bindings").GetProperty("/actions/orbit");
            var outs = set.GetProperty("poses").EnumerateArray().Select(p => p.GetProperty("output").GetString())
                .Concat(set.GetProperty("haptics").EnumerateArray().Select(p => p.GetProperty("output").GetString()))
                .Concat(set.GetProperty("sources").EnumerateArray().SelectMany(s => s.GetProperty("inputs").EnumerateObject().Select(i => i.Value.GetProperty("output").GetString())))
                .ToHashSet();
            var missing = actions.Where(a => a.Item2 != "eyetracking" && !outs.Contains(a.Item1)).Select(a => a.Item1).ToList();
            var paths = set.GetProperty("poses").EnumerateArray().Concat(set.GetProperty("haptics").EnumerateArray()).Concat(set.GetProperty("sources").EnumerateArray())
                .Select(p => p.GetProperty("path").GetString()).ToList();
            string profile = @"C:\Program Files (x86)\Steam\steamapps\common\SteamVR\drivers\frame_controller\resources\input\frame_controller_profile.json";
            int unknown = -1;
            if (File.Exists(profile))
            {
                using var pj = JsonDocument.Parse(File.ReadAllText(profile));
                var known = pj.RootElement.GetProperty("input_source").EnumerateObject().Select(p => p.Name).ToHashSet();
                unknown = paths.Count(p => !known.Contains(p.Replace("/user/hand/left", "").Replace("/user/hand/right", "")));
            }
            // the manifest an older SteamVR gets (VrSession.SetupInput): the same actions but the eyes, the controllers' bindings
            using var alt = JsonDocument.Parse(File.ReadAllText(Path.Combine(assets, "actions_noeyes.json")));
            var altActions = alt.RootElement.GetProperty("actions").EnumerateArray().Select(a => a.GetProperty("name").GetString()).ToList();
            var altBindings = alt.RootElement.GetProperty("default_bindings").EnumerateArray().Select(b => b.GetProperty("controller_type").GetString()).ToList();
            bool altOk = altActions.SequenceEqual(actions.Where(a => a.Item2 != "eyetracking").Select(a => a.Item1)) &&
                         altBindings.SequenceEqual(defaults.Keys.Where(k => !k.EndsWith("_hmd")));
            W($"steamvr eyes: the manifest without the eyes (an older SteamVR) the same otherwise {altOk}", altOk);
            // the Frame's trigger and grip: buttons at a threshold of the pull (12-08: in "trigger" mode the click needed a hard pull)
            int light = set.GetProperty("sources").EnumerateArray().Count(s => s.GetProperty("path").GetString() is { } sp &&
                (sp.EndsWith("/input/trigger") || sp.EndsWith("/input/grip")) && s.GetProperty("mode").GetString() == "button" &&
                s.TryGetProperty("parameters", out var pa) && float.Parse(pa.GetProperty("click_activate_threshold").GetString(),
                System.Globalization.CultureInfo.InvariantCulture) <= 0.6f);
            W($"steamvr eyes: the Frame's trigger and grip click at a pull of 0.6 or less {light} of 4", light == 4);
            W($"steamvr eyes: the manifest's eyetracking action {eyesAction}; bound on the Frame's headset, Steam Link's, SteamVR's fallback {eyeBound} of 3; the " +
              $"Frame's controllers: actions not bound {missing.Count} ({string.Join(", ", missing)}), paths its profile lacks {(unknown < 0 ? "- (SteamVR not here)" : unknown)} (want 0)",
              eyesAction && eyeBound == 3 && missing.Count == 0 && unknown <= 0);
        }
        catch (Exception x) { W("steamvr eyes: the manifest and bindings read - " + x.GetType().Name + ": " + x.Message, false); }
        return bad;
    }
}
