using System;
using System.Collections.Generic;
using System.Drawing;
using System.Numerics;
using Valve.VR;

namespace Orbit;

// A frame and a soft shadow round a monitor or window panel (Erik 10-25, idea 6: the screens float in the room without an edge; Look >
// Monitor frame / Monitor shadow, each on by itself), and the screen's own light on its frame (10-26: "képfény a kereten").
// Three more overlays per panel just behind it, on cylinders round the panel's own axis - its place copied and pushed back, the width grown
// to the same angles: the light (2.5 mm), the frame (3 mm) - a bezel of 1.4 % of the screen's width all round - and the shadow (6 mm),
// bigger again (10 %), a soft dark fall-off that hangs lower than the screen. All of them hollow - clear where the screen is - and behind it,
// since SteamVR tests depth (on the screen's own surface they cut stripes into it, Erik 10-25): nothing of the picture is covered. Each
// panel a hair deeper than the next (up to 0.7 mm): two frames meeting in a joined row never fight over one depth (10-26: "jobb sarkok").
// The frame and the light keep a clear margin round them in their pictures, so their outer edge is a smooth one, not the texture's own
// (10-26: "simább szélek"); the corners are each style's, smoothed.
//  - The frame in each style's own look: Modern's dark bezel, lit along its top, the screen sunk into it, a power light in the accent;
//    Cyber's dark plate with its cards' dark-red outline and a cyan power light (the cut corners and HUD ticks were too much - 10-26);
//    95's raised grey, XP's silver, 7's glass, the Mac's platinum, the Terminal's phosphor line. The shadow is the same in all of them.
//  - The light: a white glow strongest along the screen's edge, fading over the bezel, which SteamVR tints (the overlay's colour) to the
//    screen's picture - the average of its edge colours as theater's Ambilight reads them (Gfx/Ambilight.cs: a 32 x 18 copy on the GPU,
//    read back a frame later without waiting, a little more colourful, the brightness capped, eased over ~0.4 s): at most 4 readings a
//    second, only of a new picture; no texture is written for it, only a colour handed over. Comes with the frame.
// A picture depends on the style and the screen's shape only: drawn once, shared by every panel of that shape, handed to SteamVR only when
// it changes. They follow the panel's fade (after Cyber's unfold), its gaze focus size, a hand it is attached to, night mode; theater mode:
// none (the big screen has its own room). Hidden: hidden, no readings.
public sealed class ScreenFrame : IDisposable
{
    public static Painter Painter;                    // the app's (OrbitApp); null in the tools: no overlays
    public const float Bezel = 0.014f, Pad = 0.004f, Margin = 0.10f;   // the bezel, the clear margin round it, the shadow's room: parts of the screen's width
    const int FrameW = 1024, ShadowW = 512;
    // Drawn LAST of everything (after the lasers' 200-202), the depth test deciding what of them shows: SteamVR writes depth even for
    // their clear texels, so drawn first they hid whatever came later behind them - the keyboard under the monitors lost its top row behind
    // the shadow's empty room (Erik 10-26: "a keret mögött eltűnik a billentyűzet"). Last, a clear texel hides nothing (nothing comes after),
    // what is in front of them stays in front, what is behind them is covered as a real bezel / shadow would (the screen never: the hole).
    // Among themselves: the shadow, the frame, the light; panels of one sort back to front.
    const uint ShadowSort = 210, FrameSort = 211, LightSort = 212;
    const float LightBack = 0.0025f, FrameBack = 0.003f, ShadowBack = 0.006f;   // metres behind the screen
    const double ReadEvery = 0.25;                    // the light's readings of the picture: at most 4 a second

    enum Kind { Frame, Shadow, Light }

    readonly string _key;
    readonly float _jitter;                           // this panel's extra depth (0 - 0.7 mm)
    VrOverlay _frame, _shadow, _light;
    IntPtr _frameTex, _shadowTex, _lightTex;          // the picture each was given last
    Ambilight _amb;                                   // the screen's edge colours, for its light
    double _last = -1, _nextRead;
    long _readFrame = -1;
    bool _lit;                                        // the light showed last frame (shown again: its colours taken as they come)

    public ScreenFrame(string key)
    {
        _key = key;
        int h = 0;
        foreach (char ch in key) h = h * 31 + ch;
        _jitter = (h & 7) * 0.0001f;
    }

    // after the panel has placed, sized and shown / hidden its overlay this frame. vis: its fade 0..1; show: it is a screen in its own
    // place (not the theater's, not hidden by it); tex: its picture's size
    public void Update(ITheaterScreen screen, VrOverlay panel, float vis, bool show, Vector2 tex, AppearanceConfig a, double now)
    {
        float dt = _last < 0 ? 0 : (float)Math.Clamp(now - _last, 0, 0.1);
        _last = now;
        bool on = Painter != null && panel != null && show && panel.Visible && tex.X > 0 && tex.Y > 0;
        // (Cyber's unfold grows the screen out of a line until 80 % of its fade: the frame comes after it, in every style alike)
        float alpha = on ? panel.Alpha * Math.Clamp((vis - 0.75f) / 0.25f, 0, 1) : 0;
        Place(ref _frame, ref _frameTex, Kind.Frame, a.MonitorFrame, alpha, panel, tex);
        Place(ref _shadow, ref _shadowTex, Kind.Shadow, a.MonitorShadow, alpha, panel, tex);
        bool light = a.MonitorFrame && alpha > 0.002f && Light(screen, now, dt);
        if (!light)
        {
            _light?.Hide();
            if (_lit) _amb?.Forget();                 // (its colours are old news when it shows again)
            _lit = false;
            return;
        }
        Place(ref _light, ref _lightTex, Kind.Light, true, alpha, panel, tex);
        _lit = true;
    }

    // the screen's light: a reading of its picture now and then, the colours eased, their average the light overlay's colour; false while
    // there is nothing to show yet
    bool Light(ITheaterScreen screen, double now, float dt)
    {
        if (screen == null) return false;
        var pic = screen.TheaterPicture(out long frame);
        if (pic == null) return false;
        try
        {
            _amb ??= new Ambilight(Painter.Gpu, Painter);
            if (now >= _nextRead && frame != _readFrame)
            {
                _amb.Sample(pic);
                _readFrame = frame;
                _nextRead = now + ReadEvery;
            }
            _amb.Poll();
            _amb.Snap(!_lit);
            _amb.Step(dt);
            if (!_amb.HasReading) return false;
            var sum = Vector3.Zero;
            for (int k = 0; k < Ambilight.Edge; k++) sum += _amb.Eased(k);
            var c = Vector3.Min(sum * (1.4f / Ambilight.Edge), Vector3.One);      // (Ambilight caps them at half grey: a little more)
            _light?.SetColor(c.X, c.Y, c.Z);
            _color = c;
            return true;
        }
        catch (Exception e)
        {
            Log.Warn($"screen light ({_key}): {e.Message}");
            _amb?.Dispose();
            _amb = null;
            return false;
        }
    }

    Vector3 _color = Vector3.One;

    void Place(ref VrOverlay ov, ref IntPtr given, Kind kind, bool wanted, float alpha, VrOverlay panel, Vector2 tex)
    {
        if (!wanted || alpha <= 0.002f) { ov?.Hide(); return; }
        try
        {
            var surf = Picture(kind, tex);
            if (ov == null)
            {
                string what = kind switch { Kind.Shadow => "shadow", Kind.Light => "light", _ => "frame" };
                ov = new VrOverlay($"{_key}.{what}", $"OrbitOverlay screen {what}");
                ov.SetFlag(VROverlayFlags.IsPremultiplied, true);
                ov.SetSortOrder(kind switch { Kind.Shadow => ShadowSort, Kind.Light => LightSort, _ => FrameSort });
                if (kind == Kind.Light) ov.SetColor(_color.X, _color.Y, _color.Z);
                given = IntPtr.Zero;
            }
            if (surf.Tex.NativePointer != given) { ov.SetTexture(surf.Tex); given = surf.Tex.NativePointer; }
            // a little behind the screen, on a cylinder round the same axis (Erik 10-25 in VR: "bugos a monitorok széle" - on the screen's
            // own cylinder SteamVR's flat columns of the wider overlay came nearer than the screen's in places: their clear pixels hid the
            // screen there - dark stripes over it - and frame and shadow cut each other into dashes). The radius grows by 'back', the width
            // with it, so the hole still meets the screen's edges at the same angles; the bend stays (c = w / 2 pi r).
            float back = (kind switch { Kind.Shadow => ShadowBack, Kind.Light => LightBack, _ => FrameBack }) + _jitter;
            float c = panel.Curvature, w = panel.Width;
            float grow = c > 0.0005f ? 1 + back * 2 * MathF.PI * c / w : 1;      // (r + back) / r
            float scale = kind == Kind.Shadow ? 1 + 2 * Margin : 1 + 2 * (Bezel + Pad);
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
        _light?.Dispose(); _light = null;
        _amb?.Dispose(); _amb = null;
    }

    // ---------------- the pictures: one per kind, style and screen shape ----------------

    static readonly Dictionary<(Kind kind, int shape), Surface> _pics = new();
    static readonly List<Surface> _retired = new();   // the last look's: an overlay may still show one until its next SetTexture
    static int _picsFor = int.MinValue;

    static Surface Picture(Kind kind, Vector2 tex)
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
        if (_pics.TryGetValue((kind, shape), out var surf)) return surf;
        float hw = tex.Y / tex.X;
        surf = kind switch { Kind.Shadow => DrawShadow(Painter, hw), Kind.Light => DrawLight(Painter, hw), _ => DrawFrame(Painter, hw) };
        _pics[(kind, shape)] = surf;
        return surf;
    }

    // the frame's and the light's places in a picture w texels wide, for a screen hw tall per wide: its height, the screen's hole, the
    // frame's outer edge (the bezel round the hole); the clear margin round that is the rest
    internal static (int h, RectangleF hole, RectangleF outer) Layout(int w, float hw)
    {
        float k = 1 + 2 * (Bezel + Pad);
        int h = Math.Max(8, (int)MathF.Round(w * (hw + 2 * (Bezel + Pad)) / k));
        float m = w * Bezel / k, pad = w * Pad / k;
        var hole = new RectangleF(pad + m, pad + m, w - 2 * (pad + m), h - 2 * (pad + m));
        return (h, hole, RectangleF.Inflate(hole, m, m));
    }

    // each style's corner: its radius over the bezel's width (95 and the Terminal square)
    static float Corner() => Theme.Cyber ? 0.35f
        : !Theme.Classic ? 0.9f
        : Theme.Retro switch { RetroStyle.XP => 0.9f, RetroStyle.Aero => 0.8f, RetroStyle.Mac => 0.7f, _ => 0f };

    // the frame: hollow, the bezel in the style's look, a clear margin round it. hw: the screen's height over its width
    internal static Surface DrawFrame(Painter p, float hw)
    {
        var (h, hole, o) = Layout(FrameW, hw);
        float m = hole.X - o.X, r = m * Corner();
        var surf = new Surface(p.Gpu, FrameW, h);
        p.Begin(surf.Bitmap, 0x00000000);
        if (Theme.Cyber) FrameCyber(p, o, hole, m, r);
        else if (!Theme.Classic) FrameModern(p, o, hole, m, r);
        else switch (Theme.Retro)
        {
            case RetroStyle.XP: FrameXp(p, o, hole, m, r); break;
            case RetroStyle.Aero: FrameAero(p, o, hole, m, r); break;
            case RetroStyle.Mac: FrameMac(p, o, hole, m, r); break;
            case RetroStyle.Terminal: FrameTerminal(p, o, hole, m); break;
            default: Frame95(p, o, hole, m); break;
        }
        p.ClearRect(hole);                                    // (the screen's place: see-through, whatever was drawn over it)
        p.End();
        return surf;
    }

    // the power light under the middle of the screen: a soft halo, the light in it
    static void Led(Painter p, RectangleF o, RectangleF hole, float m, uint c)
    {
        float d = MathF.Max(3, m * 0.28f), cx = o.X + o.Width / 2, cy = hole.Bottom + (o.Bottom - hole.Bottom) / 2;
        p.Fill(new RectangleF(cx - d * 1.6f, cy - d * 1.6f, d * 3.2f, d * 3.2f), Theme.WithAlpha(c, 0.18f), d * 1.6f);
        p.Fill(new RectangleF(cx - d / 2, cy - d / 2, d, d), Theme.WithAlpha(c, 0.9f), d / 2);
    }

    // the screen sunk into the bezel: a dark line hugging it, a faint light one just outside that
    static void Sunk(Painter p, RectangleF hole, uint dark, uint light)
    {
        p.Stroke(RectangleF.Inflate(hole, 1, 1), dark, 2);
        p.Stroke(RectangleF.Inflate(hole, 2.5f, 2.5f), light, 1);
    }

    // Modern: a near-black bezel, its rim lit (more along the top: the light from above), the screen sunk in, the power light in the accent
    static void FrameModern(Painter p, RectangleF o, RectangleF hole, float m, float r)
    {
        p.Fill(o, 0xFF101114, r);
        p.Stroke(RectangleF.Inflate(o, -0.75f, -0.75f), Theme.WithAlpha(0xFFFFFFFF, 0.08f), 1.5f, r - 0.75f);
        p.Fill(new RectangleF(o.X + r, o.Y + 0.5f, o.Width - 2 * r, 1.5f), Theme.WithAlpha(0xFFFFFFFF, 0.2f));
        Sunk(p, hole, 0xFF050506, Theme.WithAlpha(0xFFFFFFFF, 0.05f));
        Led(p, o, hole, m, Theme.Accent);
    }

    // Cyber: its page's dark plate, lit faintly along its top, its cards' thin dark-red outline, the screen sunk in, a cyan power light
    static void FrameCyber(Painter p, RectangleF o, RectangleF hole, float m, float r)
    {
        p.Fill(o, CyberHud.Page, r);
        p.Fill(new RectangleF(o.X + r, o.Y + 1.5f, o.Width - 2 * r, 1.5f), Theme.WithAlpha(CyberHud.White, 0.1f));
        p.Stroke(RectangleF.Inflate(o, -1, -1), CyberHud.Edge, 2, MathF.Max(0, r - 1));
        Sunk(p, hole, CyberHud.Line, Theme.WithAlpha(CyberHud.White, 0.04f));
        Led(p, o, hole, m, CyberHud.Cyan);
    }

    // 95: the system's grey, raised (white top-left, grey and black bottom-right), the screen sunk into it - square, as everything of 1995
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
        var s = RectangleF.Inflate(hole, t, t);
        p.Fill(new RectangleF(s.X, s.Y, s.Width, t), 0xFF808080);
        p.Fill(new RectangleF(s.X, s.Y, t, s.Height), 0xFF808080);
        p.Fill(new RectangleF(s.X, s.Bottom - t, s.Width, t), 0xFFFFFFFF);
        p.Fill(new RectangleF(s.Right - t, s.Y, t, s.Height), 0xFFFFFFFF);
    }

    // XP: silver, rounded, lighter at the top than at the bottom, a dark outline, a white line along its top
    static void FrameXp(Painter p, RectangleF o, RectangleF hole, float m, float r)
    {
        p.Fill(o, 0xFF8C8A84, r);
        var i = RectangleF.Inflate(o, -2, -2);
        p.PushRoundedClip(i, r - 2);
        p.Fill(i, 0xFFDAD8D2);
        p.Fill(new RectangleF(i.X, i.Y + i.Height / 2, i.Width, i.Height / 2), 0xFFC8C5BD);
        p.Fill(new RectangleF(i.X, i.Y, i.Width, 2), 0xFFF5F4F0);
        p.PopRoundedClip();
        Sunk(p, hole, 0xFF6F6D67, Theme.WithAlpha(0xFFFFFFFF, 0.5f));
    }

    // 7: a strip of its glass - see-through blue-grey, a sheen on its upper half, a white line inside the edge, a dark one outside
    static void FrameAero(Painter p, RectangleF o, RectangleF hole, float m, float r)
    {
        p.Fill(o, Theme.WithAlpha(0xFF1B2735, 0.7f), r);
        var g = RectangleF.Inflate(o, -1.5f, -1.5f);
        p.PushRoundedClip(g, r - 1.5f);
        p.Fill(g, Theme.WithAlpha(0xFFA9C6E4, 0.62f));
        p.Fill(new RectangleF(g.X, g.Y, g.Width, g.Height * 0.45f), Theme.WithAlpha(0xFFFFFFFF, 0.16f));
        p.PopRoundedClip();
        p.Stroke(RectangleF.Inflate(g, -1, -1), Theme.WithAlpha(0xFFFFFFFF, 0.7f), 1.5f, r - 2.5f);
        Sunk(p, hole, Theme.WithAlpha(0xFF1B2735, 0.8f), Theme.WithAlpha(0xFFFFFFFF, 0.3f));
    }

    // the Mac: Platinum - light grey, a black outline, white along its top and left, the screen in a grey well
    static void FrameMac(Painter p, RectangleF o, RectangleF hole, float m, float r)
    {
        p.Fill(o, 0xFF000000, r);
        var i = RectangleF.Inflate(o, -2, -2);
        p.Fill(i, 0xFFDDDDDD, r - 2);
        p.Fill(new RectangleF(i.X + r, i.Y, i.Width - 2 * r, 2), 0xFFFFFFFF);
        p.Fill(new RectangleF(i.X, i.Y + r, 2, i.Height - 2 * r), 0xFFFFFFFF);
        Sunk(p, hole, 0xFF888888, 0xFFFFFFFF);
    }

    // the Terminal: black, a phosphor line round its edge and a dim one round the screen
    static void FrameTerminal(Painter p, RectangleF o, RectangleF hole, float m)
    {
        p.Fill(o, TerminalSkin.BG);
        p.Stroke(RectangleF.Inflate(o, -2, -2), TerminalSkin.INK, 2);
        p.Stroke(RectangleF.Inflate(hole, 2, 2), TerminalSkin.DIM, 1.5f);
    }

    // the light: white (SteamVR tints it), strongest along the screen's edge and gone by 3/4 of the bezel, a faint wash over the rest of
    // it; clear where the screen is and outside the frame's (smoothed, rounded) edge
    internal static Surface DrawLight(Painter p, float hw)
    {
        var (h, hole, o) = Layout(FrameW, hw);
        float m = hole.X - o.X, r = m * Corner();
        int w = FrameW;
        var px = new uint[w * h];
        float cx = o.X + o.Width / 2, cy = o.Y + o.Height / 2, hx = o.Width / 2 - r, hy = o.Height / 2 - r;
        for (int y = 0; y < h; y++)
        {
            float py = y + 0.5f;
            for (int x = 0; x < w; x++)
            {
                float pxx = x + 0.5f;
                // inside the frame's rounded edge (smoothed over a texel)?
                float qx = MathF.Abs(pxx - cx) - hx, qy = MathF.Abs(py - cy) - hy;
                float sd = MathF.Sqrt(MathF.Max(qx, 0) * MathF.Max(qx, 0) + MathF.Max(qy, 0) * MathF.Max(qy, 0)) + MathF.Min(MathF.Max(qx, qy), 0) - r;
                float cover = Math.Clamp(0.5f - sd, 0, 1);
                if (cover <= 0) continue;
                // how far out from the screen's edge
                float d = MathF.Max(MathF.Max(hole.X - pxx, pxx - hole.Right), MathF.Max(hole.Y - py, py - hole.Bottom));
                if (d < 0) continue;                                  // the screen itself
                float t = Math.Clamp(d / (m * 0.75f), 0, 1);
                float a = (0.06f + 0.4f * (1 - t) * (1 - t)) * cover;
                uint v = (uint)(a * 255);
                px[y * w + x] = (v << 24) | (v << 16) | (v << 8) | v;       // premultiplied white
            }
        }
        var surf = new Surface(p.Gpu, w, h);
        using var bmp = p.CreateBitmap(px, w, h);
        p.Begin(surf.Bitmap, 0x00000000);
        p.Image(bmp, new RectangleF(0, 0, w, h));
        p.End();
        return surf;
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
                float v = 0.48f * s * s * (3 - 2 * s);         // smooth to nothing at the edge of its room (a keyboard behind it: only shaded)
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
