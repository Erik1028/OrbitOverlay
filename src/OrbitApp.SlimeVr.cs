using System;
using System.Collections.Generic;

namespace Orbit;

// SlimeVR's side of the app (Sys/SlimeVrLink.cs, Panels/WristSlimeVr.cs): its server is asked about the trackers only while a SlimeVR
// widget is on a watch page and the watch can be seen (SteamVR runs and the watch shows, or the settings show the watch) - kept 20 s after
// the watch went away, so a glance off and back does not connect again (SlimeVR logs every connection) - or while its alerts are on and
// SteamVR runs; else nothing is open. A reset goes out from the watch's second tap (OnSlimeReset, set in the constructor).
// The alerts (Erik 10-24; Sys/SlimeAlerts.cs, VRChat > SlimeVR alerts - never switched: on while a SlimeVR widget is on a page): the link
// stays open whenever SteamVR runs (its one small update a second), and while the headset is on a tracker's low battery, a tracker lost
// (and back) come as cards with a buzz in the watch's hand (one card a kind and one buzz a frame, however many trackers). Lying down (the
// head lies ~3 s, MathUtil.IsLyingDown) with SlimeVR connected: the widget puts its Yaw reset first (PanelData.SlimeLying) - and with the
// alerts on, a card offers it once per lying-down, its button asking first like the widget's. Nothing is ever reset by itself: only the
// watch's or the card's second tap sends one.
// The Body side (Erik 10-24; WristSlimeBody.cs): while it shows on a watch that can be seen, the link asks for the skeleton's bones too
// (20 a second; SlimeVrLink.WantPose) and the watch gets each pose as it comes; else they are not asked for (2 s after it closed).
// The put-on helper and the charge plan (Erik 10-26; Sys/SlimePutOn.cs, Sys/SlimeCharge.cs): the trackers just put on, the widget offers
// the full reset, then the mounting reset (with the alerts on a card offers the full reset, and names a tracker that would not last the
// session); the usual session and drain are learned from what the link sees and kept in the settings (SlimeVrConfig) when they change.
public sealed partial class OrbitApp
{
    readonly SlimeVrLink _slime = new();
    readonly SlimeAlerts _slimeAlerts = new();
    readonly List<SlimeAlerts.Note> _slimeNotes = new();
    Func<bool> _slimeYaw, _slimeFull;            // the cards' second taps (made once)
    readonly SlimePutOn _slimePutOn = new();
    SlimeCharge _slimeCharge;                    // (made with the settings' learned numbers)
    double _slimeSeen = -100;
    bool _slimePutOnCard;                        // the put-on card, waiting for the headset (the full reset still the step)

    // the charge plan's learned numbers into the settings (when they changed)
    void SaveSlimeLearned()
    {
        if (_slimeCharge is not { Learned: true }) return;
        C.SlimeVr ??= new SlimeVrConfig();
        (C.SlimeVr.UsualSessionMin, C.SlimeVr.UsualDrainPctH) = (MathF.Round(_slimeCharge.UsualMin, 1), MathF.Round(_slimeCharge.UsualDrain, 2));
        _slimeCharge.Saved();
        _cfg.MarkDirty();
        Log.Info($"slimevr: learned a usual session of {_slimeCharge.UsualMin:0} min, a drain of {_slimeCharge.UsualDrain:0.0} % an hour");
    }

    // SteamVR quit or is gone: the charge plan's session ends now (Orbit leaves with it: saved on the way out)
    void SlimeSessionOver()
    {
        _slimeCharge?.EndNow();
        SaveSlimeLearned();
    }

    void UpdateSlimeVr(double now)
    {
        bool want = C.Wrist.Face == "custom" && WatchPages.Any(C.Wrist, "slimevr");
        if (want && ((VrAfter(10) && _wrist?.Alpha > 0.02f) || now - _photoPreview < 3)) _slimeSeen = now;
        bool alerts = (C.SlimeVr?.Alerts ?? want) && VrAfter(10);          // (SlimeAlerts.On, its widget test already made)
        _slime.Active = (want && now - _slimeSeen < 20) || alerts;
        var s = _slime.Get();
        _data.SlimeVr = want ? s : null;
        // the charge plan's session and drain, learned (saved when they change); the trackers just put on
        var sc = C.SlimeVr;
        _slimeCharge ??= new SlimeCharge(sc?.UsualSessionMin ?? 0, sc?.UsualDrainPctH ?? 0);
        _slimeCharge.Update(now, _slime.Active ? s : null);
        SaveSlimeLearned();
        bool putOn = _slimePutOn.Update(now, _slime.Active ? s : null);
        if (putOn) Log.Info($"slimevr: the trackers put on - the full reset offered ({s.Connected} connected)");
        // the put-on card waits while the full reset is the step (put on with the headset off - the cards wait for your eyes - it came
        // to nothing: review 10-29)
        if (putOn) _slimePutOnCard = true;
        if (_slimePutOn.Now != SlimePutOn.Step.Full) _slimePutOnCard = false;
        (_data.SlimePutOn, _data.SlimePutOnAt, _data.SlimeCharge) = want ? (_slimePutOn.Now, _slimePutOn.At, _slimeCharge) : (SlimePutOn.Step.None, -1, null);
        bool body = want && _wrist != null && _wrist.SlimeBodyOn && now - _slimeSeen < 1;          // (on a watch in view now)
        _slime.WantPose = body;
        _data.SlimePose = body ? _slime.GetPose() : null;
        // lying down a while with SlimeVR's trackers there: the widget's Yaw reset first; with the alerts on, a card once per lying-down
        bool connected = s.State == SlimeVrLink.State.Ok && s.Dialect != SolarXr.Dialect.Unknown && s.Connected > 0;
        bool lying = _slimeAlerts.Lie(now, _vr.Connected && _vr.HmdValid && MathUtil.IsLyingDown(_vr.Hmd, _vr.OnFace), connected, out bool offer);
        _data.SlimeLying = lying && connected;
        if (!alerts) { _slimeAlerts.Forget(); _slimePutOnCard = false; return; }
        if (!_awake) return;                         // (the cards are for your eyes: with the headset off nothing moves on)
        bool buzz = offer, twice = false;            // (one buzz a frame, whatever it says)
        if (offer)
        {
            _notifyIn.Incoming.Enqueue(SlimeAlerts.YawCard(_slimeYaw ??= () => _slime.Reset(SlimeVrLink.ResetKind.Yaw)));
            Log.Info("slimevr: lying down - the Yaw reset offered on a card");
        }
        if (_slimePutOnCard && !lying)
        {
            _slimePutOnCard = false;
            buzz = true;
            _notifyIn.Incoming.Enqueue(SlimeAlerts.PutOnCard(_slimeFull ??= () => _slime.Reset(SlimeVrLink.ResetKind.Full), SlimeShortOnes(s, now)));
        }
        _slimeNotes.Clear();
        _slimeAlerts.Trackers(now, s, _slimeNotes);
        for (int i = 0; i < _slimeNotes.Count; i++)
        {
            var n = _slimeNotes[i];
            _notifyIn.Incoming.Enqueue(SlimeAlerts.Card(n));
            if (n.Kind != SlimeAlerts.Kind.Back) (buzz, twice) = (true, twice || n.Kind == SlimeAlerts.Kind.Lost);
            Log.Info($"slimevr alert: {n.Name}{(n.Count > 1 ? $" ({n.Count} trackers)" : "")} {(n.Kind == SlimeAlerts.Kind.Low ? $"battery {n.Battery} % (under {SlimeAlerts.LowPct} %)" : n.Kind == SlimeAlerts.Kind.Lost ? $"lost (status {n.Status})" : "back")}");
        }
        if (buzz) SlimeBuzz(twice);
    }

    // the trackers that would not last the usual session, their names joined ("Right ankle, Left ankle"; null: none) - the put-on card's
    string SlimeShortOnes(SlimeVrLink.Snapshot s, double now)
    {
        string names = null;
        foreach (var t in s.Trackers)
            if (_slimeCharge.Short(t, now)) names = names == null ? WristPanel.SlimeName(t) : names + ", " + WristPanel.SlimeName(t);
        return names;
    }

    // the watch's hand buzzes like it does for a friend - twice for a tracker lost (the second pulse a moment later: UpdateRoom)
    void SlimeBuzz(bool twice)
    {
        if (!_vr.Connected || !C.General.Haptics) return;
        _vr.Haptic(WatchHand, 0.7f, 0.05f);
        if (twice) _buzzAgainAt = Clock.Now + 0.16;
    }
}
