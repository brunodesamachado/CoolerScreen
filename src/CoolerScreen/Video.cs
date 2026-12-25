using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Windows.Media.Editing;
using Windows.Storage;

namespace CoolerScreen;

/// <summary>
/// Vídeo como fundo: a tela só toca quadros JPEG, então um trecho do vídeo vira uma pasta de quadros.
/// Usa o decodificador do próprio Windows, sem programas extras.
/// </summary>
sealed class VideoSource
{
    public const int MaxFrames = 240;
    public const string Extensions = "*.mp4;*.mov;*.m4v;*.avi;*.wmv;*.mkv;*.webm";

    readonly MediaComposition _composition = new();
    int _width, _height;

    public TimeSpan Duration => _composition.Duration;

    public static async Task<VideoSource> Open(string path)
    {
        try
        {
            var clip = await MediaClip.CreateFromFileAsync(await StorageFile.GetFileFromPathAsync(path));
            var video = clip.GetVideoEncodingProperties();
            var source = new VideoSource();
            source._composition.Clips.Add(clip);
            // Pede o quadro já perto do tamanho da tela, preenchendo o lado menor.
            double scale = (double)ThemeRenderer.Size / Math.Max(1, Math.Min(video.Width, video.Height));
            (source._width, source._height) = ((int)Math.Ceiling(video.Width * scale), (int)Math.Ceiling(video.Height * scale));
            return source;
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            throw new IOException($"O Windows não conseguiu abrir este vídeo. Tente um MP4 em H.264. ({e.Message.Trim()})", e);
        }
    }

    public async Task<BitmapSource> Frame(TimeSpan at) => (await Frames([at]))[0];

    async Task<List<BitmapSource>> Frames(IReadOnlyList<TimeSpan> times)
    {
        var streams = await _composition.GetThumbnailsAsync(times, _width, _height, VideoFramePrecision.NearestFrame);
        var frames = new List<BitmapSource>();
        foreach (var stream in streams)
            using (stream)
            {
                stream.Seek(0); // nos lotes, o Windows entrega o quadro com a leitura já no fim
                var frame = BitmapFrame.Create(stream.AsStreamForRead(), BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
                frames.Add(Crop(frame));
            }
        return frames;
    }

    static BitmapSource Crop(BitmapSource frame)
    {
        const int size = ThemeRenderer.Size;
        int w = Math.Min(size, frame.PixelWidth), h = Math.Min(size, frame.PixelHeight);
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
            dc.DrawImage(new CroppedBitmap(frame, new Int32Rect((frame.PixelWidth - w) / 2, (frame.PixelHeight - h) / 2, w, h)), new Rect(0, 0, size, size));
        var bitmap = new RenderTargetBitmap(size, size, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        bitmap.Freeze();
        return bitmap;
    }

    /// <summary>Extrai o trecho para uma pasta de quadros e devolve o caminho dela.</summary>
    public async Task<string> Extract(string parent, TimeSpan start, TimeSpan length, int fps, IProgress<double> progress)
    {
        int count = Math.Clamp((int)Math.Round(length.TotalSeconds * fps), 1, MaxFrames);
        var last = Duration - TimeSpan.FromMilliseconds(1);
        var times = Enumerable.Range(0, count).Select(i => start + length * ((double)i / count)).Select(t => t < last ? t : last).ToList();

        string folder = Path.Combine(parent, $"{Guid.NewGuid():N}");
        Directory.CreateDirectory(folder);
        try
        {
            int index = 0;
            foreach (var batch in times.Chunk(10)) // em lotes, para mostrar o andamento
            {
                foreach (var frame in await Frames(batch))
                {
                    var encoder = new JpegBitmapEncoder { QualityLevel = 95 };
                    encoder.Frames.Add(BitmapFrame.Create(new FormatConvertedBitmap(frame, PixelFormats.Bgr24, null, 0)));
                    using var file = File.Create(Path.Combine(folder, $"{index++:0000}.jpg"));
                    encoder.Save(file);
                }
                progress.Report((double)index / count);
            }
            File.WriteAllText(Path.Combine(folder, FrameFolder.InfoName),
                JsonSerializer.Serialize(new FrameFolder((int)Math.Round(length.TotalMilliseconds / count))));
            return folder;
        }
        catch { Directory.Delete(folder, true); throw; }
    }
}

/// <summary>Descrição gravada junto dos quadros extraídos.</summary>
sealed record FrameFolder(int DelayMs)
{
    public const string InfoName = "video.json";
}
