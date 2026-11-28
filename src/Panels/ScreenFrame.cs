using System;
using System.Collections.Generic;
using System.Drawing;
using System.Numerics;
using System.Threading.Tasks;
using Valve.VR;

namespace Orbit;

// A frame and a soft shadow round a monitor or window panel (Erik 10-25, idea 6: the screens float in the room without an edge; Look >
// Monitor frame / Monitor shadow, each on by itself), and the screen's own light on its frame (10-26: "képfény a kereten").
// Three more overlays per panel just behind it, on cylinders round the panel's own axis - its place copied and pushed back, the width grown
// to the same angles: the light (2.5 mm), the frame (3 mm) - a bezel of 1.4 % of the screen's width all round - and the shadow (6 mm),
// bigger again (10 %), a soft dark fall-off that hangs lower than the screen. All of them hollow - clear where the screen is (the frame and
// its light tucked a little under its edge: Tuck) - and behind it,
// since SteamVR tests depth (on the screen's own surface they cut stripes into it, Erik 10-25): nothing of the picture is covered. Each
// panel a hair deeper than the next (up to 0.7 mm): two frames meeting in a joined row never fight over one depth (10-26: "jobb sarkok").
// The frame and the light keep a clear margin round them in their pictures, so their outer edge is a smooth one, not the texture's own
// (10-26: "simább szélek").
//  - The frame in each style's own look (10-26, "minőségibb"): Modern, Cyber, XP and 7 a material drawn texel by texel (Face) - its
//    outer edge rounded off and the lip down to the screen catching a light from above (lit and glinting where they face up, shaded
//    where they face down), the screen in a dark seam, the corners smooth: Modern's graphite with a power light in the accent, Cyber's
//    dark plate with its cards' dark-red outline and a cyan power light - and its HUD (Hud): a yellow tag with the monitor's number,
//    the picture's size, a cyan segment bar, cyan brackets off two corners -, XP's warm silver, 7's glass with its sheen and streaks.
//    95, the Mac and the Terminal in their skins' own lines (RetroSkin.Bevel), a 1995 pixel a few texels: 95's raised window edge and
//    the screen in a sunken well, the Mac's Platinum, the Terminal's phosphor double box glowing on its black glass. The shadow is the
//    same in all of them, its cut-out the frame's own outline.
//  - The light: a white glow strongest along the screen's edge, fading over the bezel, which SteamVR tints (the overlay's colour) to the
//    screen's picture - the average of its edge colours as theater's Ambilight reads them (Gfx/Ambilight.cs: a 32 x 18 copy on the GPU,
//    read back a frame later without waiting, a little more colourful, the brightness capped, eased over ~0.4 s): at most 4 readings a
//    second, only of a new picture; no texture is written for it, only a colour handed over. Comes with the frame.
// A picture depends on the style and the screen's shape only (Cyber's frame on its panel's tag and picture size too): drawn once, shared
// by every panel of that shape, handed to SteamVR only when it changes. One no panel has any more (a window resized to another shape) is
// let go after half a minute; a hidden panel's are kept (Erik's 10-28 log: each time the monitors came back after half a minute away,
// all of them were drawn again on the main thread - a 52-70 ms frame and ~30 MB of pixels each time). Drawn again only when what they show
// changes - the style, Modern's accent for its power light, the frame on or off for the shadow's cut-out - not on every Look change (a
// slider's drag redrew them every step: review 10-29); a new size waits until it has settled a moment (a window resized live: its old
// picture stretched meanwhile, the old one let go at once). Nothing drawn (SteamVR gone): the app's GPU sweep lets them go (Idle). They follow the panel's fade (after
// Cyber's unfold), its gaze focus size, a hand it is attached to, night mode; theater mode: none (the big screen has its own room).
// Hidden: hidden, no readings.
public sealed class ScreenFrame : IDisposable
{
    public static Painter Painter;                    // the app's (OrbitApp); null in the tools: no overlays
    public const float Bezel = 0.014f, Margin = 0.10f;   // the bezel, the shadow's room: parts of the screen's width
    // the bezel tucked under the screen's edge all round, a part of its width (Erik 11-07 in VR: "a monitor keret és maga a monitor
    // között van egy pici hézag, recésen átszűrődik a fény"): the frame and its light 2.5-3 mm behind the screen, their holes exactly
    // its size - their edge texel half see-through, and from the side the depth between them opened a gap -, the room behind came
    // through a thin line, jagged at the headset's pixels. Now the frame's dark seam goes on under the screen (the screen in front
    // hides it; from the side it fills the gap, dark as a real monitor's) and the light fades out under it: 4 mm on a screen 1 m wide,
    // more than the 3 mm of depth show at 45 degrees. (A see-through screen - its opacity under 1 - shows it faintly through.)
    public const float Tuck = 0.004f;
    // the clear margin round the frame (its smooth edge); Cyber's wider: its brackets stand off the frame's corners in it
    public static float Pad => Theme.Cyber ? 0.011f : 0.004f;
    // the frame's picture sharp - its bezel ~28 texels, about a headset's pixel each at arm's length -, the light and the shadow soft anyway
    internal const int FrameW = 2048, LightW = 1024, ShadowW = 512;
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
    readonly string _tag;                             // Cyber's tag on it: the monitor's number (desktop.0: DSP-01), a window's WINDOW
    readonly float _jitter;                           // this panel's extra depth (0 - 0.7 mm)
    VrOverlay _frame, _shadow, _light;
    Surface _frameTex, _shadowTex, _lightTex;         // the picture each was given last
    Ambilight _amb;                                   // the screen's edge colours, for its light
    // the pictures this panel shows (by kind): kept while it lives, shown or not; Cyber's picture size text, made when the size changes
    readonly (Kind kind, int shape, string hud, uint tone)?[] _holds = new (Kind, int, string, uint)?[3];
    readonly (Kind kind, int shape, string hud, uint tone)?[] _want = new (Kind, int, string, uint)?[3];   // the picture asked for, since
    readonly double[] _wantAt = new double[3];                                                            // (a new size settling)
    Vector2 _resFor = new(-1, -1);
    string _res = "", _hud = "";
    bool _framed;                                     // the frame is on (the shadow's cut-out: the frame's outline, else the screen's)
    double _last = -1, _nextRead;
    long _readFrame = -1;
    bool _lit;                                        // the light showed last frame (shown again: its colours taken as they come)

    public ScreenFrame(string key)
    {
        lock (_live) _live.Add(this);
        _key = key;
        int h = 0;
        foreach (char ch in key) h = h * 31 + ch;
        _jitter = (h & 7) * 0.0001f;
        int d = key.IndexOf(".desktop.", StringComparison.Ordinal);
        _tag = d >= 0 && int.TryParse(key[(d + 9)..], out int n) ? $"DSP-{n + 1:00}" : "WINDOW";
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
        _framed = a.MonitorFrame;
        // hidden while nothing of Orbit's shows: its pictures drawn ahead, one a frame - unseen then (Erik's 11-04 log: the monitors hidden
        // at the start, their first show drew them all, a 38 ms frame with the laser stopped)
        if (alpha <= 0.002f && Painter != null && tex.X > 0 && tex.Y > 0 && VrOverlay.ShownCount == 0) Prewarm(a, tex, now);
        Place(ref _frame, ref _frameTex, Kind.Frame, a.MonitorFrame, alpha, panel, tex, now);
        Place(ref _shadow, ref _shadowTex, Kind.Shadow, a.MonitorShadow, alpha, panel, tex, now);
        bool light = a.MonitorFrame && alpha > 0.002f && Light(screen, now, dt);
        if (!light)
        {
            _light?.Hide();
            if (_lit) { _amb?.Forget(); _readFrame = -1; _nextRead = 0; }    // (its colours are old news when it shows again: read again)
            _lit = false;
            return;
        }
        Place(ref _light, ref _lightTex, Kind.Light, true, alpha, panel, tex, now);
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
            _readFrame = -1;
            return false;
        }
    }

    Vector3 _color = Vector3.One;

    void Place(ref VrOverlay ov, ref Surface given, Kind kind, bool wanted, float alpha, VrOverlay panel, Vector2 tex, double now)
    {
        if (!wanted || alpha <= 0.002f) { ov?.Hide(); return; }
        try
        {
            var surf = Picture(kind, tex, now);
            if (ov == null)
            {
                string what = kind switch { Kind.Shadow => "shadow", Kind.Light => "light", _ => "frame" };
                ov = new VrOverlay($"{_key}.{what}", $"OrbitOverlay screen {what}");
                ov.SetFlag(VROverlayFlags.IsPremultiplied, true);
                ov.SetSortOrder(kind switch { Kind.Shadow => ShadowSort, Kind.Light => LightSort, _ => FrameSort });
                if (kind == Kind.Light) ov.SetColor(_color.X, _color.Y, _color.Z);
                given = null;
            }
            // (the picture itself, not its texture's address: a new one may come to sit where a let-go one was)
            if (surf != given) { ov.SetTexture(surf.Tex); given = surf; }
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
            given = null;
        }
    }

    public void Dispose()
    {
        lock (_live) _live.Remove(this);
        _frame?.Dispose(); _frame = null;
        _shadow?.Dispose(); _shadow = null;
        _light?.Dispose(); _light = null;
        _amb?.Dispose(); _amb = null;
    }

    // ---------------- the pictures: one per kind, style and screen shape ----------------

    const double Unused = 30, Grace = 2;              // let go after this long unshown; disposed this long after (an overlay may show it till then)
    // (Cyber's frame carries its panel's tag and picture size: one of its own per panel, the rest shared)
    static readonly Dictionary<(Kind kind, int shape, string hud, uint tone), (Surface surf, double used)> _pics = new();
    static readonly List<(Surface surf, double at)> _retired = new();
    static readonly List<ScreenFrame> _live = new();           // every panel's frame alive (the pictures they hold are kept)
    static readonly HashSet<(Kind, int, string, uint)> _held = new();
    const double Settle = 0.35;                       // s a new size waits (its old picture stretched) before it is drawn
    static int _picsFor = int.MinValue;
    static double _sweep;

    // what every picture shows besides its shape: the style (the accent is only Modern's frame's: in its key)
    static int Look() => HashCode.Combine(Theme.Retro, Theme.Cyber, Theme.Classic);

    // the picture of this kind for this screen now: the style's (a new style lets every picture go), its shape, Cyber's tag and size,
    // Modern's accent / the shadow's cut-out
    (Kind, int, string, uint) KeyOf(Kind kind, Vector2 tex, double now)
    {
        int look = Look();
        if (_picsFor != look)
        {
            foreach (var (s, _) in _pics.Values) _retired.Add((s, now));
            _pics.Clear();
            _picsFor = look;
        }
        int shape = (int)MathF.Round(tex.Y / tex.X * 10000);
        if (tex != _resFor)
        {
            _resFor = tex;
            _res = $"{(int)tex.X}×{(int)tex.Y}";
            _hud = _tag + " " + _res;
        }
        uint tone = kind switch
        {
            Kind.Frame when !Theme.Classic && !Theme.Cyber => Theme.Accent,     // Modern's power light
            Kind.Shadow => _framed ? 1u : 0u,                                   // its cut-out: the frame's or the screen's
            _ => 0u,
        };
        return (kind, shape, Theme.Cyber && kind == Kind.Frame ? _hud : "", tone);
    }

    // the first picture this hidden screen will want and has not got, drawn now (at most one a frame)
    void Prewarm(AppearanceConfig a, Vector2 tex, double now)
    {
        for (int k = 0; k < 3; k++)
        {
            var kind = (Kind)k;
            if (kind == Kind.Shadow ? !a.MonitorShadow : !a.MonitorFrame) continue;
            if (_pics.ContainsKey(KeyOf(kind, tex, now))) continue;
            try { Picture(kind, tex, now); }
            catch (Exception e) { Log.Warn($"screen frame ({_key}): {e.Message}"); }
            return;
        }
    }

    Surface Picture(Kind kind, Vector2 tex, double now)
    {
        var key = KeyOf(kind, tex, now);
        if (now >= _sweep) Sweep(now);
        int k = (int)kind;
        if (_pics.TryGetValue(key, out var pic))
        {
            _pics[key] = (pic.surf, now);
            _holds[k] = key;
            return pic.surf;
        }
        // a new one: while what is asked for keeps changing (a window resized live, a hue dragged) the old picture stays a moment
        if (_want[k] != key) { _want[k] = key; _wantAt[k] = now; }
        if (now - _wantAt[k] < Settle && _holds[k] is { } held && _pics.TryGetValue(held, out var old))
        {
            _pics[held] = (old.surf, now);
            return old.surf;
        }
        float hw = tex.Y / tex.X;
        var surf = kind switch
        {
            Kind.Shadow => DrawShadow(Painter, hw, _framed), Kind.Light => DrawLight(Painter, hw), _ => DrawFrame(Painter, hw, _tag, _res),
        };
        _pics[key] = (surf, now);
        // the one it replaces, let go at once when no other panel holds it (a resize's sizes did not wait half a minute each)
        if (_holds[k] is { } prev && prev != key && _pics.TryGetValue(prev, out var was) && !HeldByOthers(prev))
        {
            _retired.Add((was.surf, now));
            _pics.Remove(prev);
        }
        _holds[k] = key;
        return surf;
    }

    bool HeldByOthers((Kind, int, string, uint) key)
    {
        lock (_live)
            foreach (var f in _live)
                if (f != this && Array.IndexOf(f._holds, key) >= 0) return true;
        return false;
    }

    // the app's GPU sweep (OrbitApp.GpuRelease.cs), whether anything is drawn or not: with SteamVR gone no picture is asked for, and they
    // (and the pixels' buffer) were kept till the next session
    internal static void Idle(double now)
    {
        if (now < _sweep) return;
        Sweep(now);
        if (_pics.Count == 0 && _retired.Count == 0) _scratch = null;
    }

    // every 5 s: a picture no live panel holds and none has shown for Unused is let go (disposed Grace later)
    static void Sweep(double now)
    {
        _sweep = now + 5;
        _held.Clear();
        lock (_live)
            foreach (var f in _live)
                foreach (var h in f._holds)
                    if (h is { } k) _held.Add(k);
        foreach (var (key, (s, used)) in _pics)
            if (!_held.Contains(key) && now - used > Unused) { _retired.Add((s, now)); _pics.Remove(key); }
        _retired.RemoveAll(r => { if (now - r.at < Grace) return false; r.surf.Dispose(); return true; });
    }

    // the texel-by-texel pictures' pixels: one buffer, cleared and used again (each is copied into its bitmap at once; a 2048-wide
    // frame's is 9 MB - made new each time, every one was a large-object heap allocation)
    static uint[] _scratch;
    static uint[] Scratch(int n)
    {
        if (_scratch == null || _scratch.Length < n) return _scratch = new uint[n];
        Array.Clear(_scratch, 0, n);
        return _scratch;
    }

    // the frame's and the light's places in a picture w texels wide, for a screen hw tall per wide: its height, the screen's hole, the
    // frame's outer edge (the bezel round the hole); the clear margin round that is the rest
    // the picture's width for a screen hw tall per wide: w, or less for a very tall one (its height at most 8192 texels - D3D11 takes
    // 16384; a tall window's frame threw on every frame: review 10-29)
    internal static int WidthFor(int w, float hw)
    {
        float k = 1 + 2 * (Bezel + Pad);
        return Math.Clamp((int)(8192 * k / (hw + 2 * (Bezel + Pad))), 64, w);
    }

    // the part of the screen's hole cleared in a picture w texels wide: the hole less the bezel tucked under its edge
    internal static RectangleF Cleared(int w, RectangleF hole)
    {
        float t = w * Tuck / (1 + 2 * (Bezel + Pad));
        return RectangleF.Inflate(hole, -t, -t);
    }

    internal static (int h, RectangleF hole, RectangleF outer) Layout(int w, float hw)
    {
        float k = 1 + 2 * (Bezel + Pad);
        int h = Math.Max(8, (int)MathF.Round(w * (hw + 2 * (Bezel + Pad)) / k));
        float m = w * Bezel / k, pad = w * Pad / k;
        var hole = new RectangleF(pad + m, pad + m, w - 2 * (pad + m), h - 2 * (pad + m));
        return (h, hole, RectangleF.Inflate(hole, m, m));
    }

    // each style's outer corner: its radius over the bezel's width (95, the Mac's Platinum and the Terminal square, as their windows)
    internal static float Corner() => Theme.Cyber ? 0.35f
        : !Theme.Classic ? 0.9f
        : Theme.Retro switch { RetroStyle.XP => 0.9f, RetroStyle.Aero => 0.75f, _ => 0f };

    // the frame: hollow, the bezel in the style's look, a clear margin round it. hw: the screen's height over its width; tag, res: Cyber's
    // HUD on it (the panel's tag, its picture's size)
    internal static Surface DrawFrame(Painter p, float hw, string tag = "DSP-01", string res = "2560×1440")
    {
        if (Theme.Cyber) return Shaded(p, hw, new Face
        {
            Top = 0xFF151318, Bottom = CyberHud.Page, Alpha = 1, Round = 0.2f, Lip = 0.14f, Shade = 0.7f, Gloss = 0.14f,
            Seam = 0xF0000000, Outline = CyberHud.Edge, OutlineW = 0.08f, Led = CyberHud.Cyan,
        }, (o, hole, m) => Hud(p, o, hole, m, tag, res));
        if (!Theme.Classic) return Shaded(p, hw, new Face
        {
            Top = 0xFF222328, Bottom = 0xFF141519, Alpha = 1, Round = 0.32f, Lip = 0.16f, Shade = 0.85f, Gloss = 0.45f,
            Seam = 0xF0000000, Led = Theme.Accent,
        });
        return Theme.Retro switch
        {
            // XP: warm silver plastic (the cream of its dialogs gone metallic), glossy, its dark outline
            RetroStyle.XP => Shaded(p, hw, new Face
            {
                Top = 0xFFE4E2DA, Bottom = 0xFFBDB9AD, Alpha = 1, Round = 0.36f, Lip = 0.2f, Shade = 0.55f, Gloss = 0.45f,
                Seam = 0xE0716F64, Outline = 0xFF716F64, OutlineW = 0.06f, Sheen = 0.03f,
            }),
            // 7: its window frame's glass (AeroSkin's colours) - see-through, its sheen over the upper part, the faint diagonal streaks,
            // the dark outline with a white line inside it, the pale blue line round what it holds
            RetroStyle.Aero => Shaded(p, hw, new Face
            {
                Top = AeroSkin.GlassTop, Bottom = AeroSkin.GlassBottom, Alpha = 0.74f, Round = 0.3f, Lip = 0.16f, Shade = 0.35f, Gloss = 0.85f,
                Seam = 0xFF8BA4C3, Outline = AeroSkin.GlassEdge, OutlineW = 0.06f, Inline = 0x8CFFFFFF, InlineAt = 0.06f, InlineW = 0.05f,
                Sheen = 0.2f, Streaks = true,
            }),
            RetroStyle.Mac => Drawn(p, hw, 7),
            RetroStyle.Terminal => Drawn(p, hw, 7),
            _ => Drawn(p, hw, 6),
        };
    }

    // ---- Modern, Cyber, XP, 7: a material, texel by texel ----

    // A bezel's material. The light comes from above and in front: the outer edge's rounding and the lip down to the screen lit (and
    // glinting) where they face up, shaded where they face down; the flat face its colour as it is.
    struct Face
    {
        public uint Top, Bottom;                      // the face's colour at the frame's top and its bottom
        public float Alpha;                           // how solid (7's glass less)
        public float Round, Lip;                      // the rounded outer edge's and the lip's width, over the bezel's
        public float Shade, Gloss;                    // how much the slopes are lit and shaded; the glint on those facing the light
        public uint Seam;                             // the dark line round the screen (its alpha: how dark)
        public uint Outline; public float OutlineW;   // a line along the outer edge (0: none), its width over the bezel's
        public uint Inline; public float InlineAt, InlineW;   // one a little inside it
        public float Sheen;                           // white over the frame's upper 45 %
        public bool Streaks;                          // 7's faint diagonal streaks
        public uint Led;                              // the power light under the middle of the screen (0: none)
    }

    static Vector3 Rgb(uint c) => new(((c >> 16) & 0xFF) / 255f, ((c >> 8) & 0xFF) / 255f, (c & 0xFF) / 255f);
    static float Al(uint c) => (c >> 24) / 255f;

    // c at alpha a over what is there (premultiplied)
    static void Over(ref Vector3 col, ref float alpha, Vector3 c, float a)
    {
        col = c * a + col * (1 - a);
        alpha = a + alpha * (1 - a);
    }

    static float Pow24(float x) { float x2 = x * x, x4 = x2 * x2, x8 = x4 * x4; return x8 * x8 * x8; }

    // extras: drawn over it (the outer edge, the hole, the bezel's width), before the hole is cleared
    static Surface Shaded(Painter p, float hw, Face f, Action<RectangleF, RectangleF, float> extras = null)
    {
        int w = WidthFor(FrameW, hw);
        var (h, hole, o) = Layout(w, hw);
        var cut = Cleared(w, hole);
        float tuck = cut.X - hole.X;
        float m = hole.X - o.X, r = m * Corner();
        float cx = o.X + o.Width / 2, cy = o.Y + o.Height / 2, hx = o.Width / 2 - r, hy = o.Height / 2 - r;
        float round = MathF.Max(1, f.Round * m), lip = MathF.Max(1, f.Lip * m), seam = MathF.Max(1.2f, 0.06f * m);
        float ow = f.OutlineW * m, ia = f.InlineAt * m, iw = f.InlineW * m;
        float ledY = hole.Bottom + m * 0.5f, ledR = MathF.Max(1.5f, m * 0.085f), haloR = m * 0.45f;
        float streak = o.Width / 5, sheenTo = o.Y + o.Height * 0.45f;
        Vector3 top = Rgb(f.Top), bottom = Rgb(f.Bottom), white = Vector3.One;
        // the light (from above: the picture's y runs down), the half-way vector to the eye straight in front; what a flat face gets
        var L = Vector3.Normalize(new Vector3(0, -0.7f, 1));
        var H = Vector3.Normalize(L + Vector3.UnitZ);
        float flatSpec = Pow24(H.Z);
        var px = Scratch(w * h);
        int y0 = Math.Max(0, (int)o.Y - 1), y1 = Math.Min(h, (int)MathF.Ceiling(o.Bottom) + 1);
        int x0 = Math.Max(0, (int)o.X - 1), x1 = Math.Min(w, (int)MathF.Ceiling(o.Right) + 1);
        int sx0 = (int)cut.X + 2, sx1 = (int)cut.Right - 2;            // (the cleared hole's columns, skipped in its rows)
        Parallel.For(y0, y1, y =>
        {
            float py = y + 0.5f;
            bool across = py < cut.Y - 1 || py > cut.Bottom + 1;
            float ty = Math.Clamp((py - o.Y) / o.Height, 0, 1);
            var face = Vector3.Lerp(top, bottom, ty);
            for (int x = x0; x < x1; x++)
            {
                if (!across && x >= sx0 && x < sx1) { x = sx1 - 1; continue; }
                float pxx = x + 0.5f;
                // the outer edge: how far out of it (inside < 0) and which way is out
                float dx = pxx - cx, dy = py - cy, qx = MathF.Abs(dx) - hx, qy = MathF.Abs(dy) - hy, so, gx, gy;
                if (qx > 0 && qy > 0) { float l = MathF.Sqrt(qx * qx + qy * qy); so = l - r; gx = MathF.Sign(dx) * qx / l; gy = MathF.Sign(dy) * qy / l; }
                else if (qx > qy) { so = qx - r; gx = MathF.Sign(dx); gy = 0; }
                else { so = qy - r; gx = 0; gy = MathF.Sign(dy); }
                float cover = Math.Clamp(0.5f - so, 0, 1);
                if (cover <= 0) continue;
                // the screen's edge: how far out of it (its corner square: the lip mitred there) and which way is out
                float ox = MathF.Max(hole.X - pxx, pxx - hole.Right), oy = MathF.Max(hole.Y - py, py - hole.Bottom);
                float dh = MathF.Max(ox, oy), hcov = Math.Clamp(dh + tuck + 0.5f, 0, 1);   // (on under the screen's edge: the seam)
                if (hcov <= 0) continue;
                float mx = Math.Clamp(0.5f + (ox - oy), 0, 1);           // (along the mitre: half and half, smoothed over a texel)
                var hd = new Vector2(mx * MathF.Sign(dx), (1 - mx) * MathF.Sign(dy));
                hd /= MathF.Max(1e-4f, hd.Length());
                float e = -so;
                // the slope here: the lip falling to the screen, the outer edge rounding away, the flat face between
                var n = Vector3.UnitZ;
                if (e < round)
                {
                    float u = Math.Clamp(1 - e / round, 0, 0.98f);
                    n = new Vector3(gx * u, gy * u, MathF.Sqrt(1 - u * u));
                }
                float onLip = Math.Clamp(lip - dh + 0.5f, 0, 1);
                if (onLip > 0) n = Vector3.Normalize(Vector3.Lerp(n, new Vector3(-hd.X * 0.5f, -hd.Y * 0.5f, 0.866f), onLip));
                float lit = Vector3.Dot(n, L) / L.Z;
                float k = MathF.Max(0.2f, 1 + f.Shade * (lit - 1));
                float glint = MathF.Max(0, Pow24(MathF.Max(0, Vector3.Dot(n, H))) - flatSpec) / (1 - flatSpec);
                float a = f.Alpha;
                var col = face * k * a;
                Over(ref col, ref a, white, Math.Clamp(f.Gloss * glint, 0, 1));
                if (f.Sheen > 0) Over(ref col, ref a, white, f.Sheen * Math.Clamp(sheenTo - py + 0.5f, 0, 1));
                if (f.Streaks)
                {
                    // 7's streaks (AeroSkin.Glass7): leaning back 0.7 of the height, a wide one and a thin one every fifth of the width
                    float s = (pxx + 0.7f * (py - o.Y) - o.X - streak * 0.27f) % streak;
                    if (s < 0) s += streak;
                    float wide = Math.Clamp(MathF.Min(s, streak * 0.147f - s) + 0.5f, 0, 1);
                    float thin = Math.Clamp(MathF.Min(s - streak * 0.2f, streak * 0.24f - s) + 0.5f, 0, 1);
                    Over(ref col, ref a, white, 0.13f * wide + 0.1f * thin);
                }
                if (f.Inline != 0) Over(ref col, ref a, Rgb(f.Inline), Al(f.Inline) * Math.Clamp(MathF.Min(e - ia, ia + iw - e) + 0.5f, 0, 1));
                if (f.Outline != 0) Over(ref col, ref a, Rgb(f.Outline), Al(f.Outline) * Math.Clamp(ow - e + 0.5f, 0, 1));
                Over(ref col, ref a, Rgb(f.Seam), Al(f.Seam) * Math.Clamp(seam - dh + 0.5f, 0, 1));
                if (f.Led != 0)
                {
                    // the power light: a soft halo, the light in it brightest in its middle
                    float dl = MathF.Sqrt(dx * dx + (py - ledY) * (py - ledY));
                    if (dl < haloR)
                    {
                        var lc = Rgb(f.Led);
                        float t = 1 - dl / haloR;
                        Over(ref col, ref a, lc, 0.3f * t * t);
                        float core = Math.Clamp(ledR - dl + 0.5f, 0, 1);
                        if (core > 0) Over(ref col, ref a, Vector3.Lerp(lc, white, 0.45f * Math.Clamp(1 - dl / ledR, 0, 1)), 0.95f * core);
                    }
                }
                float c = cover * hcov;
                col = Vector3.Min(col, new Vector3(a)) * c;
                a *= c;
                px[y * w + x] = ((uint)(a * 255 + 0.5f) << 24) | ((uint)(col.X * 255 + 0.5f) << 16) | ((uint)(col.Y * 255 + 0.5f) << 8) | (uint)(col.Z * 255 + 0.5f);
            }
        });
        var surf = new Surface(p.Gpu, w, h);
        using var bmp = p.CreateBitmap(px, w, h);
        p.Begin(surf.Bitmap, 0x00000000);
        p.Image(bmp, new RectangleF(0, 0, w, h));
        extras?.Invoke(o, hole, m);
        p.ClearRect(cut);                                     // (the screen's place less the tuck: see-through, whatever was drawn over it)
        p.End();
        return surf;
    }

    // Cyber's HUD on its frame (Erik 10-26: "jellegzetesebb cyberpunk design extrákkal" - B, HUD): its yellow caption tag with the panel's
    // tag on the top bezel, the picture's size in its grey monospace and a cyan segment bar on the bottom one, cyan brackets standing off
    // two opposite corners (top right, bottom left) - the style's own pieces (CyberHud.Tag / MonoAt / Segments / Brackets), the tag and
    // the text at their own sizes scaled to the bezel
    static void Hud(Painter p, RectangleF o, RectangleF hole, float m, string tag, string res)
    {
        float x = o.X + 1.5f * m, y = o.Y + 0.2f * m, s = m * 0.62f / CyberHud.TagH;
        p.PushScale(s, x, y);
        CyberHud.Tag(p, x, y, tag);
        p.PopScale();
        float by = hole.Bottom + 0.74f * m, ts = m * 0.46f / CyberHud.TagSize;
        p.PushScale(ts, x, by);
        CyberHud.MonoAt(p, res, x, by, 400, CyberHud.Grey);
        p.PopScale();
        float bw = 3.6f * m;
        CyberHud.Segments(p, new RectangleF(o.Right - 1.5f * m - bw, hole.Bottom + 0.3f * m, bw, 0.42f * m), 4 / 6f, CyberHud.Cyan, CyberHud.Track, 6);
        float g = 0.55f * m;
        CyberHud.Brackets(p, RectangleF.Inflate(o, g, g), CyberHud.Cyan, 1.3f * m, 0, 0.11f * m);
    }

    // ---- 95, the Mac, the Terminal: the skin's own lines ----

    // the bezel 'units' of the skin's pixels across, each a whole number of texels: the face, the skin's window edge (Bevel Window: 95's
    // raised edge, the Mac's black outline and Platinum light and shade, the Terminal's double box) and the screen in its sunken well;
    // the Terminal's lines glowing a little on the black glass
    static Surface Drawn(Painter p, float hw, int units)
    {
        int fw = WidthFor(FrameW, hw);
        var (h, hole, o) = Layout(fw, hw);
        var surf = new Surface(p.Gpu, fw, h);
        static RectangleF Snap(RectangleF r) => RectangleF.FromLTRB(MathF.Round(r.Left), MathF.Round(r.Top), MathF.Round(r.Right), MathF.Round(r.Bottom));
        var oS = Snap(o);
        var hS = Snap(hole);
        float u = MathF.Max(1, MathF.Round((hS.X - oS.X) / units));
        var well = RectangleF.Inflate(hS, 2 * u, 2 * u);
        RectangleF In(RectangleF r) => new(r.X / u, r.Y / u, r.Width / u, r.Height / u);
        p.Begin(surf.Bitmap, 0x00000000);
        p.Fill(oS, Theme.RetroSkin.Face);
        if (Theme.Retro == RetroStyle.Terminal)
        {
            // the phosphor's glow round the double box's lines (1 and 3 skin pixels in), the dim box round the screen's
            p.PushClip(oS);
            p.Smooth(true);
            foreach (var (wd, al) in new[] { (7f, 0.05f), (4f, 0.09f) })
            {
                p.Stroke(RectangleF.Inflate(oS, -1.5f * u, -1.5f * u), Theme.WithAlpha(TerminalSkin.FRAME, al), wd * u);
                p.Stroke(RectangleF.Inflate(hS, 1.5f * u, 1.5f * u), Theme.WithAlpha(TerminalSkin.DIM, al * 0.6f), wd * u * 0.6f);
            }
            p.Smooth(false);
            p.PopClip();
        }
        p.PushScale(u, 0, 0);
        Theme.RetroSkin.Bevel(p, In(oS), Painter.Edge.Window);
        Theme.RetroSkin.Bevel(p, In(well), Painter.Edge.Sunken);
        p.PopScale();
        p.Fill(hS, 0xFF000000);                               // (the tuck under the screen's edge: black, the screen's own surround)
        p.ClearRect(Snap(Cleared(fw, hole)));
        p.End();
        return surf;
    }

    // the light: white (SteamVR tints it), strongest along the screen's edge and gone by 3/4 of the bezel, a faint wash over the rest of
    // it; under the screen's edge fading out over the tuck, clear where the rest of the screen is and outside the frame's (smoothed,
    // rounded) edge
    internal static Surface DrawLight(Painter p, float hw)
    {
        int w = WidthFor(LightW, hw);
        var (h, hole, o) = Layout(w, hw);
        var cut = Cleared(w, hole);
        float tuck = cut.X - hole.X;
        float m = hole.X - o.X, r = m * Corner();
        var px = Scratch(w * h);
        float cx = o.X + o.Width / 2, cy = o.Y + o.Height / 2, hx = o.Width / 2 - r, hy = o.Height / 2 - r;
        int sx0 = (int)cut.X + 2, sx1 = (int)cut.Right - 2;
        for (int y = 0; y < h; y++)
        {
            float py = y + 0.5f;
            bool across = py < cut.Y - 1 || py > cut.Bottom + 1;
            for (int x = 0; x < w; x++)
            {
                if (!across && x >= sx0 && x < sx1) { x = sx1 - 1; continue; }
                float pxx = x + 0.5f;
                // inside the frame's rounded edge (smoothed over a texel)?
                float qx = MathF.Abs(pxx - cx) - hx, qy = MathF.Abs(py - cy) - hy;
                float sd = MathF.Sqrt(MathF.Max(qx, 0) * MathF.Max(qx, 0) + MathF.Max(qy, 0) * MathF.Max(qy, 0)) + MathF.Min(MathF.Max(qx, qy), 0) - r;
                float cover = Math.Clamp(0.5f - sd, 0, 1);
                if (cover <= 0) continue;
                // how far out from the screen's edge
                float d = MathF.Max(MathF.Max(hole.X - pxx, pxx - hole.Right), MathF.Max(hole.Y - py, py - hole.Bottom));
                if (d <= -tuck) continue;                             // the screen itself
                float t = Math.Clamp(d / (m * 0.75f), 0, 1);
                float a = (0.06f + 0.4f * (1 - t) * (1 - t)) * cover;
                if (d < 0) { float s = 1 + d / tuck; a *= s * s * (3 - 2 * s); }  // (under the screen's edge: fading out, no hard edge to see)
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

    // the shadow: black - a soft one strongest just under the screen, fading over its room, and a tight one hugging the frame all round
    // (where it meets what is behind it); clear where the frame is (its own outline, rounded as it is: it never darkens the picture)
    internal static Surface DrawShadow(Painter p, float hw, bool framed = true)
    {
        float k = 1 + 2 * Margin;
        int w = ShadowW, h = Math.Max(8, (int)MathF.Round(ShadowW * (hw + 2 * Margin) / k));
        float px = ShadowW / k;                               // the screen's width, px
        float cx = w / 2f, cy = h / 2f;
        // the frame's outer edge (cut out, half a texel in: tucked under the frame's smoothed edge), the soft one: as wide, a little lower
        float bz = framed ? Bezel : 0;                        // (no frame: the screen's own outline, square)
        float fw = px * (1 + 2 * bz) / 2, fh = px * (hw + 2 * bz) / 2, fr = px * bz * Corner();
        float sw = fw * 0.98f, sh = fh * 0.97f, drop = px * 0.035f, blur = px * 0.075f, tight = px * 0.02f;
        var a = Scratch(w * h);
        for (int y = 0; y < h; y++)
        {
            float dy = MathF.Max(0, MathF.Abs(y + 0.5f - cy - drop) - sh);
            for (int x = 0; x < w; x++)
            {
                float qx = MathF.Abs(x + 0.5f - cx) - (fw - fr), qy = MathF.Abs(y + 0.5f - cy) - (fh - fr);
                float so = MathF.Sqrt(MathF.Max(qx, 0) * MathF.Max(qx, 0) + MathF.Max(qy, 0) * MathF.Max(qy, 0)) + MathF.Min(MathF.Max(qx, qy), 0) - fr;
                float keep = Math.Clamp(so + 1, 0, 1);
                if (keep <= 0) continue;                       // the frame's place: clear
                float dx = MathF.Max(0, MathF.Abs(x + 0.5f - cx) - sw);
                float d = MathF.Sqrt(dx * dx + dy * dy) / blur, soft = 0, near = 0;
                if (d < 1) { float s = 1 - d; soft = 0.42f * s * s * (3 - 2 * s); }
                float dt = MathF.Max(0, so) / tight;
                if (dt < 1) near = 0.24f * (1 - dt) * (1 - dt);
                // smooth to nothing at the edge of its room; at most a half (a keyboard behind it: only shaded)
                float v = MathF.Min(0.5f, 1 - (1 - soft) * (1 - near)) * keep;
                if (v > 0) a[y * w + x] = (uint)(v * 255) << 24;       // premultiplied black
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
