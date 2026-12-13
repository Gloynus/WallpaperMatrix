using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using WallpaperMatrix.Models;

namespace WallpaperMatrix.Services;

// Original monochrome stencils. The normal image worker analyses these PNGs
// exactly as it would a user's photo. Only the resulting cell tones reach D3D.
internal static class ChristmasScenes
{
    private static readonly (string Name, Action<Graphics> Paint)[] Scenes =
    [
        ("01 — Первая звезда", Tree),
        ("02 — Хрусталь", Crystal),
        ("03 — Сочельник", Village)
    ];

    public static void Initialize(AppSettings settings)
    {
        if (File.Exists(PortableStorage.PlaylistsPath)) return;
        ImagePlaylist? playlist = settings.ImagePlaylists.Find(p => p.Id == OperatorDefaults.ChristmasPlaylistId);
        if (playlist is null || playlist.Entries.Count != 0) return;
        try
        {
            playlist.Entries = Create(Path.Combine(PortableStorage.DataDirectory, "Scenes"));
        }
        catch (Exception ex)
        {
            DiagnosticLog.Write("Не удалось подготовить зимние сцены.", ex);
        }
    }

    public static void ResolvePortablePaths(List<ImagePlaylist> loaded)
    {
        ImagePlaylist? playlist = loaded.Find(p => p.Id == OperatorDefaults.ChristmasPlaylistId);
        if (playlist is null) return;
        foreach (var entry in playlist.Entries)
        {
            string name = Path.GetFileName(entry.Path);
            if (!Scenes.Any(scene => name == scene.Name + ".png")
                || !entry.Path.EndsWith(Path.Combine("OperatorData", "Scenes", name),
                    StringComparison.OrdinalIgnoreCase)) continue;
            string local = Path.Combine(PortableStorage.DataDirectory, "Scenes", name);
            if (File.Exists(local)) entry.Path = local;
        }
    }

    internal static List<ImagePlaylistEntry> Create(string directory)
    {
        Directory.CreateDirectory(directory);
        List<ImagePlaylistEntry> entries = [];
        foreach (var scene in Scenes)
        {
            string path = Path.Combine(directory, scene.Name + ".png");
            if (!File.Exists(path))
            {
                using Bitmap bitmap = new(1600, 900);
                using (Graphics g = Graphics.FromImage(bitmap))
                {
                    g.Clear(Color.Black);
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    scene.Paint(g);
                }
                using FileStream file = new(path, FileMode.CreateNew, FileAccess.Write);
                bitmap.Save(file, ImageFormat.Png);
            }
            entries.Add(new() { Path = path });
        }
        return entries;
    }

    private static void Star(Graphics g, float x, float y, float outer, int points = 4)
    {
        PointF[] path = new PointF[2 * points];
        for (int i = 0; i < path.Length; i++)
        {
            float angle = MathF.PI * i / points;
            float radius = i % 2 == 0 ? outer : outer * (points == 4 ? .29f : .45f);
            path[i] = new(x + radius * MathF.Sin(angle), y - radius * MathF.Cos(angle));
        }
        g.FillPolygon(Brushes.White, path);
    }

    private static void Fir(Graphics g, int x, int y, float size, Brush fill)
    {
        GraphicsState saved = g.Save();
        g.TranslateTransform(x, y);
        g.ScaleTransform(size, size);
        g.FillRectangle(fill, -31, -116, 62, 116);
        for (int i = 0; i < 4; i++)
        {
            int w = 113 + 53 * i;
            int top = -622 + i * 112;
            int bottom = top + 208;
            g.FillPolygon(fill, new Point[] { new(0, top), new(w, bottom),
                new(w / 2, bottom - 22), new(0, bottom + 12),
                new(-w / 2, bottom - 22), new(-w, bottom) });
        }
        g.Restore(saved);
    }

    private static void Tree(Graphics g)
    {
        Fir(g, 800, 799, 1.04f, Brushes.Gray);
        using Pen ribbon = new(Color.White, 22) { StartCap = LineCap.Round, EndCap = LineCap.Round };
        for (int i = 0; i < 4; i++)
        {
            int y = 282 + i * 119;
            int w = 76 + i * 54;
            g.DrawBezier(ribbon, 800 - w, y + 20, 800 - w / 3, y + 70,
                800 + w / 2, y + 40, 800 + w, y - 4);
        }
        foreach (var (x,y) in new[] { (798,247), (753,377), (856,357), (690,500),
                 (822,492), (908,463), (758,617), (937,578), (642,620), (855,671) })
            g.FillEllipse(Brushes.White, x-21, y-21, 42, 42);
        Star(g, 800, 104, 96, 5);
        foreach (var (x,y,r) in new[] { (482,286,48), (1084,207,36), (1170,473,58),
                 (339,514,31), (1260,328,24), (607,152,23) })
            Star(g, x,y,r);
        foreach (var (x,y,w) in new[] { (368,692,129), (487,742,110), (1030,726,131), (1169,681,87) })
        {
            g.FillRectangle(Brushes.Silver, x,y,w,106);
            g.FillRectangle(Brushes.White, x-7,y,w+14,25);
            g.FillRectangle(Brushes.White, x+w/2-10,y,20,106);
            using Pen bow = new(Color.White, 13);
            g.DrawEllipse(bow, x+w/2-38,y-32,38,32);
            g.DrawEllipse(bow, x+w/2,y-32,38,32);
        }
    }

    private static void Crystal(Graphics g)
    {
        using Pen branch = new(Color.White, 29) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
        using Pen wire = new(Color.Silver, 13);
        GraphicsState saved = g.Save();
        g.TranslateTransform(800, 450);
        for (int i = 0; i < 6; i++)
        {
            g.DrawLine(branch, 0,-86,0,-353);
            g.DrawLines(branch, new Point[] { new(-82,-303), new(0,-222), new(82,-303) });
            g.DrawLines(branch, new Point[] { new(-72,-167), new(0,-86), new(72,-167) });
            g.DrawLine(wire, 0,-167,145,-84);
            Star(g, 0,-370,45);
            g.RotateTransform(60);
        }
        Star(g,0,0,64,6);
        g.Restore(saved);
        foreach (int side in new[] { -1, 1 })
        {
            foreach (var (offset,y,r) in new[] { (493, 484, 116), (645, 246, 70) })
            {
                int x = 800 + side * offset;
                g.DrawLine(wire, x,0,x,y-r);
                g.FillRectangle(Brushes.White, x-19,y-r-23,38,31);
                g.FillEllipse(Brushes.Silver,x-r,y-r,2*r,2*r);
                g.DrawEllipse(wire,x-r,y-r,2*r,2*r);
                g.FillRectangle(Brushes.Black,x-r,y-18,2*r,36);
                g.FillEllipse(Brushes.White,x-r/2,y-r/2,r/3,r/3);
            }
            Star(g,800+side*389,222,39);
            Star(g,800+side*469,711,53);
        }
    }

    private static void Village(Graphics g)
    {
        g.FillEllipse(Brushes.White, 963, 87, 228, 228);
        g.FillEllipse(Brushes.Black, 1024, 41, 214, 214);
        Star(g,1141,222,53);
        Star(g,527,188,42);
        Star(g,293,319,35);
        foreach (var (x,y,s) in new[] { (183,742,.39f), (343,732,.67f), (463,753,.44f),
                 (1168,746,.51f), (1284,730,.68f), (1423,760,.38f) })
            Fir(g,x,y,s,Brushes.DarkGray);
        using Pen roof = new(Color.White, 34) { LineJoin = LineJoin.Round };
        g.FillRectangle(Brushes.Gray, 619, 493, 453, 241);
        g.FillPolygon(Brushes.Gray, new Point[] { new(595,515),new(737,360),new(977,360),new(1107,515) });
        g.DrawLines(roof, new Point[] { new(752,362),new(977,362),new(1107,515),new(762,515) });
        for (int x = 820; x < 1050; x += 87)
            Window(g,x,594,38,77);
        g.FillRectangle(Brushes.DarkGray, 562, 361, 206, 377);
        g.FillPolygon(Brushes.White, new Point[] { new(540,373),new(665,153),new(790,373) });
        g.FillEllipse(Brushes.Black,616,399,98,98);
        g.FillEllipse(Brushes.White,640,423,50,50);
        Window(g,633,598,65,136);
        using Pen cross = new(Color.White, 19);
        g.DrawLine(cross,665,92,665,200);
        g.DrawLine(cross,620,134,710,134);
        g.DrawBezier(roof,73,785,508,628,1107,817,1510,713);
        using Pen snow = new(Color.Silver, 15);
        g.DrawBezier(snow,296,821,637,731,950,887,1301,798);
    }

    private static void Window(Graphics g, int x, int y, int width, int height)
    {
        g.FillRectangle(Brushes.Black,x-12,y-12,width+24,height+24);
        g.FillEllipse(Brushes.Black,x-12,y-width/2-12,width+24,width+24);
        g.FillRectangle(Brushes.White,x,y,width,height);
        g.FillEllipse(Brushes.White,x,y-width/2,width,width);
    }
}
