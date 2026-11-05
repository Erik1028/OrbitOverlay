using System;
using System.Diagnostics;
using System.IO;
using Valve.VR;

namespace Orbit;

// The FBTcal widget's side of the app (Sys/FbtWatch.cs, Panels/WristFbt.cs; Erik 10-29): FBTcal is looked at only while an FBTcal widget
// is on a watch page and SteamVR runs (or the settings show the watch) - all the time then, not only while the watch is seen: VRChat's
// calibration is caught when it happens. Its cards (on unless switched off in its opened view - FbtConfig.Alerts), with the headset on:
//  - VRChat calibrating and FBTcal holding nothing 3 s into it - what is in the way (not running, no driver, no pose), with a buzz: lying
//    down, that calibration would take the bed for the floor
//  - a capture's end (FBTcal 1.2+, wherever it was started): saved, or its problems (with a buzz - save it anyway or discard it in the
//    opened view), discarded, cancelled, no trackers, not saved
// Its buttons: FBTcal's own tab in the SteamVR dashboard, or start FBTcal; FBTcal 1.2+'s commands (a capture with SlimeVR's full reset
// when SlimeVR is connected: the tab's first step for a capture).
public sealed partial class OrbitApp
{
    readonly FbtWatch _fbt = new();

    void UpdateFbt(double now)
    {
        bool widget = C.Wrist.Face == "custom" && WatchPages.Any(C.Wrist, FbtWatch.Kind);
        _fbt.Active = widget && (VrAfter(6) || now - _photoPreview < 3);
        _data.Fbt = _fbt.Active ? _fbt.Report : null;
        if (widget) _wrist.FbtSlimeReset = SlimeConnected();
        bool cards = widget && FbtWatch.AlertsOn(C) && VrAfter(6);
        while (_fbt.Notes.TryDequeue(out var n))
        {
            if (!cards) continue;
            var card = n.Say switch
            {
                FbtTrack.Say.NotHeld => FbtCards.Card(n),
                FbtTrack.Say.Capture => FbtCards.Capture(n),
                _ => null,
            };
            if (card == null) continue;
            _notifyIn.Incoming.Enqueue(card);
            if (n.Say == FbtTrack.Say.NotHeld || n.End is FbtCaptureEnd.Problems or FbtCaptureEnd.NoTrackers or FbtCaptureEnd.SaveFailed) AlertBuzz(WatchHand);
        }
    }

    // SlimeVR's server there with trackers (its link runs while a SlimeVR widget is on a page, or its cards are on)
    bool SlimeConnected()
    {
        if (!_slime.Active) return false;
        var s = _slime.Get();
        return s.State == SlimeVrLink.State.Ok && s.Dialect != SolarXr.Dialect.Unknown && s.Connected > 0;
    }

    // FBTcal 1.2+'s own buttons (the widget asked for the capture twice); a capture goes with SlimeVR's full reset when SlimeVR is connected
    bool FbtCommand(string command)
    {
        bool sent = _fbt.Send(command);
        if (sent && command == "capture" && SlimeConnected())
        {
            bool reset = _slime.Reset(SlimeVrLink.ResetKind.Full);
            Log.Info("fbtcal: the capture with SlimeVR's full reset" + (reset ? "" : " (not taken)"));
        }
        return sent;
    }

    // the widget's button: FBTcal running - its tab in the SteamVR dashboard; else the installed one started (it finds SteamVR itself)
    bool OpenFbt()
    {
        var r = _fbt.Report;
        if (r == null) return false;
        if (r.Running)
        {
            ulong h = 0;
            var err = _vr.Connected ? OpenVR.Overlay.FindOverlay(FbtWatch.Panel, ref h) : EVROverlayError.RequestFailed;
            if (err != EVROverlayError.None) { Log.Info($"fbtcal: its tab is not there ({err})"); return false; }
            OpenVR.Overlay.ShowDashboard(FbtWatch.Panel);
            Log.Info("fbtcal: its tab opened");
            return true;
        }
        if (r.Exe == null) return false;
        try
        {
            Process.Start(new ProcessStartInfo(r.Exe) { UseShellExecute = true, WorkingDirectory = Path.GetDirectoryName(r.Exe) })?.Dispose();
            Log.Info("fbtcal: started " + r.Exe);
            return true;
        }
        catch (Exception e)
        {
            Log.Info("fbtcal: start: " + e.Message);
            return false;
        }
    }
}

// what the cards say (the tools draw them too)
public static class FbtCards
{
    public static Notification Card(FbtWatch.Note n) => new()
    {
        Source = "FBTcal",
        Title = Lang.T("FBTcal is not holding the pose"),
        Content = Lang.T(n.Why switch
        {
            FbtState.NotInstalled => "FBTcal is not installed - stand for this calibration.",
            FbtState.Off => "FBTcal is not running - stand for this one, or start it on the watch.",
            FbtState.NoDriver => "SteamVR has not loaded FBTcal's driver - stand for this one, then restart SteamVR.",
            FbtState.NoPose => "FBTcal has no standing pose yet - capture one on its panel.",
            _ => "VRChat is calibrating, but FBTcal did not take over - look at its panel.",
        }),
        Timeout = 10, Volume = 0.8f,
        Icon = Theme.Classic ? null : Alerts.FbtIcon(),     // a retro card keeps its own icon
    };

    // a capture's end (the problems in FBTcal's own words: English)
    public static Notification Capture(FbtWatch.Note n)
    {
        (string title, string content) = n.End switch
        {
            FbtCaptureEnd.Saved => (Lang.T("Standing pose saved"), Lang.F("{0} trackers - FBTcal uses it from now on.", n.Trackers)),
            FbtCaptureEnd.Problems => (Lang.T("The capture has a problem"), Lang.F("{0} - save it anyway or discard it on the watch.", n.Problems ?? "?")),
            FbtCaptureEnd.Discarded => (Lang.T("Capture discarded"), Lang.T("The old pose stays.")),
            FbtCaptureEnd.Cancelled => (Lang.T("Capture cancelled"), Lang.T("The old pose stays.")),
            FbtCaptureEnd.NoTrackers => (Lang.T("No trackers in SteamVR"), Lang.T("FBTcal can't capture without them.")),
            FbtCaptureEnd.SaveFailed => (Lang.T("The pose was not saved"), Lang.T("Details in FBTcal's log.")),
            _ => (null, null),
        };
        if (title == null) return null;
        return new Notification
        {
            Source = "FBTcal", Title = title, Content = content, Timeout = n.End == FbtCaptureEnd.Problems ? 12 : 6, Volume = 0.8f,
            Icon = Theme.Classic || n.End is FbtCaptureEnd.Saved or FbtCaptureEnd.Discarded or FbtCaptureEnd.Cancelled ? null : Alerts.FbtIcon(),     // (the warning's)
        };
    }
}
