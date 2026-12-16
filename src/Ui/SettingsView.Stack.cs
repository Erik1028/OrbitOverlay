using System.Collections.Generic;
using System.Drawing;

namespace Orbit;

// The watch editor's part for the smart stack (Panels/WristStack.cs, 1.21): under the watch, in the palette's place while a stack is
// selected - what it may show, a chip each, the ones it shows lit. All lit = nothing written (WatchWidget.Items null); the clock shows
// whenever nothing else does, so it is not a chip.
public sealed partial class SettingsView
{
    void StackPicker(Ui ui, WatchWidget sel, float x, float y)
    {
        ui.Label(new RectangleF(x, y, 486, 18), "Shows these when they matter, else the clock", Theme.Dim, 13);
        var all = WatchStack.Choices;
        for (int i = 0; i < all.Length; i++)
        {
            string id = all[i];
            var k = WatchWidgets.Find(id);
            bool on = WatchStack.Shows(sel, id);
            var r = new RectangleF(x + i % 4 * 122, y + 22 + i / 4 * 38, 116, 34);
            if (ui.Button(Ui.Id("wsk", i), r, WatchStack.ChoiceName(id), k?.Icon, on, true, 12))
            {
                var l = new List<string>((IEnumerable<string>)sel.Items ?? all);       // (a new list: a copied widget may share the old one)
                if (on) l.Remove(id); else if (!l.Contains(id)) l.Add(id);
                sel.Items = l.Count >= all.Length ? null : l;
                ui.Changed = true;
            }
        }
    }
}
