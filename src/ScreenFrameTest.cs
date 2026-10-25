using System;
using System.Drawing;
using System.IO;

namespace Orbit;

// --snapshot with ORBIT_SNAP_ONLY=frames: the screens' frame and shadow (Panels/ScreenFrame.cs) in every style - frames_<style>.png: three
// screens side by side in a dim room as the frame and the shadow sit round them (flat here: VR bends them round you) - and the checks:
// each picture's shape, the frame clear where the screen is and solid on its bezel, the shadow clear inside the frame, darker under it
// than over it, nothing at the edge of its room.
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
            using var shadow = ScreenFrame.DrawShadow(painter, hw);
            var fp = frame.ReadPixels(gpu);
            float k = 1 + 2 * ScreenFrame.Bezel, m = frame.W * ScreenFrame.Bezel / k;
            bool hole = A(fp, frame.W, frame.W / 2f, frame.H / 2f) == 0 && A(fp, frame.W, m + 2, m + 2) == 0 && A(fp, frame.W, frame.W - m - 3, frame.H - m - 3) == 0;
            bool bezel = A(fp, frame.W, frame.W / 2f, m / 2) > 0 && A(fp, frame.W, frame.W / 2f, frame.H - m / 2) > 0 && A(fp, frame.W, m / 2, frame.H / 2f) > 0;
            float shape = frame.H / (float)frame.W, want = (hw + 2 * ScreenFrame.Bezel) / k;
            var sp = shadow.ReadPixels(gpu);
            float ks = 1 + 2 * ScreenFrame.Margin, spx = shadow.W / ks, fh = spx * (hw + 2 * ScreenFrame.Bezel) / 2;
            bool inside = A(sp, shadow.W, shadow.W / 2f, shadow.H / 2f) == 0 && A(sp, shadow.W, shadow.W / 2f, shadow.H / 2f + fh - 2) == 0;
            uint under = A(sp, shadow.W, shadow.W / 2f, shadow.H / 2f + fh + 3), over = A(sp, shadow.W, shadow.W / 2f, shadow.H / 2f - fh - 3), corner = A(sp, shadow.W, 1, 1);
            Want($"frames {style}: the frame's shape {shape:0.0000} (want {want:0.0000}), clear where the screen is {hole}, its bezel there {bezel}; the shadow " +
                 $"clear inside the frame {inside}, under it {under} over it {over} (want more under, over 40), its room's corner {corner} (want 0)",
                MathF.Abs(shape - want) < 0.002f && hole && bezel && inside && under > over && under > 40 && corner == 0);

            // the picture: three screens in a dim room, each as the overlays put it - the shadow's room, the frame, the screen
            Theme.Apply(new AppearanceConfig { Clock24h = true });       // (the room and the made-up screens in no style's colours)
            using var pic = new Surface(gpu, 1400, 520);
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
                painter.Fill(screen, i == 1 ? 0xFF3C6E9E : 0xFF4D7FA8);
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
