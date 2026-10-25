using System;
using System.Drawing;
using System.IO;
using System.Numerics;

namespace Orbit;

// --snapshot with ORBIT_SNAP_ONLY=frames: the screens' frame, light and shadow (Panels/ScreenFrame.cs) in every style - frames_<style>.png:
// three screens side by side in a dim room as the overlays sit round them (flat here: VR bends them round you), each frame lit by its
// screen's colour - and the checks: each picture's shape, the frame clear where the screen is, solid on its bezel and clear in the margin
// round it (its edge a smooth one); the light strongest along the screen's edge, fading out over the bezel, clear in the screen and
// outside the frame; the shadow clear inside the frame, darker under it than over it, nothing at the edge of its room.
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
            bool clear = A(fp, frame.W, mx, my) == 0 && A(fp, frame.W, hole.X + 2, hole.Y + 2) == 0 && A(fp, frame.W, hole.Right - 3, hole.Bottom - 3) == 0;
            bool bezel = A(fp, frame.W, mx, outer.Y + m / 2) > 200 && A(fp, frame.W, mx, outer.Bottom - m / 2) > 200 &&
                         A(fp, frame.W, outer.X + m / 2, my) > 200 && A(fp, frame.W, outer.Right - m / 2, my) > 200;
            bool margin = A(fp, frame.W, mx, 0.5f) == 0 && A(fp, frame.W, 0.5f, my) == 0 && A(fp, frame.W, frame.W - 1, frame.H - 1) == 0;
            // the light: at the screen's edge, half-way, at the frame's edge; none in the screen or the margin
            var lp = light.ReadPixels(gpu);
            uint near = A(lp, light.W, mx, hole.Y - 1.5f), half = A(lp, light.W, mx, hole.Y - m / 2), rim = A(lp, light.W, mx, outer.Y + 1.5f);
            bool lightOk = near > half && half > rim && near > 60 && A(lp, light.W, mx, my) == 0 && A(lp, light.W, mx, 0.5f) == 0;
            // the shadow
            var sp = shadow.ReadPixels(gpu);
            float ks = 1 + 2 * ScreenFrame.Margin, spx = shadow.W / ks, fh = spx * (hw + 2 * ScreenFrame.Bezel) / 2;
            bool inside = A(sp, shadow.W, shadow.W / 2f, shadow.H / 2f) == 0 && A(sp, shadow.W, shadow.W / 2f, shadow.H / 2f + fh - 2) == 0;
            uint under = A(sp, shadow.W, shadow.W / 2f, shadow.H / 2f + fh + 3), over = A(sp, shadow.W, shadow.W / 2f, shadow.H / 2f - fh - 3), corner = A(sp, shadow.W, 1, 1);
            Want($"frames {style}: the frame's shape {shape}, clear where the screen is {clear}, its bezel {bezel}, the clear margin round it {margin}; " +
                 $"the light at the screen's edge {near} > half-way {half} > the frame's edge {rim}, none in the screen or the margin {lightOk}; " +
                 $"the shadow clear inside the frame {inside}, under it {under} over it {over}, its room's corner {corner}",
                shape && clear && bezel && margin && lightOk && inside && under > over && under > 40 && corner == 0);

            // the picture: three screens in a dim room, each as the overlays put it - the shadow's room, the frame, its light, the screen
            Theme.Apply(new AppearanceConfig { Clock24h = true });       // (the room and the made-up screens in no style's colours)
            using var pic = new Surface(gpu, 1400, 520);
            uint[] screens = { 0xFF4D7FA8, 0xFFB0603A, 0xFF4D9A5A };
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
                // the light, tinted as SteamVR tints it: the screen's colour, graded as Ambilight grades it, a little more
                var c = Vector3.Min(Ambilight.Grade(new Vector3((screens[i] >> 16) & 0xFF, (screens[i] >> 8) & 0xFF, screens[i] & 0xFF) / 255f) * 1.4f, Vector3.One);
                var tinted = new uint[lp.Length];
                for (int j = 0; j < lp.Length; j++)
                {
                    uint a = lp[j] >> 24;
                    tinted[j] = (a << 24) | ((uint)(a * c.X) << 16) | ((uint)(a * c.Y) << 8) | (uint)(a * c.Z);
                }
                using (var tb = painter.CreateBitmap(tinted, light.W, light.H)) painter.Image(tb, new RectangleF(cx - wF / 2, cy - hF / 2, wF, hF));
                painter.Fill(screen, screens[i]);
                painter.Fill(new RectangleF(screen.X + 40, screen.Y + 30, 200, 120), 0xFFE9EEF2);
                painter.Fill(new RectangleF(screen.X, screen.Bottom - 14, screen.Width, 14), 0xFF1E2A36);
            }
            painter.End();
            pic.SavePng(gpu, Path.Combine(dir, $"frames_{style}.png"));
        }
        cfg.Data.Appearance = new AppearanceConfig { Clock24h = true };
        Theme.Apply(cfg.Data.Appearance);
        Log.Info("snapshot (frames only) written to " + dir);
        return WantsExit(failed0);
    }
}
