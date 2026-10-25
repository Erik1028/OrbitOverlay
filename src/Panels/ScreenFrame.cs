using System;
using System.Collections.Generic;
using System.Drawing;
using System.Numerics;
using Valve.VR;

namespace Orbit;

// A frame and a soft shadow round a monitor or window panel (Erik 10-25, idea 6: the screens float in the room without an edge; Look >
// Monitor frame / Monitor shadow, each on by itself). Two more overlays per panel just behind it (3 and 6 mm), on cylinders round the
// panel's own axis - its place copied and pushed back, the width grown to the same angles: the frame a little bigger than the screen (a
// bezel of 1.4 % of its width all round), the shadow bigger again (10 %) with a soft dark fall-off that hangs lower than the screen. Both
// are hollow - clear where the screen is - and behind it, since SteamVR tests depth (on the screen's own surface they cut stripes into it,
// Erik 10-25): nothing of the picture is covered. The frame in each style's own look: Modern's dark bezel with a lit top edge and a power light in
// the accent, Cyber's cut plate with a cyan edge and yellow ticks, 95's raised grey, XP's silver, 7's glass, the Mac's platinum, the
// Terminal's phosphor line; the shadow is the same in all of them. A picture depends on the style and the screen's shape only: drawn
// once, shared by every panel of that shape, handed to SteamVR only when it changes. They follow the panel's fade (after Cyber's unfold),
// its gaze focus size, a hand it is attached to, night mode; theater mode: none (the big screen has its own room). Hidden: hidden.
public sealed class ScreenFrame : IDisposable
{
    public static Painter Painter;                    // the app's (OrbitApp); null in the tools: no overlays
    public const float Bezel = 0.014f, Margin = 0.10f;  // the bezel and the shadow's room round the screen: parts of the screen's width
    const int FrameW = 1024, ShadowW = 512;
    const uint FrameSort = 99, ShadowSort = 98;       // under the screens (100), the shadow under the frame
    const float FrameBack = 0.003f, ShadowBack = 0.006f;   // metres behind the screen (SteamVR tests depth: never on its surface)

    readonly string _key;
    VrOverlay _frame, _shadow;
    IntPtr _frameTex, _shadowTex;                     // the picture each was given last

    public ScreenFrame(string key) { _key = key; }

    // after the panel has placed, sized and shown / hidden its overlay this frame. vis: its fade 0..1; show: it is a screen in its own
    // place (not the theater's, not hidden by it); tex: its picture's size
    public void Update(VrOverlay panel, float vis, bool show, Vector2 tex, AppearanceConfig a)
    {
        bool on = Painter != null && panel != null && show && panel.Visible && tex.X > 0 && tex.Y > 0;
        // (Cyber's unfold grows the screen out of a line until 80 % of its fade: the frame comes after it, in every style alike)
        float alpha = on ? panel.Alpha * Math.Clamp((vis - 0.75f) / 0.25f, 0, 1) : 0;
        Place(ref _frame, ref _frameTex, a.MonitorFrame, alpha, panel, tex, false);
        Place(ref _shadow, ref _shadowTex, a.MonitorShadow, alpha, panel, tex, true);
    }

    void Place(ref VrOverlay ov, ref IntPtr given, bool wanted, float alpha, VrOverlay panel, Vector2 tex, bool shadow)
    {
        if (!wanted || alpha <= 0.002f) { ov?.Hide(); return; }
        try
        {
            var surf = Picture(shadow, tex);
            if (ov == null)
            {
                ov = new VrOverlay(_key + (shadow ? ".shadow" : ".frame"), shadow ? "OrbitOverlay screen shadow" : "OrbitOverlay screen frame");
                ov.SetFlag(VROverlayFlags.IsPremultiplied, true);
                ov.SetSortOrder(shadow ? ShadowSort : FrameSort);
                given = IntPtr.Zero;
            }
            if (surf.Tex.NativePointer != given) { ov.SetTexture(surf.Tex); given = surf.Tex.NativePointer; }
            // a little behind the screen, on a cylinder round the same axis (Erik 10-25 in VR: "bugos a monitorok széle" - on the screen's
            // own cylinder SteamVR's flat columns of the wider overlay came nearer than the screen's in places: their clear pixels hid the
            // screen there - dark stripes over it - and frame and shadow cut each other into dashes). The radius grows by 'back', the width
            // with it, so the hole still meets the screen's edges at the same angles; the bend stays (c = w / 2 pi r).
            float back = shadow ? ShadowBack : FrameBack, c = panel.Curvature, w = panel.Width;
            float grow = c > 0.0005f ? 1 + back * 2 * MathF.PI * c / w : 1;      // (r + back) / r
            float scale = 1 + 2 * (shadow ? Margin : Bezel);
            panel.CopyTransformTo(ov, back);
            ov.SetWidth(w * scale * grow);
            ov.SetCurvature(Math.Clamp(c * scale, 0, 1));
            ov.SetAlpha(alpha);
            ov.Show();
        }
        catch (Exception e)
        {
            Log.Warn($"screen frame ({_key}): {e.Message}");
            ov?.Dispose();
            ov = null;
        }
    }

    public void Dispose()
    {
        _frame?.Dispose(); _frame = null;
        _shadow?.Dispose(); _shadow = null;
    }

    // ---------------- the pictures: one per style and screen shape ----------------

    static readonly Dictionary<(bool shadow, int shape), Surface> _pics = new();
    static readonly List<Surface> _retired = new();   // the last look's: an overlay may still show one until its next SetTexture
    static int _picsFor = int.MinValue;

    static Surface Picture(bool shadow, Vector2 tex)
    {
        if (_picsFor != Theme.Version)
        {
            foreach (var s in _retired) s.Dispose();
            _retired.Clear();
            _retired.AddRange(_pics.Values);
            _pics.Clear();
            _picsFor = Theme.Version;
        }
        int shape = (int)MathF.Round(tex.Y / tex.X * 10000);
        if (_pics.TryGetValue((shadow, shape), out var surf)) return surf;
        surf = shadow ? DrawShadow(Painter, tex.Y / tex.X) : DrawFrame(Painter, tex.Y / tex.X);
        _pics[(shadow, shape)] = surf;
        return surf;
    }

    // the frame: hollow, the bezel in the style's look. hw: the screen's height over its width
    internal static Surface DrawFrame(Painter p, float hw)
    {
        float k = 1 + 2 * Bezel;                              // the frame's width over the screen's
        int h = Math.Max(8, (int)MathF.Round(FrameW * (hw + 2 * Bezel) / k));
        float m = FrameW * Bezel / k;                         // the bezel, px
        var surf = new Surface(p.Gpu, FrameW, h);
        var o = new RectangleF(0, 0, FrameW, h);
        var hole = new RectangleF(m, m, FrameW - 2 * m, h - 2 * m);
        p.Begin(surf.Bitmap, 0x00000000);
        if (Theme.Cyber) FrameCyber(p, o, hole, m);
        else if (!Theme.Classic) FrameModern(p, o, hole, m);
        else switch (Theme.Retro)
        {
            case RetroStyle.XP: FrameXp(p, o, hole, m); break;
            case RetroStyle.Aero: FrameAero(p, o, hole, m); break;
            case RetroStyle.Mac: FrameMac(p, o, hole, m); break;
            case RetroStyle.Terminal: FrameTerminal(p, o, hole, m); break;
            default: Frame95(p, o, hole, m); break;
        }
        p.ClearRect(hole);                                    // (the screen's place: see-through, whatever was drawn over it)
        p.End();
        return surf;
    }

    // Modern: a near-black bezel, rounded, lit along its top edge, a hairline round the screen, the power light under it in the accent
    static void FrameModern(Painter p, RectangleF o, RectangleF hole, float m)
    {
        p.Fill(o, 0xFF121317, m * 1.3f);
        p.Fill(new RectangleF(o.X + m, o.Y, o.Width - 2 * m, 2), Theme.WithAlpha(0xFFFFFFFF, 0.2f));
        p.Fill(new RectangleF(o.X + m, o.Bottom - 2, o.Width - 2 * m, 2), Theme.WithAlpha(0xFF000000, 0.5f));
        p.Stroke(RectangleF.Inflate(hole, 1, 1), 0xFF060607, 2);
        float led = MathF.Max(3, m * 0.3f);
        p.Fill(new RectangleF(o.X + o.Width / 2 - led / 2, hole.Bottom + (o.Bottom - hole.Bottom - led) / 2, led, led), Theme.WithAlpha(Theme.Accent, 0.85f), led / 2);
    }

    // Cyber: a plain dark plate with its cards' thin dark-red outline, a cyan power light under the middle - quiet (Erik 10-26 in VR: the
    // cut corners, the cyan edge and the yellow ticks were "fura", too much HUD round a monitor; its HUD frame still comes as it opens)
    static void FrameCyber(Painter p, RectangleF o, RectangleF hole, float m)
    {
        p.Fill(o, CyberHud.Page);
        p.Stroke(RectangleF.Inflate(o, -1, -1), CyberHud.Edge, 2);
        p.Stroke(RectangleF.Inflate(hole, 1, 1), CyberHud.Line, 2);
        float led = MathF.Max(3, m * 0.3f);
        p.Fill(new RectangleF(o.X + o.Width / 2 - led / 2, hole.Bottom + (o.Bottom - hole.Bottom - led) / 2, led, led), Theme.WithAlpha(CyberHud.Cyan, 0.8f));
    }

    // 95: the system's grey, raised (white top-left, grey and black bottom-right), the screen sunk into it
    static void Frame95(Painter p, RectangleF o, RectangleF hole, float m)
    {
        float t = MathF.Max(2, MathF.Round(m * 0.18f));
        p.Fill(o, 0xFFC0C0C0);
        p.Fill(new RectangleF(o.X, o.Y, o.Width, t), 0xFFFFFFFF);
        p.Fill(new RectangleF(o.X, o.Y, t, o.Height), 0xFFFFFFFF);
        p.Fill(new RectangleF(o.X, o.Bottom - t, o.Width, t), 0xFF000000);
        p.Fill(new RectangleF(o.Right - t, o.Y, t, o.Height), 0xFF000000);
        p.Fill(new RectangleF(o.X + t, o.Bottom - 2 * t, o.Width - 2 * t, t), 0xFF808080);
        p.Fill(new RectangleF(o.Right - 2 * t, o.Y + t, t, o.Height - 2 * t), 0xFF808080);
        // the screen sunk in: grey above and left of it, white below and right
        var s = RectangleF.Inflate(hole, t, t);
        p.Fill(new RectangleF(s.X, s.Y, s.Width, t), 0xFF808080);
        p.Fill(new RectangleF(s.X, s.Y, t, s.Height), 0xFF808080);
        p.Fill(new RectangleF(s.X, s.Bottom - t, s.Width, t), 0xFFFFFFFF);
        p.Fill(new RectangleF(s.Right - t, s.Y, t, s.Height), 0xFFFFFFFF);
    }

    // XP: silver, a little rounded, lighter at the top than at the bottom, a dark outline
    static void FrameXp(Painter p, RectangleF o, RectangleF hole, float m)
    {
        float r = m * 0.9f;
        p.Fill(o, 0xFF8C8A84, r);
        var i = RectangleF.Inflate(o, -2, -2);
        p.Fill(i, 0xFFD9D7D1, r - 2);
        p.Fill(new RectangleF(i.X, i.Y + i.Height / 2, i.Width, i.Height / 2), 0xFFC9C6BE, r - 2);
        p.Fill(new RectangleF(i.X + r, i.Y, i.Width - 2 * r, 2), 0xFFF4F3EF);
        p.Stroke(RectangleF.Inflate(hole, 1, 1), 0xFF6F6D67, 2);
    }

    // 7: a strip of its glass - see-through blue-grey, a white line inside the edge, a dark one outside
    static void FrameAero(Painter p, RectangleF o, RectangleF hole, float m)
    {
        float r = m * 0.8f;
        p.Fill(o, Theme.WithAlpha(0xFF1B2735, 0.7f), r);
        var g = RectangleF.Inflate(o, -1.5f, -1.5f);
        p.Fill(g, Theme.WithAlpha(0xFFA9C6E4, 0.62f), r - 1.5f);
        p.Fill(new RectangleF(g.X, g.Y, g.Width, g.Height * 0.45f), Theme.WithAlpha(0xFFFFFFFF, 0.18f), r - 1.5f);
        p.Stroke(RectangleF.Inflate(g, -1, -1), Theme.WithAlpha(0xFFFFFFFF, 0.7f), 1.5f, r - 2.5f);
        p.Stroke(RectangleF.Inflate(hole, 1, 1), Theme.WithAlpha(0xFF1B2735, 0.8f), 2);
    }

    // the Mac: Platinum - light grey, a black outline, white along its top and left, the screen in a grey well
    static void FrameMac(Painter p, RectangleF o, RectangleF hole, float m)
    {
        float r = m * 0.7f;
        p.Fill(o, 0xFF000000, r);
        var i = RectangleF.Inflate(o, -2, -2);
        p.Fill(i, 0xFFDDDDDD, r - 2);
        p.Fill(new RectangleF(i.X + r, i.Y, i.Width - 2 * r, 2), 0xFFFFFFFF);
        p.Fill(new RectangleF(i.X, i.Y + r, 2, i.Height - 2 * r), 0xFFFFFFFF);
        p.Stroke(RectangleF.Inflate(hole, 2, 2), 0xFF888888, 2);
    }

    // the Terminal: black, a phosphor line round its edge and a dim one round the screen
    static void FrameTerminal(Painter p, RectangleF o, RectangleF hole, float m)
    {
        p.Fill(o, TerminalSkin.BG);
        p.Stroke(RectangleF.Inflate(o, -2, -2), TerminalSkin.INK, 2);
        p.Stroke(RectangleF.Inflate(hole, 2, 2), TerminalSkin.DIM, 1.5f);
    }

    // the shadow: black, strongest just under the screen, fading over its room; clear where the frame is (it never darkens the picture)
    internal static Surface DrawShadow(Painter p, float hw)
    {
        float k = 1 + 2 * Margin;
        int w = ShadowW, h = Math.Max(8, (int)MathF.Round(ShadowW * (hw + 2 * Margin) / k));
        float px = ShadowW / k;                               // the screen's width, px
        float cx = w / 2f, cy = h / 2f;
        // the frame's outer edge (cut out), the shadow's core: as wide, a little lower, its fall-off
        float fw = px * (1 + 2 * Bezel) / 2, fh = px * (hw + 2 * Bezel) / 2;
        float sw = fw * 0.98f, sh = fh * 0.97f, drop = px * 0.035f, blur = px * 0.075f;
        var a = new uint[w * h];
        for (int y = 0; y < h; y++)
        {
            float dy = MathF.Max(0, MathF.Abs(y + 0.5f - cy - drop) - sh);
            for (int x = 0; x < w; x++)
            {
                if (MathF.Abs(x + 0.5f - cx) < fw && MathF.Abs(y + 0.5f - cy) < fh) continue;      // the frame's place: clear
                float dx = MathF.Max(0, MathF.Abs(x + 0.5f - cx) - sw);
                float d = MathF.Sqrt(dx * dx + dy * dy) / blur;
                if (d >= 1) continue;
                float s = 1 - d;
                float v = 0.55f * s * s * (3 - 2 * s);         // smooth to nothing at the edge of its room
                a[y * w + x] = (uint)(v * 255) << 24;          // premultiplied black
            }
        }
        var surf = new Surface(p.Gpu, w, h);
        using var bmp = p.CreateBitmap(a, w, h);
        p.Begin(surf.Bitmap, 0x00000000);
        p.Image(bmp, new RectangleF(0, 0, w, h));
        p.End();
        return surf;
    }
}
