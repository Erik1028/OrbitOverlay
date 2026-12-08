using System;

namespace Orbit;

// The printer widget's side of the app (Sys/BambuLink.cs, Panels/WristPrinter.cs; Erik 11-28 "3D-nyomtató widget"): the printer is
// talked to only while a printer widget is on a watch page and SteamVR runs (or the settings show the watch) - all the time then, not
// only while the watch is seen: a print's end is caught when it happens. Its camera only while its picture is in view (the widget's
// 2x2 card or its opened view drew it a moment ago: WristPanel.PrinterCameraAt). Its cards (on unless switched off in its opened view -
// PrinterConfig.Alerts), with the headset on: a print finished (with a buzz: take it off the plate), failed (a buzz), cancelled, paused
// (a buzz: the filament ran out, or the printer wants you).
// What the app keeps of the printer (the config's, once an access code was typed): where it announces itself now (DHCP gave it another
// address), and its TLS certificate at the first connection (BambuLink checks it from then on).
public sealed partial class OrbitApp
{
    readonly BambuLink _printer = new();

    void UpdatePrinter(double now)
    {
        bool widget = C.Wrist.Face == "custom" && WatchPages.Any(C.Wrist, BambuLink.Kind);
        var pc = C.Printer;
        _printer.Use(pc?.Ip, pc?.Serial, pc?.Model, pc?.Code, pc?.Pin);
        _printer.Active = widget && (VrAfter(6) || now - _photoPreview < 3);       // (the watch editor shows its preview: the row's printer)
        _printer.WantCamera = _printer.Active && now - (_wrist?.PrinterCameraAt ?? double.NegativeInfinity) < 1.5;
        var r = _printer.Active ? _printer.Report : null;
        _data.Printer = r;
        if (r != null && pc?.Code != null && r.Serial != null && (r.Serial == pc.Serial || pc.Serial == null && r.State >= PrinterState.Idle))
        {
            // it announced another address; its certificate at the first connection that took the code; its serial when none was typed
            bool dirty = false;
            if (pc.Serial == null) { pc.Serial = r.Serial; dirty = true; Log.Info("printer: its serial remembered (its certificate's)"); }
            if (r.Ip != null && r.Ip != pc.Ip) { Log.Info($"printer: its address is {r.Ip} now"); pc.Ip = r.Ip; dirty = true; }
            if (pc.Pin == null && r.Pin != null && r.State >= PrinterState.Idle) { pc.Pin = r.Pin; dirty = true; Log.Info("printer: its certificate remembered"); }
            if (r.ModelCode != null && r.ModelCode != pc.Model) { pc.Model = r.ModelCode; dirty = true; }
            if (dirty) _cfg.MarkDirty();
        }
        bool cards = widget && BambuLink.AlertsOn(C) && VrAfter(6);
        while (_printer.Notes.TryDequeue(out var n))
        {
            if (!cards) continue;
            var card = PrinterCards.Card(n);
            if (card == null) continue;
            _notifyIn.Incoming.Enqueue(card);
            if (n.State is PrinterState.Finished or PrinterState.Failed or PrinterState.Paused) AlertBuzz(WatchHand);
        }
    }
}

// what the cards say (the tools draw them too)
public static class PrinterCards
{
    public static Notification Card(BambuLink.Note n)
    {
        string job = string.IsNullOrEmpty(n.Job) ? null : n.Job;
        string took = n.Took > TimeSpan.FromMinutes(1) && !n.TookGuessed ? WristPanel.PrinterDuration((int)Math.Round(n.Took.TotalMinutes)) : null;
        (string title, string content) = n.State switch
        {
            PrinterState.Finished => (Lang.T("Print finished"),
                job != null && took != null ? Lang.F("{0} · {1}", job, took) : job ?? (took != null ? Lang.F("In {0}.", took) : Lang.T("Take it off the plate."))),
            PrinterState.Failed => (Lang.T("Print failed"), (job != null ? job + " · " : "") + (n.Error != 0 ? Lang.F("Error {0}", BambuLink.ErrorText(n.Error))
                : n.Hms != null ? Lang.F("HMS {0}", n.Hms) : Lang.T("See the printer's screen."))),
            PrinterState.Cancelled => (Lang.T("Print cancelled"), job ?? Lang.T("The print was stopped.")),
            PrinterState.Paused => (Lang.T("Print paused"), BambuLink.StageName(n.Stage) is { } stage && n.Stage != 16 ? Lang.T(stage) + (job != null ? " · " + job : "")
                : n.Hms != null ? Lang.F("HMS {0} - see the printer's screen.", n.Hms) : job != null ? Lang.F("{0} - see the printer.", job) : Lang.T("See the printer's screen.")),
            _ => (null, null),
        };
        if (title == null) return null;
        bool bad = n.State is PrinterState.Failed or PrinterState.Paused;
        return new Notification
        {
            Source = "Printer", Title = title, Content = content, Timeout = bad ? 12 : 8, Volume = 0.8f,
            Icon = Theme.Classic ? null : Alerts.PrinterIcon(n.State == PrinterState.Finished ? Alerts.PrinterMark.Done : bad ? Alerts.PrinterMark.Warn : Alerts.PrinterMark.None),
        };
    }
}
