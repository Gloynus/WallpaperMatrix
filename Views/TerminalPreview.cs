using System.Globalization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using WallpaperMatrix.Models;

namespace WallpaperMatrix.Views;

/// <summary>
/// A deterministic, non-animated terminal sample. It mirrors the selected
/// typeface, geometry, weight and colours without starting a second renderer.
/// </summary>
internal sealed class TerminalPreview : FrameworkElement
{
    private int _motif;
    private static readonly string Glyphs = Rendering.MatrixGlyphSet.Glyphs;

    private bool _snowfall;
    private string _fontFamily = "MS Gothic";
    private double _fontSize = 30;
    private double _stretch;
    private double _weight;
    private double _signalHue = SignalColorModel.DefaultHue;
    private double _signalBrightness = SignalColorModel.DefaultBrightness;
    private double _backgroundHue = SignalColorModel.DefaultHue;
    private double _backgroundBrightness = 0.03;

    public void SetParameters(
        bool snowfall, int motif,
        string fontFamily,
        double fontSize,
        double stretch,
        double weight,
        double signalHue,
        double signalBrightness,
        double backgroundHue,
        double backgroundBrightness)
    {
        _snowfall = snowfall;
        _motif = motif;
        _fontFamily = string.IsNullOrWhiteSpace(fontFamily)
            ? "MS Gothic"
            : fontFamily;
        _fontSize = Math.Clamp(fontSize, 1.0, 48.0);
        _stretch = Math.Clamp(stretch, -99.0, 200.0);
        _weight = Math.Clamp(weight, -1.0, 1.0);
        _signalHue = SignalColorModel.NormalizeHue(signalHue);
        _signalBrightness = Math.Clamp(
            signalBrightness,
            0.0,
            SignalColorModel.MaximumBrightness);
        _backgroundHue = SignalColorModel.NormalizeHue(backgroundHue);
        _backgroundBrightness = Math.Clamp(
            backgroundBrightness,
            0.0,
            SignalColorModel.MaximumBrightness);
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext drawingContext)
    {
        base.OnRender(drawingContext);
        Rect bounds = new(0, 0, ActualWidth, ActualHeight);
        if (bounds.Width <= 1 || bounds.Height <= 1)
            return;

        SignalRgb background = SignalColorModel.ToBackgroundRgb(
            _backgroundHue,
            _backgroundBrightness);
        SignalRgb signal = SignalColorModel.ToRgb(
            _signalHue,
            _signalBrightness);
        drawingContext.DrawRectangle(
            Brush(background, 255),
            null,
            bounds);

        // WPF font sizes are device-independent pixels and are DPI-scaled by
        // the framework, exactly as the native atlas scales the configured
        // value. Do not shrink the sample to fit: the number of visible rows
        // is part of the preview and must match the real terminal density.
        double previewSize = _fontSize;
        double heightScale = GlyphGeometryModel.HeightScale(_stretch);
        double rowHeight = Math.Max(1.0, previewSize * 1.04 * heightScale);
        double columnWidth = Math.Max(3.0, previewSize * 0.92);
        int columns = Math.Max(1, (int)Math.Ceiling(bounds.Width / columnWidth));
        int rows = Math.Max(1, (int)Math.Ceiling(bounds.Height / rowHeight));

        if (_snowfall)
        {
            DrawSnow(drawingContext, bounds, columnWidth, rowHeight, signal);
            return;
        }

        if (_fontSize <= 1.5)
        {
            DrawDots(drawingContext, signal, columns, rows, columnWidth, rowHeight);
            return;
        }

        Rendering.GlyphAtlasData? atlas = _fontFamily == OperatorDefaults.OrnamentFont
            ? Rendering.OrnamentAtlas.Build(new AppSettings { Motif = _motif, GlyphWeight = _weight },
                (int)Math.Round(columnWidth), Math.Max(1, (int)Math.Round(rowHeight)))
            : null;
        Typeface typeface = CreateTypeface();
        double pixelsPerDip = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        drawingContext.PushClip(new RectangleGeometry(bounds));
        for (int column = 0; column < columns; column++)
        {
            int head = 1 + PositiveHash(column, 17) % Math.Max(2, rows + 2);
            int trail = 4 + PositiveHash(column, 31) % Math.Max(4, rows + 3);
            for (int row = 0; row < rows; row++)
            {
                int distance = head - row;
                if (distance < 0 || distance >= trail)
                    continue;

                double fade = 1.0 - distance / (double)Math.Max(1, trail);
                byte alpha = distance == 0
                    ? (byte)255
                    : (byte)Math.Clamp(28 + fade * 190, 0, 235);
                SignalRgb glyphColor = distance == 0
                    ? Mix(signal, new SignalRgb(1, 1, 1), 0.76)
                    : signal;
                int hash = PositiveHash(column * 131 + row * 47, 73);
                int slot = hash % (atlas?.GlyphCount ?? Glyphs.Length);
                if (distance == 0 || hash % 11 < 3)
                    glyphColor = new SignalRgb(1, 0.73, 0.35);
                else if (hash % 11 == 3)
                    glyphColor = new SignalRgb(1, 0.13, 0.18);
                if (atlas is not null)
                {
                    int w = atlas.CellWidth, h = atlas.CellHeight;
                    byte[] pixels = new byte[w*h*4];
                    for (int iy = 0; iy < h; iy++)
                    for (int ix = 0; ix < w; ix++)
                    {
                        int offset = (iy*w + ix)*4;
                        pixels[offset] = Channel(glyphColor.Blue);
                        pixels[offset+1] = Channel(glyphColor.Green);
                        pixels[offset+2] = Channel(glyphColor.Red);
                        pixels[offset+3] = (byte)(alpha * atlas.Pixels[iy*atlas.Width + slot*w + ix] / 255);
                    }
                    var tile = BitmapSource.Create(w,h,96,96,PixelFormats.Bgra32,null,pixels,w*4);
                    drawingContext.DrawImage(tile, new Rect(column * columnWidth,
                        row * rowHeight, columnWidth, rowHeight));
                    continue;
                }
                char glyph = Glyphs[slot];
                FormattedText text = new(
                    glyph.ToString(),
                    CultureInfo.InvariantCulture,
                    System.Windows.FlowDirection.LeftToRight,
                    typeface,
                    previewSize,
                    Brush(glyphColor, alpha),
                    pixelsPerDip);
                double x = column * columnWidth
                    + Math.Max(0, (columnWidth - text.WidthIncludingTrailingWhitespace) * 0.5);
                double y = row * rowHeight;
                drawingContext.PushTransform(
                    new ScaleTransform(1.0, heightScale, x, y));
                drawingContext.DrawText(text, new System.Windows.Point(x, y));
                drawingContext.Pop();
            }
        }
        drawingContext.Pop();
    }

    private void DrawSnow(DrawingContext dc, Rect bounds, double width, double height, SignalRgb signal)
    {
        var atlas = Rendering.OrnamentAtlas.Build(new AppSettings { Snowfall = true, Motif = _motif, GlyphWeight = _weight }, 48, 48);
        var random = new Random(1212);
        dc.PushClip(new RectangleGeometry(bounds));
        int count = Math.Clamp((int)(bounds.Width * bounds.Height / (width * height * 6)), 15, 150);
        for (int i = 0; i < count; i++)
        {
            int glyph = random.Next(atlas.GlyphCount);
            double size = 0.35 + random.NextDouble() * 1.65;
            byte[] pixels = new byte[48 * 48 * 4];
            for (int y = 0; y < 48; y++)
            for (int x = 0; x < 48; x++)
            {
                int offset = (y*48+x)*4;
                pixels[offset] = Channel(signal.Blue);
                pixels[offset+1] = Channel(signal.Green);
                pixels[offset+2] = Channel(signal.Red);
                pixels[offset+3] = (byte)(atlas.Pixels[y*atlas.Width + glyph*48 + x] * size * 0.5);
            }
            var tile = BitmapSource.Create(48,48,96,96,PixelFormats.Bgra32,null,pixels,192);
            dc.DrawImage(tile, new Rect(random.NextDouble()*bounds.Width - width*size/2,
                random.NextDouble()*bounds.Height - height*size/2, width*size, height*size));
        }
        dc.Pop();
    }

    private void DrawDots(
        DrawingContext drawingContext,
        SignalRgb signal,
        int columns,
        int rows,
        double columnWidth,
        double rowHeight)
    {
        for (int column = 0; column < columns; column++)
        {
            int head = PositiveHash(column, 19) % Math.Max(1, rows);
            for (int row = 0; row <= head; row++)
            {
                double fade = (row + 1.0) / (head + 1.0);
                byte alpha = (byte)Math.Clamp(35 + fade * 220, 0, 255);
                drawingContext.DrawRectangle(
                    Brush(signal, alpha),
                    null,
                    new Rect(
                        column * columnWidth,
                        row * rowHeight,
                        1,
                        1));
            }
        }
    }

    private Typeface CreateTypeface()
    {
        int openTypeWeight = _weight < 0
            ? 400 + (int)Math.Round(_weight * 300)
            : 400 + (int)Math.Round(_weight * 500);
        try
        {
            return new Typeface(
                new System.Windows.Media.FontFamily(_fontFamily),
                FontStyles.Normal,
                FontWeight.FromOpenTypeWeight(Math.Clamp(openTypeWeight, 100, 900)),
                FontStretches.Normal);
        }
        catch
        {
            return new Typeface(
                new System.Windows.Media.FontFamily("MS Gothic"),
                FontStyles.Normal,
                FontWeights.Normal,
                FontStretches.Normal);
        }
    }

    private static SolidColorBrush Brush(SignalRgb color, byte alpha)
    {
        System.Windows.Media.Color mediaColor = System.Windows.Media.Color.FromArgb(
            alpha,
            Channel(color.Red),
            Channel(color.Green),
            Channel(color.Blue));
        SolidColorBrush brush = new(mediaColor);
        brush.Freeze();
        return brush;
    }

    private static byte Channel(double value) =>
        (byte)Math.Clamp((int)Math.Round(value * 255), 0, 255);

    private static SignalRgb Mix(SignalRgb first, SignalRgb second, double amount)
    {
        amount = Math.Clamp(amount, 0.0, 1.0);
        return new SignalRgb(
            first.Red + (second.Red - first.Red) * amount,
            first.Green + (second.Green - first.Green) * amount,
            first.Blue + (second.Blue - first.Blue) * amount);
    }

    private static int PositiveHash(int value, int salt)
    {
        uint hash = (uint)(value + salt * 0x9E37);
        hash ^= hash >> 16;
        hash *= 0x7FEB352D;
        hash ^= hash >> 15;
        return (int)(hash & 0x7FFFFFFF);
    }
}
