using System;

namespace Orbit;

// The Internet widget's side of the app (Sys/NetWatch.cs, Panels/WristNet.cs; Erik 10-29): the pings run only while an Internet widget is
// on a watch page and SteamVR runs (or the settings show the watch) - all the time then, not only while the watch is seen: a stall is
// caught when it happens. Its cards (on unless switched off in its opened view - NetConfig.Alerts), with the headset on:
//  - "No internet" after 3 s without an answer (the router answering or not says which side), with a buzz in the watch's hand
//  - the stall over: "Internet back after ..." (after that card), else "Internet stalled ..." - only one worth a word (2 s or more, or a
//    second without an answer); at most one such card a minute (a line that flaps would fill the panel)
//  - VRChat dropped you (its log): whether the internet stalled with it - the stall's time and length - or was fine, with a buzz
public sealed partial class OrbitApp
{
    readonly NetWatch _net = new();
    double _netCardAt = double.NegativeInfinity;

    void UpdateNet(double now)
    {
        bool widget = C.Wrist.Face == "custom" && WatchPages.Any(C.Wrist, NetWatch.Kind);
        _net.Active = widget && (VrAfter(6) || now - _photoPreview < 3);
        _data.Net = _net.Active ? _net.Report : null;
        bool cards = widget && NetWatch.AlertsOn(C) && VrAfter(6);
        while (_net.Notes.TryDequeue(out var n))
        {
            if (!cards) continue;
            if (n.Say is NetTrack.Say.Back or NetTrack.Say.Stalled && !n.Kick)
            {
                if (now - _netCardAt < 60) continue;
                _netCardAt = now;
            }
            var card = NetCards.Card(n);
            if (card == null) continue;
            _notifyIn.Incoming.Enqueue(card);
            if (n.Kick || n.Say == NetTrack.Say.Down) AlertBuzz(WatchHand);
        }
    }
}

// what the cards say (the tools draw them too)
public static class NetCards
{
    public static Notification Card(NetWatch.Note n)
    {
        var e = n.Event;
        string title, content;
        if (n.Kick)
        {
            title = Lang.T("VRChat dropped you");
            content = !n.KickStall || e == null ? Lang.T("The internet was fine - it was VRChat's side.")
                : e.RouterLost ? Lang.F("The network went at {0} ({1}) - the router did not answer either.", e.At.ToString("t", System.Globalization.CultureInfo.CurrentCulture), Dur(e.Seconds))
                : Lang.F("The internet stalled at {0} ({1}) - the router was fine.", e.At.ToString("t", System.Globalization.CultureInfo.CurrentCulture), Dur(e.Seconds));
        }
        else if (n.Say == NetTrack.Say.Down)
        {
            bool lan = n.State == NetState.NoRouter;
            title = Lang.T(lan ? "No network" : "No internet");
            content = Lang.T(lan ? "The router does not answer either - the cable, the adapter or the router itself." : "The router answers - the line beyond it is down.");
        }
        else if (e != null && n.Say is NetTrack.Say.Back or NetTrack.Say.Stalled)
        {
            title = n.Say == NetTrack.Say.Back ? Lang.F("Internet back after {0}", Dur(e.Seconds)) : Lang.F("Internet stalled {0}", Dur(e.Seconds));
            string what = e.Lost > 0 ? Lang.F("{0} without an answer", Dur(e.Lost)) : Lang.F("slowest answer {0}", Ms(e.Worst));
            content = Lang.F(e.RouterLost ? "{0} - the router was gone too." : "{0} - the router was fine.", what);
        }
        else return null;
        return new Notification
        {
            Source = "Internet", Title = title, Content = content, Timeout = n.Kick ? 10 : 6, Volume = 0.8f,
            Icon = Theme.Classic ? null : Alerts.NetIcon(),       // a retro card keeps its own icon
        };
    }

    // "4 s", "1 min 12 s", "2 h 5 min" (the language's)
    public static string Dur(double s)
    {
        int n = (int)Math.Max(0, Math.Round(s));
        if (n < 60) return Lang.F("{0} s", n);
        if (n < 3600) return n % 60 == 0 ? Lang.F("{0} min", n / 60) : Lang.F("{0} min {1} s", n / 60, n % 60);
        return Lang.F("{0} h {1} min", n / 3600, n / 60 % 60);
    }

    // "38 ms", "1.4 s" (from a second up)
    public static string Ms(int ms) => ms < 0 ? "–" : ms < 1000 ? Lang.F("{0} ms", ms) : Lang.F("{0:0.0} s", ms / 1000.0);
}
