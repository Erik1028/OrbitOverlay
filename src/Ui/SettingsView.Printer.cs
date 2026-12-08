using System;
using System.Drawing;
using Vortice.DirectWrite;

namespace Orbit;

// The printer widget's settings (Sys/BambuLink.cs): which printer and its access code - typed in the desktop window (a small Windows
// dialog: the printer's address and serial filled in from its own announcement, the code in a password box and kept only
// DPAPI-protected: SettingsWindow.AskPrinterDialog); in VR shown only. In the watch editor, when a printer widget is selected: Modern /
// Cyber a row over its look, the 95 family a line in the Selected widget box. Forget lets the code (and the certificate learnt) go.
public sealed partial class SettingsView
{
    // the desktop window asks (the address, the serial, a code kept already); the answer: the protected code null = the kept one stays.
    // A null answer: cancelled
    public sealed record PrinterAnswer(string Ip, string Serial, string Code);
    public Action<string, string, bool, Action<PrinterAnswer>> AskPrinter;

    void AskPrinterCode()
    {
        var pc = C.Printer;
        var r = _h.Data?.Printer;
        string ip = r?.Ip ?? pc?.Ip, serial = r?.Serial ?? pc?.Serial;
        AskPrinter?.Invoke(ip ?? "", serial ?? "", pc?.Code != null, a =>
        {
            if (a == null) return;
            var c = C.Printer ??= new PrinterConfig();
            bool other = a.Serial != null ? c.Serial != null && c.Serial != a.Serial : c.Ip != null && c.Ip != a.Ip;     // (another printer?)
            (c.Ip, c.Serial) = (a.Ip, a.Serial);
            if (r?.ModelCode != null && r.Serial == a.Serial) c.Model = r.ModelCode;
            else if (other) c.Model = null;
            if (a.Code != null) (c.Code, c.Pin) = (a.Code, null);      // a new code: the printer's certificate learnt again
            else if (other) c.Pin = null;
            _h.Cfg.MarkDirty();
        });
    }

    void ForgetPrinter()
    {
        var c = C.Printer;
        if (c?.Code == null && c?.Pin == null) return;
        (c.Code, c.Pin) = (null, null);
        _h.Cfg.MarkDirty();
    }

    bool PrinterCodeSet => C.Printer?.Code != null;

    // how the printer answers (the state the watch has)
    string PrinterFound()
    {
        if (AskPrinter == null && !PrinterCodeSet) return Lang.T("Type it in the desktop window");
        var r = _h.Data?.Printer;
        return (r?.State ?? PrinterState.Unknown) switch
        {
            PrinterState.Unknown => Lang.T("Looking..."),
            PrinterState.NoPrinter => Lang.T("No printer found"),
            PrinterState.NoCode => r.Model != null ? Lang.F("{0} found", r.Model) : Lang.T("Printer found"),
            PrinterState.Connecting => Lang.T("Connecting..."),
            PrinterState.Refused => Lang.T(r.PinChanged ? "Not the printer remembered" : "Code refused"),
            PrinterState.Offline => Lang.T("Not answering"),
            _ => r.Model != null ? Lang.F("{0} connected", r.Model) : Lang.T("Connected"),
        };
    }

    bool PrinterTrouble => _h.Data?.Printer?.State is PrinterState.Refused or PrinterState.Offline or PrinterState.NoPrinter;

    // ---- Modern / Cyber: the editor's row for a selected printer widget (x, y: its top-left; 64 px tall) ----

    void PrinterRow(Ui ui, float x, float y, float w)
    {
        ui.Section(new RectangleF(x, y, w, 22), "Printer");
        ui.P.Text(PrinterFound(), new RectangleF(x + 70, y, w - 70, 22), PrinterTrouble ? Theme.Warn : Theme.Dim, 12, FontWeight.SemiBold, TextAlignment.Trailing);
        const float dw = 96;
        if (ui.Button("we.prcode", new RectangleF(x, y + 24, w - dw - 6, 34), PrinterCodeSet ? "Change access code..." : "Access code...", "", false,
                AskPrinter != null, 13)) AskPrinterCode();
        if (ui.Button("we.prforget", new RectangleF(x + w - dw, y + 24, dw, 34), "Forget", null, false, PrinterCodeSet, 12.5f)) ForgetPrinter();
    }

    // ---- the 95 family: a line in the editor's Selected widget box ----

    void Printer95Row(Ui ui, float x, float y)
    {
        Lbl(ui, x, y, "&Printer:");
        ui.Edit95(new RectangleF(x + 52, y, 120, RowH), PrinterFound());
        if (ui.Button95("we95.prforget", new RectangleF(566, y - 1, 75, 23), "&Forget", PrinterCodeSet)) ForgetPrinter();
        if (ui.Button95("we95.prcode", new RectangleF(647, y - 1, 75, 23), "C&ode...", AskPrinter != null)) AskPrinterCode();
    }
}
