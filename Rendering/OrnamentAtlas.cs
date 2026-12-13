using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using WallpaperMatrix.Models;

namespace WallpaperMatrix.Rendering;

// The ornaments are authored in a 100-unit square. Rasterize at atlas build
// time only, so even the finest needles cost one texture lookup per sample.
internal static class OrnamentAtlas
{
    public static GlyphAtlasData Build(AppSettings settings, int w, int h)
    {
        const int count = 24;
        const int styles = 5;
        int width = w * count, height = h * styles;
        int scale = Math.Max(w, h) <= 48 ? 4 : 2;
        using Bitmap sheet = new(width * scale, height * scale, PixelFormat.Format32bppArgb);
        using (Graphics g = Graphics.FromImage(sheet))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            for (int row = 0; row < styles; row++)
            {
                double weight = settings.GlyphWeight + (row switch
                {
                    1 => settings.HeadWeight,
                    3 => -0.5,
                    4 => 0.6,
                    _ => 0.0
                });
                float stroke = (float)Math.Clamp(8 + 4 * weight, 3, 14);
                using Pen pen = new(Color.White, stroke)
                {
                    StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round
                };
                for (int i = 0; i < count; i++)
                {
                    g.ResetTransform();
                    g.TranslateTransform((i + .5f) * w * scale, (row + .5f) * h * scale);
                    g.ScaleTransform(w * scale / 100f, h * scale / 100f);
                    if (settings.Snowfall)
                        DrawCrystal(g, pen, settings.Motif switch { 1 => i % 8, 2 => 12 + i % 12, _ => i });
                    else
                        Draw(g, pen, settings.Motif switch { 1 => 2 + i % 4, 2 => 14 + i % 9, _ => i });
                }
            }
        }

        byte[] ink = new byte[width * height];
        BitmapData data = sheet.LockBits(new Rectangle(0, 0, sheet.Width, sheet.Height),
            ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        try
        {
            byte[] line = new byte[data.Stride * scale];
            for (int y = 0; y < height; y++)
            {
                Marshal.Copy(data.Scan0 + y * line.Length, line, 0, line.Length);
                for (int x = 0; x < width; x++)
                {
                    int sum = 0;
                    for (int j = 0; j < scale; j++)
                        for (int k = 0; k < scale; k++)
                            sum += line[j * data.Stride + (x * scale + k) * 4 + 3];
                    ink[y * width + x] = (byte)(sum / (scale * scale));
                }
            }
        }
        finally { sheet.UnlockBits(data); }
        return new(ink, width, height, w, h, count, styles,
            GlyphAtlasBuilder.MeasureInkCoverage(ink, width, w, h, count));
    }

    private static PointF[] Star(int arms, float outer, float inner) =>
        Enumerable.Range(0, arms * 2).Select(i =>
        {
            float angle = i * MathF.PI / arms;
            float radius = i % 2 == 0 ? outer : inner;
            return new PointF(MathF.Sin(angle) * radius, -MathF.Cos(angle) * radius);
        }).ToArray();

    // 24 sixfold crystals, ordered from powder to heavily rimed flakes.
    // The existing image matcher uses measured coverage, not this ordering.
    private static void DrawCrystal(Graphics g, Pen basePen, int index)
    {
        int kind = index / 4;
        int variant = index % 4;
        float radius = 30 + 2 * kind + variant;
        using Pen p = (Pen)basePen.Clone();
        p.Width = Math.Clamp(p.Width * (0.50f + kind * 0.083f), 2f, 10f);
        g.RotateTransform(variant * 8 + kind * 3);
        if (kind >= 3)
            g.DrawPolygon(p, Star(6, 14 + variant, 12));
        if (kind == 5)
            g.FillPolygon(Brushes.White, Star(6, 30, 16));
        for (int arm = 0; arm < 6; arm++)
        {
            g.DrawLine(p, 0, 0, 0, -radius);
            if (kind > 0)
            {
                float joint = radius * (0.45f + 0.045f * variant);
                float fork = 8 + kind;
                g.DrawLines(p, new PointF[] { new(-fork,-joint-fork), new(0,-joint), new(fork,-joint-fork) });
            }
            if (kind == 2 || kind >= 4)
                g.DrawLines(p, new PointF[] { new(-7,-radius+1), new(0,-radius+9), new(7,-radius+1) });
            if (variant == 2 || kind == 4)
                g.FillEllipse(Brushes.White, -4, -radius - 4, 8, 8);
            g.RotateTransform(60);
        }
    }

    private static void Draw(Graphics g, Pen p, int index)
    {
        float thickness = p.Width;
        void Pearl(float r) => g.FillEllipse(Brushes.White, -r, -r, 2*r, 2*r);
        switch (index)
        {
            case 0: case 1:
                Pearl(thickness + 6 * index);
                break;
            case 2: case 3: case 4: case 5:
                g.FillPolygon(Brushes.White, Star(index == 5 ? 8 : 4,
                    22 + (index - 2) * 7, thickness + (index == 4 ? 4 : 0)));
                break;
            case >= 6 and <= 11:
                int arms = index >= 10 ? 8 : 6;
                if (index % 2 == 1) g.RotateTransform(90f / arms);
                for (int a = 0; a < arms; a++)
                {
                    g.DrawLine(p, 0, 0, 0, -40);
                    if (index is 6 or 7 or 10)
                        g.DrawLines(p, new PointF[] { new(-11,-28), new(0,-18), new(11,-28) });
                    if (index is 8 or 11)
                        g.FillEllipse(Brushes.White, -7, -42, 14, 14);
                    g.RotateTransform(360f / arms);
                }
                break;
            case 12: case 13:
                g.DrawPolygon(p, Star(4, 37, 22));
                if (index == 13) Pearl(thickness);
                break;
            case 14: case 15: case 22:
                g.DrawLine(p, 0, -39, 0, -26);
                g.DrawLine(p, -8, -31, 8, -31);
                g.DrawEllipse(p, -30, -22, 60, 60);
                if (index == 15) g.DrawLines(p, new PointF[] {
                    new(-27,4), new(-13,15), new(0,4), new(13,15), new(27,4) });
                if (index == 22)
                {
                    g.FillEllipse(Brushes.White, -29, -21, 58, 58);
                    g.CompositingMode = CompositingMode.SourceCopy;
                    g.FillEllipse(Brushes.Transparent, -19, -13, 14, 14);
                    g.CompositingMode = CompositingMode.SourceOver;
                }
                break;
            case 16: case 17:
                g.DrawPolygon(p, Star(index == 16 ? 5 : 6, 40, 20));
                break;
            case 18: case 19: case 20: case 21:
                g.FillPolygon(Brushes.White, Star(index - 13, 45, 12 + thickness + (index - 18)*2));
                break;
            case 23:
                Pearl(28 + thickness);
                g.CompositingMode = CompositingMode.SourceCopy;
                g.FillPolygon(Brushes.Transparent, Star(4, 27, 8));
                g.CompositingMode = CompositingMode.SourceOver;
                break;
        }
    }
}
