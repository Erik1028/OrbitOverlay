using System;

namespace Orbit;

// Unity's VRChat builds and uploads (Sys/UnityLink.cs, Panels/WristUnity.cs; Erik 11-28 "3 is"): listened to while SteamVR runs (or the
// settings show a Unity widget) - whether a Unity widget is on a page or not: the cards are the point. Its cards (on unless switched off in
// the widget's opened view - UnityConfig.Alerts), with the headset on: a build done (a Build and Test's: VRChat is starting), a build
// failed (a buzz), uploaded to VRChat (a buzz: you were waiting for it), an upload failed (a buzz).
public sealed partial class OrbitApp
{
    readonly UnityLink _unity = new();

    void UpdateUnity(double now)
    {
        bool widget = C.Wrist.Face == "custom" && WatchPages.Any(C.Wrist, UnityLink.Kind);
        _unity.Active = VrAfter(6) || widget && now - _photoPreview < 3;
        _data.Unity = _unity.Active ? _unity.Report : null;
        bool cards = UnityLink.AlertsOn(C) && VrAfter(6);
        while (_unity.Notes.TryDequeue(out var n))
        {
            if (!cards) continue;
            var card = UnityCards.Card(n);
            if (card == null) continue;
            _notifyIn.Incoming.Enqueue(card);
            if (n.State is UnityState.BuildFailed or UnityState.UploadFailed or UnityState.Uploaded) AlertBuzz(WatchHand);
        }
    }
}

// what the cards say (the tools draw them too)
public static class UnityCards
{
    public static Notification Card(UnityLink.Note n)
    {
        string what = n.Project ?? "Unity";
        string took = n.Secs >= 1 ? WristPanel.UnityDuration(n.Secs) : null;
        string err = string.IsNullOrWhiteSpace(n.Error) ? null : n.Error.Length > 160 ? n.Error[..160] + "…" : n.Error;
        (string title, string content) = n.State switch
        {
            UnityState.Built => (Lang.T("Build done"), took != null ? Lang.F("{0} · {1}", what, took) : what),
            UnityState.BuildFailed => (Lang.T("Build failed"), err ?? Lang.F("{0} - see Unity's console.", what)),
            UnityState.Uploaded => (Lang.T("Uploaded to VRChat"), took != null ? Lang.F("{0} · {1}", what, took) : what),
            UnityState.UploadFailed => (Lang.T("Upload failed"), err ?? Lang.F("{0} - see Unity's console.", what)),
            _ => (null, null),
        };
        if (title == null) return null;
        bool bad = n.State is UnityState.BuildFailed or UnityState.UploadFailed;
        return new Notification
        {
            Source = "Unity", Title = title, Content = content, Timeout = bad ? 12 : 7, Volume = 0.8f,
            Icon = Theme.Classic ? null : Alerts.UnityIcon(bad ? Alerts.PrinterMark.Warn : Alerts.PrinterMark.Done),
        };
    }
}
