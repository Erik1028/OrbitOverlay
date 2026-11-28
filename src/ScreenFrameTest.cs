using System;
using System.Drawing;
using System.IO;
using System.Numerics;
using Vortice.Direct2D1;

namespace Orbit;

// --snapshot with ORBIT_SNAP_ONLY=frames: the screens' frame, light and shadow (Panels/ScreenFrame.cs) in every style - frames_<style>.png:
// three screens side by side in a dim room as the overlays sit round them (flat here: VR bends them round you), each frame lit by its
// screen's colour - and the checks: each picture's shape, the frame clear where the screen is, solid on its bezel and clear in the margin
// round it (its edge a smooth one); the light strongest along the screen's edge, fading out over the bezel, clear in the screen and
// outside the frame; the shadow clear inside the frame, darker under it than over it, nothing at the edge of its room. And up close,
// frames_<style>_zoom.png: the top left corner, the middle of the bottom, the bottom left and right corners at 4 x, as the three
// overlays lie over a screen.
static partial class Tools
{
    static int FramesOnly(Painter painter, Gpu gpu, ConfigStore cfg, string dir)
    {
        int failed0 = WantsFailed;
        const float hw = 1080f / 1920;
        static uint A(uint[] px, int w, float x, float y) => px[(int)y * w + (int)x] >> 24;
        foreach (var style in new[] { "modern", CyberHud.Id, "classic", "xp", "aero", "mac", "terminal" })
        {
            cfg.Data.Appearance = new AppearanceConfig { Style = style, Clock24h = true };
            Theme.Apply(cfg.Data.Appearance);
            using var frame = ScreenFrame.DrawFrame(painter, hw);
            using var light = ScreenFrame.DrawLight(painter, hw);
            using var shadow = ScreenFrame.DrawShadow(painter, hw);
            var (lh, hole, outer) = ScreenFrame.Layout(frame.W, hw);
            float m = hole.X - outer.X, mx = outer.X + outer.Width / 2, my = outer.Y + outer.Height / 2;
            // the frame: its shape, the hole clear, the bezel solid half-way across it on every side, the margin outside it clear
            var fp = frame.ReadPixels(gpu);
            float k = 1 + 2 * (ScreenFrame.Bezel + ScreenFrame.Pad), want = (hw + 2 * (ScreenFrame.Bezel + ScreenFrame.Pad)) / k;
            bool shape = frame.H == lh && MathF.Abs(frame.H / (float)frame.W - want) < 0.002f;
            var cut = ScreenFrame.Cleared(frame.W, hole);
            float tk = cut.X - hole.X;
            bool clear = A(fp, frame.W, mx, my) == 0 && A(fp, frame.W, cut.X + 2, cut.Y + 2) == 0 && A(fp, frame.W, cut.Right - 3, cut.Bottom - 3) == 0;
            uint solid = style == "aero" ? 150u : 200u;                   // (7's glass: see-through)
            // under the screen's edge on every side (11-07: the gap between them let the room through): solid half-way across the tuck
            bool tucked = tk >= 3 && A(fp, frame.W, mx, hole.Y + tk / 2) > solid && A(fp, frame.W, mx, hole.Bottom - tk / 2) > solid &&
                          A(fp, frame.W, hole.X + tk / 2, my) > solid && A(fp, frame.W, hole.Right - tk / 2, my) > solid;
            bool bezel = A(fp, frame.W, mx, outer.Y + m / 2) > solid && A(fp, frame.W, mx, outer.Bottom - m / 2) > solid &&
                         A(fp, frame.W, outer.X + m / 2, my) > solid && A(fp, frame.W, outer.Right - m / 2, my) > solid;
            bool margin = A(fp, frame.W, mx, 0.5f) == 0 && A(fp, frame.W, 0.5f, my) == 0 && A(fp, frame.W, frame.W - 1, frame.H - 1) == 0;
            // the light: at the screen's edge, half-way, at the frame's edge; none in the screen or the margin
            var lp = light.ReadPixels(gpu);
            var (_, lhole, louter) = ScreenFrame.Layout(light.W, hw);
            float lm = lhole.X - louter.X, lmx = louter.X + louter.Width / 2, lmy = louter.Y + louter.Height / 2;
            uint near = A(lp, light.W, lmx, lhole.Y - 1.5f), half = A(lp, light.W, lmx, lhole.Y - lm / 2), rim = A(lp, light.W, lmx, louter.Y + 1.5f);
            // under the screen's edge: fading out over the tuck, nothing past it
            var lcut = ScreenFrame.Cleared(light.W, lhole);
            uint lin = A(lp, light.W, lmx, lhole.Y + (lcut.Y - lhole.Y) / 2), lpast = A(lp, light.W, lmx, lcut.Y + 1.5f);
            bool lightOk = near > half && half > rim && near > 60 && lin > 0 && lin < near && lpast == 0 &&
                           A(lp, light.W, lmx, lmy) == 0 && A(lp, light.W, lmx, 0.5f) == 0;
            // the shadow
            var sp = shadow.ReadPixels(gpu);
            float ks = 1 + 2 * ScreenFrame.Margin, spx = shadow.W / ks, fh = spx * (hw + 2 * ScreenFrame.Bezel) / 2;
            bool inside = A(sp, shadow.W, shadow.W / 2f, shadow.H / 2f) == 0 && A(sp, shadow.W, shadow.W / 2f, shadow.H / 2f + fh - 2) == 0;
            uint under = A(sp, shadow.W, shadow.W / 2f, shadow.H / 2f + fh + 3), over = A(sp, shadow.W, shadow.W / 2f, shadow.H / 2f - fh - 3), corner = A(sp, shadow.W, 1, 1);
            Want($"frames {style}: the frame's shape {shape}, clear where the screen is {clear}, tucked under its edge {tucked}, its bezel {bezel}, " +
                 $"the clear margin round it {margin}; the light at the screen's edge {near} > half-way {half} > the frame's edge {rim}, " +
                 $"under the screen's edge {lin}, past the tuck {lpast}, none in the screen or the margin {lightOk}; " +
                 $"the shadow clear inside the frame {inside}, under it {under} over it {over}, its room's corner {corner}",
                shape && clear && tucked && bezel && margin && lightOk && inside && under > over && under > 40 && corner == 0);

            // the picture: three screens in a dim room, each as the overlays put it - the shadow's room, the frame, its light, the screen
            Theme.Apply(new AppearanceConfig { Clock24h = true });       // (the room and the made-up screens in no style's colours)
            using var pic = new Surface(gpu, 1400, 520);
            uint[] screens = { 0xFF4D7FA8, 0xFFB0603A, 0xFF4D9A5A };
            // the light, tinted as SteamVR tints it: the screen's colour, graded as Ambilight grades it, a little more
            ID2D1Bitmap Tinted(uint screen)
            {
                var tint = Vector3.Min(Ambilight.Grade(new Vector3((screen >> 16) & 0xFF, (screen >> 8) & 0xFF, screen & 0xFF) / 255f) * 1.4f, Vector3.One);
                var tinted = new uint[lp.Length];
                for (int j = 0; j < lp.Length; j++)
                {
                    uint a = lp[j] >> 24;
                    tinted[j] = (a << 24) | ((uint)(a * tint.X) << 16) | ((uint)(a * tint.Y) << 8) | (uint)(a * tint.Z);
                }
                return painter.CreateBitmap(tinted, light.W, light.H);
            }
            painter.Begin(pic.Bitmap, 0xFF2C2C2A);
            painter.Fill(new RectangleF(0, 380, 1400, 140), 0xFF353532);
            const float sw = 420;
            for (int i = 0; i < 3; i++)
            {
                float cx = 235 + i * 465, cy = 220;
                var screen = new RectangleF(cx - sw / 2, cy - sw * hw / 2, sw, sw * hw);
                float wS = sw * ks, hS = wS * shadow.H / shadow.W, wF = sw * k, hF = wF * frame.H / frame.W;
                painter.Image(shadow.Bitmap, new RectangleF(cx - wS / 2, cy - hS / 2, wS, hS));
                painter.Image(frame.Bitmap, new RectangleF(cx - wF / 2, cy - hF / 2, wF, hF));
                using (var tb = Tinted(screens[i])) painter.Image(tb, new RectangleF(cx - wF / 2, cy - hF / 2, wF, hF));
                painter.Fill(screen, screens[i]);
                painter.Fill(new RectangleF(screen.X + 40, screen.Y + 30, 200, 120), 0xFFE9EEF2);
                painter.Fill(new RectangleF(screen.X, screen.Bottom - 14, screen.Width, 14), 0xFF1E2A36);
            }
            painter.End();
            pic.SavePng(gpu, Path.Combine(dir, $"frames_{style}.png"));

            // up close: the top left corner, the middle of the bottom (the power light), the bottom left and right corners (Cyber's
            // bracket and size, its segments); each texel of the frame 4 x 4
            const int Z = 4, CW = 240, CH = 84;
            var crops = new[]
            {
                new RectangleF(outer.X - 24, outer.Y - 24, CW, CH), new RectangleF(mx - CW / 2, hole.Bottom - 24, CW, CH),
                new RectangleF(outer.X - 24, outer.Bottom + 24 - CH, CW, CH), new RectangleF(outer.Right + 24 - CW, outer.Bottom + 24 - CH, CW, CH),
            };
            using var zoom = new Surface(gpu, 2 * CW * Z + 16, 2 * CH * Z + 16);
            using var tz = Tinted(screens[0]);
            painter.Begin(zoom.Bitmap, 0xFF2C2C2A);
            for (int ci = 0; ci < crops.Length; ci++)
            {
                var c = crops[ci];
                float zx = ci % 2 * (CW * Z + 16), zy = ci / 2 * (CH * Z + 16);
                var dst = new RectangleF(zx, zy, CW * Z, CH * Z);
                painter.PushClip(dst);
                float ox = zx - c.X * Z, oy = zy - c.Y * Z, zw = frame.W * Z, zh = frame.H * Z;
                float wS = frame.W / k * ks * Z, hS = wS * shadow.H / shadow.W;           // (the shadow's picture: the screen's width x (1 + 2 Margin))
                painter.Image(shadow.Bitmap, new RectangleF(ox + zw / 2 - wS / 2, oy + zh / 2 - hS / 2, wS, hS));
                painter.ImageNearest(frame.Bitmap, new RectangleF(ox, oy, zw, zh));
                painter.Image(tz, new RectangleF(ox, oy, zw, zh));
                painter.Fill(new RectangleF(ox + hole.X * Z, oy + hole.Y * Z, hole.Width * Z, hole.Height * Z), screens[0]);   // (in front: the tuck under it)
                painter.PopClip();
            }
            painter.End();
            zoom.SavePng(gpu, Path.Combine(dir, $"frames_{style}_zoom.png"));
        }
        cfg.Data.Appearance = new AppearanceConfig { Clock24h = true };
        Theme.Apply(cfg.Data.Appearance);
        Log.Info("snapshot (frames only) written to " + dir);
        return WantsExit(failed0);
    }
}
