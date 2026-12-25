using System.Collections.Concurrent;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace CoolerScreen;

/// <summary>Caracteres de uma fonte no formato da tela: cada um em uma célula de largura fixa.</summary>
sealed class GlyphFont
{
    public const string NumberChars = "0123456789.-";
    /// <summary>Ordem lida do tema original: dígitos, pontuação e ano, mês, dia, hora, minuto, segundo.</summary>
    public const string ClockChars = "0123456789.-/ :年月日时分秒";

    static readonly ConcurrentDictionary<(string, bool, double), GlyphFont> Cache = new();
    readonly Typeface _typeface;
    readonly double _size;
    readonly int _digit;

    public int Height { get; }

    public static GlyphFont Get(Element e) => Cache.GetOrAdd((e.Font, e.Bold, e.FontSize), k => new GlyphFont(k.Item1, k.Item2, k.Item3));

    GlyphFont(string family, bool bold, double size)
    {
        _typeface = new Typeface(new FontFamily(family), FontStyles.Normal, bold ? FontWeights.Bold : FontWeights.Normal, FontStretches.Normal);
        _size = size;
        _digit = "0123456789".Max(c => (int)Math.Ceiling(Format(c, Brushes.White).WidthIncludingTrailingWhitespace));
        Height = (int)Math.Ceiling(Format('0', Brushes.White).Height);
    }

    FormattedText Format(char c, Brush brush) =>
        new(c.ToString(), CultureInfo.InvariantCulture, FlowDirection.LeftToRight, _typeface, _size, brush, 1);

    public int CellWidth(char c) => char.IsAsciiDigit(c) ? _digit
        : Math.Max(1, (int)Math.Ceiling(Format(c, Brushes.White).WidthIncludingTrailingWhitespace));

    public int Measure(string text) => text.Sum(CellWidth);

    /// <summary>Desenha como a tela faz: célula por célula.</summary>
    public void Draw(DrawingContext dc, string text, double x, double y, Brush brush)
    {
        foreach (char c in text)
        {
            var glyph = Format(c, brush);
            int cell = CellWidth(c);
            dc.DrawText(glyph, new Point(x + (cell - glyph.WidthIncludingTrailingWhitespace) / 2, y));
            x += cell;
        }
    }

    /// <summary>Um byte de opacidade por pixel, caractere após caractere.</summary>
    public byte[] Rasterize(string chars)
    {
        using var output = new MemoryStream();
        foreach (char c in chars)
        {
            int width = CellWidth(c);
            var visual = new DrawingVisual();
            using (var dc = visual.RenderOpen()) Draw(dc, c.ToString(), 0, 0, Brushes.White);
            var bitmap = new RenderTargetBitmap(width, Height, 96, 96, PixelFormats.Pbgra32);
            bitmap.Render(visual);
            var pixels = new byte[width * Height * 4];
            bitmap.CopyPixels(pixels, width * 4, 0);
            for (int i = 3; i < pixels.Length; i += 4) output.WriteByte(pixels[i]);
        }
        return output.ToArray();
    }
}

/// <summary>Quadros do fundo já em 480x480. Uma imagem parada tem um só.</summary>
sealed record BackgroundFrames(int Count, int DelayMs, Func<int, BitmapSource> Get);

static class ThemeRenderer
{
    public const int Size = 480;
    const int MaxFrames = VideoSource.MaxFrames;
    static readonly ConcurrentDictionary<string, BackgroundFrames?> Images = new();

    public static Color ParseColor(string text)
    {
        try { return (Color)ColorConverter.ConvertFromString(text); }
        catch (FormatException) { return Colors.White; }
    }

    static SolidColorBrush Brush(string color)
    {
        var brush = new SolidColorBrush(ParseColor(color));
        brush.Freeze();
        return brush;
    }

    /// <summary>Área ocupada, incluindo a unidade ao lado do número.</summary>
    public static Rect Bounds(Element e)
    {
        switch (e.Kind)
        {
            case ElementKind.Text:
                var text = Text(e, e.Text.Length == 0 ? " " : e.Text, e.FontSize);
                return new Rect(e.X, e.Y, Math.Max(8, text.WidthIncludingTrailingWhitespace), text.Height);
            case ElementKind.Value:
                double unit = e.Unit.Length == 0 ? 0 : UnitGap + Text(e, e.Unit, UnitSize(e)).WidthIncludingTrailingWhitespace;
                return new Rect(e.X, e.Y, e.Width + unit, GlyphFont.Get(e).Height);
            case ElementKind.Clock:
                return new Rect(e.X, e.Y, e.Width, GlyphFont.Get(e).Height);
            default:
                return new Rect(e.X, e.Y, e.Width, e.Height);
        }
    }

    const double UnitGap = 4;
    static double UnitSize(Element e) => Math.Max(10, e.FontSize * 0.45);

    static FormattedText Text(Element e, string text, double size) => new(text, CultureInfo.InvariantCulture,
        FlowDirection.LeftToRight, new Typeface(new FontFamily(e.Font), FontStyles.Normal,
            e.Bold ? FontWeights.Bold : FontWeights.Normal, FontStretches.Normal), size, Brush(e.Color), 1);

    /// <summary>Fundo e itens fixos: é o que vai pintado nos quadros.</summary>
    public static void DrawStatic(DrawingContext dc, ThemeDoc doc, int frame)
    {
        var area = new Rect(0, 0, Size, Size);
        Color c1 = ParseColor(doc.Color1), c2 = ParseColor(doc.Color2);
        Brush fill = doc.Style switch
        {
            BackgroundStyle.Solid => new SolidColorBrush(c1),
            BackgroundStyle.Linear => new LinearGradientBrush(c1, c2, 90),
            _ => new RadialGradientBrush(c1, c2),
        };
        dc.DrawRectangle(fill, null, area);

        if (LoadImage(doc.Image) is { } image)
        {
            dc.DrawImage(image.Get(frame % image.Count), area);
            if (doc.Dim > 0) dc.DrawRectangle(new SolidColorBrush(Color.FromArgb((byte)(doc.Dim * 2.55), 0, 0, 0)), null, area);
        }

        foreach (var e in doc.Elements)
        {
            switch (e.Kind)
            {
                case ElementKind.Text:
                    dc.DrawText(Text(e, e.Text, e.FontSize), new Point(e.X, e.Y));
                    break;
                case ElementKind.Value when e.Unit.Length > 0:
                    var unit = Text(e, e.Unit, UnitSize(e));
                    var number = Text(e, "0", e.FontSize);
                    dc.DrawText(unit, new Point(e.X + e.Width + UnitGap, e.Y + number.Baseline - unit.Baseline));
                    break;
                case ElementKind.Ring:
                    double t = Math.Min(e.Thickness, Math.Min(e.Width, e.Height) / 2);
                    dc.DrawEllipse(null, new Pen(Brush(e.Color), t), new Point(e.X + e.Width / 2, e.Y + e.Height / 2),
                        (e.Width - t) / 2, (e.Height - t) / 2);
                    break;
                case ElementKind.Box:
                    double radius = Math.Min(8, Math.Min(e.Width, e.Height) / 2);
                    dc.DrawRoundedRectangle(Brush(e.Color), null, new Rect(e.X, e.Y, e.Width, e.Height), radius, radius);
                    break;
                case ElementKind.Image:
                    if (LoadPicture(e.Text) is { } picture) dc.DrawImage(picture, new Rect(e.X, e.Y, e.Width, e.Height));
                    break;
            }
        }
    }

    /// <summary>Números, relógio e medidores, imitando o que o firmware desenha por cima.</summary>
    public static void DrawLive(DrawingContext dc, ThemeDoc doc, IReadOnlyDictionary<int, int>? values)
    {
        foreach (var e in doc.Elements.Where(e => e.IsLive))
        {
            int value = values is null ? SensorCatalog.Get(e.Channel).Sample : values.GetValueOrDefault(e.Channel);
            if (e.IsMeter) { DrawMeter(dc, e, Math.Clamp(value, 0, 100) / 100.0); continue; }
            var font = GlyphFont.Get(e);
            string text = e.Kind == ElementKind.Clock ? ClockText(e.Text, DateTime.Now) : value.ToString(CultureInfo.InvariantCulture);
            double free = e.Width - font.Measure(text);
            dc.PushClip(new RectangleGeometry(new Rect(e.X, e.Y, e.Width, font.Height)));
            font.Draw(dc, text, e.X + free * e.Align / 2, e.Y, Brush(e.Color));
            dc.Pop();
        }
    }

    static void DrawMeter(DrawingContext dc, Element e, double part)
    {
        var area = new Rect(e.X, e.Y, e.Width, e.Height);
        if (e.Kind == ElementKind.Bar)
        {
            dc.DrawRectangle(Brush(e.BackColor), null, area);
            dc.DrawRectangle(Brush(e.Color), null, area with { Width = area.Width * part });
            return;
        }
        double t = Math.Min(e.Thickness, e.Width / 2), radius = (e.Width - t) / 2, angle = part * 2 * Math.PI;
        var center = new Point(e.X + e.Width / 2, e.Y + e.Width / 2);
        dc.DrawEllipse(null, new Pen(Brush(part < 1 ? e.BackColor : e.Color), t), center, radius, radius);
        if (part is <= 0 or >= 1) return;
        // Começa embaixo e gira no sentido horário, como na amostra do editor do fabricante.
        var arc = new StreamGeometry();
        using (var path = arc.Open())
        {
            path.BeginFigure(center + new Vector(0, radius), false, false);
            path.ArcTo(center + new Vector(-Math.Sin(angle), Math.Cos(angle)) * radius, new Size(radius, radius), 0, part > 0.5, SweepDirection.Clockwise, true, false);
        }
        dc.DrawGeometry(null, new Pen(Brush(e.Color), t), arc);
    }

    /// <summary>Quarto inferior direito do anel, um byte de opacidade por pixel. A tela espelha o resto.</summary>
    public static byte[] GaugeMask(int radius, double thickness)
    {
        double t = Math.Min(thickness, radius - 0.5), line = radius - 0.5 - t / 2;
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen()) dc.DrawEllipse(null, new Pen(Brushes.White, t), new Point(0.5, 0.5), line, line);
        var bitmap = new RenderTargetBitmap(radius, radius, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        var pixels = new byte[radius * radius * 4];
        bitmap.CopyPixels(pixels, radius * 4, 0);
        return [.. Enumerable.Range(0, radius * radius).Select(i => pixels[i * 4 + 3])];
    }

    static string ClockText(string format, DateTime now) => string.Concat(format.Select(c => c switch
    {
        '1' => now.Year.ToString("0000"), '2' => now.Month.ToString("00"), '3' => now.Day.ToString("00"),
        '4' => now.Hour.ToString("00"), '5' => now.Minute.ToString("00"), '6' => now.Second.ToString("00"),
        _ => c.ToString(),
    }));

    public static int FrameCount(ThemeDoc doc) => LoadImage(doc.Image)?.Count ?? 1;
    public static int FrameDelay(ThemeDoc doc) => LoadImage(doc.Image)?.DelayMs ?? 1000;

    public static BitmapSource Render(ThemeDoc doc, int frame, bool live = false)
    {
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            DrawStatic(dc, doc, frame);
            if (live) DrawLive(dc, doc, null);
        }
        var bitmap = new RenderTargetBitmap(Size, Size, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        bitmap.Freeze();
        return bitmap;
    }

    static readonly ConcurrentDictionary<string, BitmapSource?> Pictures = new();

    static BitmapSource? LoadPicture(string path) => path.Length == 0 ? null : Pictures.GetOrAdd(path, p =>
    {
        try
        {
            var bitmap = new BitmapImage();
            bitmap.BeginInit();
            bitmap.CacheOption = BitmapCacheOption.OnLoad;
            bitmap.UriSource = new Uri(p);
            bitmap.EndInit();
            bitmap.Freeze();
            return bitmap;
        }
        catch (Exception e) when (e is IOException or NotSupportedException or FileFormatException or UriFormatException) { return null; }
    });

    public static double PictureAspect(string path) => LoadPicture(path) is { } p ? (double)p.PixelWidth / p.PixelHeight : 1;

    /// <summary>Quadros extraídos de um vídeo. Lidos do disco a cada uso, para não ocupar memória.</summary>
    static BackgroundFrames LoadFolder(string folder)
    {
        string[] files = Directory.GetFiles(folder, "*.jpg");
        Array.Sort(files, StringComparer.Ordinal);
        if (files.Length == 0) throw new IOException("pasta sem quadros");
        var info = System.Text.Json.JsonSerializer.Deserialize<FrameFolder>(File.ReadAllText(Path.Combine(folder, FrameFolder.InfoName)));
        return new BackgroundFrames(files.Length, Math.Max(20, info?.DelayMs ?? 100), i =>
        {
            using var stream = File.OpenRead(files[i]);
            return Decode(stream);
        });
    }

    static BitmapSource Decode(Stream stream)
    {
        var frame = BitmapFrame.Create(stream, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
        frame.Freeze();
        return frame;
    }

    /// <summary>Carrega vídeo já extraído, imagem ou GIF, recortando para preencher a tela.</summary>
    static BackgroundFrames? LoadImage(string path) => path.Length == 0 ? null : Images.GetOrAdd(path, p =>
    {
        try
        {
            if (Directory.Exists(p)) return LoadFolder(p);
            using var image = System.Drawing.Image.FromFile(p);
            var time = System.Drawing.Imaging.FrameDimension.Time;
            bool animated = image.RawFormat.Equals(System.Drawing.Imaging.ImageFormat.Gif);
            int total = animated ? image.GetFrameCount(time) : 1;
            int step = (total + MaxFrames - 1) / MaxFrames;

            int delay = 100;
            if (total > 1 && image.PropertyIdList.Contains(0x5100))
            {
                byte[] raw = image.GetPropertyItem(0x5100)!.Value!;
                delay = (int)Enumerable.Range(0, raw.Length / 4).Average(i => BitConverter.ToInt32(raw, i * 4) * 10);
                if (delay < 20) delay = 100; // mesmo padrão dos navegadores para GIF sem tempo
            }

            double scale = Math.Max((double)Size / image.Width, (double)Size / image.Height);
            float w = (float)(image.Width * scale), h = (float)(image.Height * scale);
            var frames = new List<byte[]>(); // em JPEG, porque centenas de quadros abertos ocupariam muita memória
            for (int i = 0; i < total; i++)
            {
                if (total > 1) image.SelectActiveFrame(time, i); // em ordem: o GIF pode depender do quadro anterior
                if (i % step != 0) continue;
                using var canvas = new System.Drawing.Bitmap(Size, Size, System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
                using (var g = System.Drawing.Graphics.FromImage(canvas))
                {
                    g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
                    g.DrawImage(image, (Size - w) / 2, (Size - h) / 2, w, h);
                }
                var data = canvas.LockBits(new System.Drawing.Rectangle(0, 0, Size, Size),
                    System.Drawing.Imaging.ImageLockMode.ReadOnly, canvas.PixelFormat);
                var frame = BitmapSource.Create(Size, Size, 96, 96, PixelFormats.Pbgra32, null, data.Scan0, data.Stride * Size, data.Stride);
                canvas.UnlockBits(data);
                frames.Add(ThemeCompiler.Jpeg(frame, 95));
            }
            return new BackgroundFrames(frames.Count, delay * step, i => Decode(new MemoryStream(frames[i])));
        }
        catch (Exception e) when (e is IOException or OutOfMemoryException or ArgumentException or System.Text.Json.JsonException
            or System.Runtime.InteropServices.ExternalException) { return null; }
    });
}
