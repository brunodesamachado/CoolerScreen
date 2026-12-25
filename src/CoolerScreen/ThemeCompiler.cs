using System.Buffers.Binary;
using System.IO;
using System.Text;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace CoolerScreen;

/// <param name="Frames">Quadros que couberam, de um total de <paramref name="SourceFrames"/>.</param>
sealed record CompiledTheme(byte[] Blob, int Frames, int SourceFrames);

/// <summary>Transforma um tema no arquivo que a tela entende. O formato está em docs/PROTOCOLO.md.</summary>
static class ThemeCompiler
{
    public const int Block = 4096;
    public const int MaxLive = 20;
    const int Record = 64;
    // O programa do fabricante recusa temas acima de 4 MB, porque quebram a tela. Outro projeto relata que os
    // números somem acima de ~2 MB; o fabricante não tem esse limite, então ele é o padrão, mas dá para desligar.
    const int MaxBytes = 3_800_000, MaxBytesLive = 1_900_000;

    /// <summary>Compila fora da janela, que continua respondendo. Usa uma cópia do tema.</summary>
    public static Task<CompiledTheme> CompileAsync(ThemeDoc doc)
    {
        string json = doc.ToJson();
        var done = new TaskCompletionSource<CompiledTheme>(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            try { done.SetResult(Compile(ThemeDoc.FromJson(json))); }
            catch (Exception e) { done.SetException(e); }
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA); // exigência do WPF para desenhar
        thread.Start();
        return done.Task;
    }

    public static CompiledTheme Compile(ThemeDoc doc)
    {
        var live = doc.Elements.Where(e => e.IsLive).ToList();
        if (live.Count > MaxLive)
            throw new InvalidOperationException($"A tela aceita até {MaxLive} itens ao vivo, e este tema tem {live.Count}.");

        // Itens com a mesma fonte, ou anéis do mesmo tamanho, compartilham o desenho. A barra não precisa de nenhum.
        var fonts = new List<byte[]>();
        var fontIndex = new Dictionary<object, int>();
        foreach (var e in live)
        {
            if (AssetKey(e) is not { } key || fontIndex.ContainsKey(key)) continue;
            fontIndex[key] = fonts.Count;
            fonts.Add(e.Kind == ElementKind.Gauge ? ThemeRenderer.GaugeMask(GaugeRadius(e), e.Thickness)
                : GlyphFont.Get(e).Rasterize(e.Kind == ElementKind.Clock ? GlyphFont.ClockChars : GlyphFont.NumberChars));
        }

        int budget = (live.Count > 0 && !doc.FullMemory ? MaxBytesLive : MaxBytes) - Block - 2 - fonts.Sum(f => f.Length);
        var (frames, delay) = EncodeFrames(doc, budget);

        int fontStart = Block + frames.Sum(f => 4 + f.Length);
        fontStart += fontStart % 2; // as fontes começam em posição par
        var offsets = new int[fonts.Count];
        int total = fontStart;
        for (int i = 0; i < fonts.Count; i++) { offsets[i] = total; total += fonts[i].Length; }

        var blob = new byte[total];
        blob[0] = 0x96;
        var bg = blob.AsSpan(Record, Record);
        bg[0] = 0x81;
        U16(bg, 0x07, ThemeRenderer.Size);
        U16(bg, 0x09, ThemeRenderer.Size);
        U32(bg, 0x0E, Block);
        U16(bg, 0x12, frames.Count);
        U16(bg, 0x15, delay);
        bg[0x17] = 1;
        U32(bg, 0x18, total);

        for (int i = 0; i < live.Count; i++)
        {
            var record = blob.AsSpan((2 + i) * Record, Record);
            int offset = AssetKey(live[i]) is { } key ? offsets[fontIndex[key]] : 0;
            if (live[i].IsMeter) WriteMeter(record, i + 1, live[i], offset); else WriteWidget(record, i + 1, live[i], offset);
        }

        int at = Block;
        foreach (var frame in frames)
        {
            U32(blob, at, frame.Length);
            frame.CopyTo(blob, at + 4);
            at += 4 + frame.Length;
        }
        for (int i = 0; i < fonts.Count; i++) fonts[i].CopyTo(blob, offsets[i]);
        return new CompiledTheme(blob, frames.Count, ThemeRenderer.FrameCount(doc));
    }

    static object? AssetKey(Element e) => e.Kind switch
    {
        ElementKind.Bar => null,
        ElementKind.Gauge => (GaugeRadius(e), e.Thickness),
        _ => (e.Font, e.Bold, e.FontSize, e.Kind),
    };

    /// <summary>O anel tem diâmetro ímpar, 2 * raio - 1, porque a tela espelha um quarto dele.</summary>
    static int GaugeRadius(Element e) => ((int)e.Width + 1) / 2;

    static void WriteMeter(Span<byte> r, int id, Element e, int maskOffset)
    {
        int x = (int)Math.Max(0, e.X), y = (int)Math.Max(0, e.Y);
        int fill = Rgb565(e.Color), back = Rgb565(e.BackColor);
        r[1] = (byte)id;
        r[2] = (byte)e.Channel;
        if (e.Kind == ElementKind.Gauge)
        {
            int radius = GaugeRadius(e), last = ThemeRenderer.Size - (2 * radius - 1);
            r[0] = 0x95;
            U16(r, 3, Math.Min(x, last));
            U16(r, 5, Math.Min(y, last));
            U16(r, 7, radius);
            U16(r, 9, radius);
            U32(r, 11, maskOffset);
            U16(r, 15, back);
            U16(r, 17, fill);
        }
        else
        {
            r[0] = 0x8B;
            U16(r, 3, x);
            U16(r, 5, y);
            U16(r, 7, (int)Math.Min(e.Width, ThemeRenderer.Size - x));
            U16(r, 9, (int)Math.Min(e.Height, ThemeRenderer.Size - y));
            r[11] = 1; // cores lisas; 0 usaria duas imagens
            U16(r, 12, back);
            U16(r, 14, fill);
            U16(r, 16, back); // moldura
        }
    }

    static int Rgb565(string color)
    {
        Color c = ThemeRenderer.ParseColor(color);
        return (c.R >> 3 << 11) | (c.G >> 2 << 5) | (c.B >> 3);
    }

    static void WriteWidget(Span<byte> r, int id, Element e, int fontOffset)
    {
        var font = GlyphFont.Get(e);
        // A posição é sem sinal; o que sai pela esquerda ou pelo topo é encostado na borda.
        int x = (int)Math.Max(0, e.X), y = (int)Math.Max(0, e.Y);
        r[1] = (byte)id;
        U16(r, 3, x);
        U16(r, 5, y);
        U16(r, 7, (int)Math.Min(e.Width, ThemeRenderer.Size - x));
        U16(r, 9, Math.Min(font.Height, ThemeRenderer.Size - y));
        r[11] = (byte)e.Align;
        Color c = ThemeRenderer.ParseColor(e.Color);
        if (e.Kind == ElementKind.Value)
        {
            r[0] = 0x92;
            r[2] = (byte)e.Channel;
            U16(r, 12, Rgb565(e.Color));
            r[15] = 0xFF;
            U32(r, 16, fontOffset);
            U16(r, 20, font.Height);
            for (int i = 0; i < GlyphFont.NumberChars.Length; i++) U16(r, 22 + 2 * i, font.CellWidth(GlyphFont.NumberChars[i]));
        }
        else
        {
            r[0] = 0x8E;
            r[2] = 0x15; // valor visto no tema original
            (r[12], r[13], r[14]) = (c.R, c.G, c.B);
            U32(r, 15, fontOffset);
            U16(r, 19, font.Height);
            U16(r, 21, font.CellWidth('0'));
            for (int i = 10; i < GlyphFont.ClockChars.Length; i++) U16(r, 23 + 2 * (i - 10), font.CellWidth(GlyphFont.ClockChars[i]));
            Encoding.ASCII.GetBytes(e.Text, r[45..]);
        }
    }

    /// <summary>
    /// Acha a melhor combinação que cabe. Primeiro cede na qualidade, depois tira quadros espalhados,
    /// mantendo a duração. A conta é feita com alguns quadros de amostra, que é bem mais rápido.
    /// </summary>
    static (List<byte[]> Frames, int Delay) EncodeFrames(ThemeDoc doc, int budget)
    {
        int count = ThemeRenderer.FrameCount(doc), delay = ThemeRenderer.FrameDelay(doc);
        var samples = Enumerable.Range(0, Math.Min(6, count)).Select(i => ThemeRenderer.Render(doc, i * count / Math.Min(6, count))).ToList();
        int[] qualities = [92, 85, 78, 70, 62];
        double[] average = [.. qualities.Select(q => samples.Average(f => 4 + Jpeg(f, q).Length))];

        for (int kept = count; ; kept = kept * 4 / 5)
        {
            for (int q = 0; q < qualities.Length; q++)
            {
                if (average[q] * kept > budget * 0.98) continue;
                var frames = new List<byte[]>();
                long size = 0;
                for (int i = 0; i < kept && size <= budget; i++)
                {
                    frames.Add(Jpeg(ThemeRenderer.Render(doc, (int)((long)i * count / kept)), qualities[q]));
                    size += 4 + frames[^1].Length;
                }
                if (size <= budget) return (frames, (int)Math.Min((long)delay * count / kept, ushort.MaxValue));
            }
            if (kept <= 1) throw new InvalidOperationException("O fundo é pesado demais para a tela. Use uma imagem mais simples.");
        }
    }

    public static byte[] Jpeg(BitmapSource image, int quality)
    {
        var encoder = new JpegBitmapEncoder { QualityLevel = quality };
        encoder.Frames.Add(BitmapFrame.Create(new FormatConvertedBitmap(image, PixelFormats.Bgr24, null, 0)));
        using var stream = new MemoryStream();
        encoder.Save(stream);
        return stream.ToArray();
    }

    /// <summary>Primeiro quadro de um tema já compilado, para a prévia do original.</summary>
    public static BitmapSource FirstFrame(byte[] blob)
    {
        int at = (int)BinaryPrimitives.ReadUInt32BigEndian(blob.AsSpan(Record + 0x0E));
        int length = (int)BinaryPrimitives.ReadUInt32BigEndian(blob.AsSpan(at));
        var frame = BitmapFrame.Create(new MemoryStream(blob, at + 4, length), BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
        frame.Freeze();
        return frame;
    }

    static void U16(Span<byte> s, int at, int value) => BinaryPrimitives.WriteUInt16BigEndian(s[at..], (ushort)value);
    static void U32(Span<byte> s, int at, int value) => BinaryPrimitives.WriteUInt32BigEndian(s[at..], (uint)value);
}

/// <summary>Divide o tema em pacotes: 64 bytes de cabeçalho e 4096 de dados.</summary>
static class ThemeUpload
{
    /// <summary>A tela confirma a cada tantos blocos, e depois do último pacote.</summary>
    public const int AckEvery = 256;
    public const byte Ack = 0x43, Nak = 0x15;

    public static int BlockCount(byte[] blob) => (blob.Length + ThemeCompiler.Block - 1) / ThemeCompiler.Block;

    public static byte[] Data(byte[] blob, ushort crc, int index)
    {
        var packet = new byte[64 + ThemeCompiler.Block];
        Header(packet, "theme", blob.Length, crc);
        BinaryPrimitives.WriteUInt16BigEndian(packet.AsSpan(6), (ushort)index);
        int at = index * ThemeCompiler.Block;
        blob.AsSpan(at, Math.Min(ThemeCompiler.Block, blob.Length - at)).CopyTo(packet.AsSpan(64));
        return packet;
    }

    public static byte[] End(byte[] blob, ushort crc)
    {
        var packet = new byte[64];
        Header(packet, "end", blob.Length, crc);
        return packet;
    }

    static void Header(byte[] packet, string name, int length, ushort crc)
    {
        Encoding.ASCII.GetBytes(name, packet);
        BinaryPrimitives.WriteUInt32BigEndian(packet.AsSpan(8), (uint)length);
        BinaryPrimitives.WriteUInt16BigEndian(packet.AsSpan(12), crc);
    }
}
