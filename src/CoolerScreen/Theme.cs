using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace CoolerScreen;

/// <summary>Um valor que a tela sabe mostrar ao vivo.</summary>
sealed record SensorInfo(int Channel, string Name, string Unit, int Sample, int Digits)
{
    public override string ToString() => Name;
    /// <summary>Vai de 0 a 100, então serve para anel e barra.</summary>
    public bool IsScale => Unit is "%" or "°C";
}

static class SensorCatalog
{
    public static readonly SensorInfo[] All =
    [
        new(1, "Temperatura da CPU", "°C", 58, 3), new(3, "Uso da CPU", "%", 24, 3),
        new(2, "Clock da CPU", "MHz", 4042, 4), new(4, "Fan da CPU", "RPM", 1850, 4),
        new(5, "Temperatura da GPU", "°C", 61, 3), new(7, "Uso da GPU", "%", 37, 3),
        new(6, "Clock da GPU", "MHz", 2430, 4), new(9, "Memória da GPU", "%", 42, 3),
        new(12, "Uso da RAM", "%", 52, 3), new(10, "RAM usada", "MB", 16898, 5), new(11, "RAM livre", "MB", 15686, 5),
        new(17, "Uso do disco", "%", 80, 3), new(16, "Disco livre", "GB", 91, 4),
        new(18, "Upload", "KB/s", 42, 5), new(19, "Download", "KB/s", 380, 5),
    ];

    public static SensorInfo Get(int channel) => All.FirstOrDefault(s => s.Channel == channel) ?? All[0];
}

abstract class Observable : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    protected void Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return;
        field = value;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }
}

[JsonConverter(typeof(JsonStringEnumConverter<ElementKind>))]
enum ElementKind { Value, Clock, Text, Image, Ring, Box, Gauge, Bar }

[JsonConverter(typeof(JsonStringEnumConverter<BackgroundStyle>))]
enum BackgroundStyle { Solid, Linear, Radial }

/// <summary>Item do tema. Value, Clock, Gauge e Bar são desenhados ao vivo pela tela; o resto vai pintado no fundo.</summary>
sealed class Element : Observable
{
    double _x, _y, _width = 120, _height = 60, _fontSize = 40, _thickness = 8;
    string _text = "", _font = "Segoe UI", _color = "#FFFFFF", _backColor = "#1D2A3A", _unit = "";
    bool _bold = true;
    int _channel = 1, _align = 1;

    public ElementKind Kind { get; init; }
    public double X { get => _x; set => Set(ref _x, Math.Round(Math.Clamp(value, -400, 480))); }
    public double Y { get => _y; set => Set(ref _y, Math.Round(Math.Clamp(value, -400, 480))); }
    /// <summary>Largura da caixa. Em Text é calculada a partir do texto.</summary>
    public double Width { get => _width; set => Set(ref _width, Math.Round(Math.Clamp(value, 4, 480))); }
    /// <summary>Altura da caixa. Em Gauge é igual à largura; nos itens com letras vem da fonte.</summary>
    public double Height { get => Kind == ElementKind.Gauge ? _width : _height; set => Set(ref _height, Math.Round(Math.Clamp(value, 4, 480))); }
    public double FontSize { get => _fontSize; set => Set(ref _fontSize, Math.Round(Math.Clamp(value, 8, 200))); }
    public double Thickness { get => _thickness; set => Set(ref _thickness, Math.Round(Math.Clamp(value, 1, 120))); }
    /// <summary>Texto, formato do relógio ou caminho da imagem, conforme o tipo.</summary>
    public string Text { get => _text; set => Set(ref _text, value); }
    public string Font { get => _font; set => Set(ref _font, value); }
    public string Color { get => _color; set => Set(ref _color, value); }
    /// <summary>Parte vazia de Gauge e Bar.</summary>
    public string BackColor { get => _backColor; set => Set(ref _backColor, value); }
    public string Unit { get => _unit; set => Set(ref _unit, value); }
    public bool Bold { get => _bold; set => Set(ref _bold, value); }
    public int Channel { get => _channel; set => Set(ref _channel, value); }
    /// <summary>0 esquerda, 1 centro, 2 direita, como no formato da tela.</summary>
    public int Align { get => _align; set => Set(ref _align, value); }

    /// <summary>Anel ou barra que enche conforme o sensor.</summary>
    [JsonIgnore] public bool IsMeter => Kind is ElementKind.Gauge or ElementKind.Bar;
    /// <summary>Número ou relógio, com letras desenhadas pela tela.</summary>
    [JsonIgnore] public bool IsLiveText => Kind is ElementKind.Value or ElementKind.Clock;
    [JsonIgnore] public bool IsLive => IsLiveText || IsMeter;
    [JsonIgnore] public bool HasFont => IsLiveText || Kind == ElementKind.Text;

    [JsonIgnore]
    public string Title => Kind switch
    {
        ElementKind.Value => SensorCatalog.Get(Channel).Name,
        ElementKind.Clock => Text.Contains('4') ? "Relógio" : "Data",
        ElementKind.Text => $"Texto “{Text}”",
        ElementKind.Image => "Imagem",
        ElementKind.Ring => "Anel",
        ElementKind.Gauge => $"Anel ao vivo: {SensorCatalog.Get(Channel).Name}",
        ElementKind.Bar => $"Barra ao vivo: {SensorCatalog.Get(Channel).Name}",
        _ => "Retângulo",
    };

    public Element Clone() => JsonSerializer.Deserialize<Element>(JsonSerializer.Serialize(this))!;
}

sealed class ThemeDoc : Observable
{
    string _name = "Novo tema", _color1 = "#0B1020", _color2 = "#000000", _image = "";
    BackgroundStyle _style = BackgroundStyle.Radial;
    bool _fullMemory;
    double _dim;

    public string Name { get => _name; set => Set(ref _name, value); }
    public string Color1 { get => _color1; set => Set(ref _color1, value); }
    public string Color2 { get => _color2; set => Set(ref _color2, value); }
    public BackgroundStyle Style { get => _style; set => Set(ref _style, value); }
    /// <summary>Imagem ou GIF de fundo; vazio usa só as cores.</summary>
    public string Image { get => _image; set => Set(ref _image, value); }
    /// <summary>Quanto escurecer a imagem, de 0 a 100, para os números aparecerem.</summary>
    public double Dim { get => _dim; set => Set(ref _dim, Math.Round(Math.Clamp(value, 0, 100))); }
    /// <summary>Deixa um tema com números ao vivo passar de 1,9 MB, como fazem os temas do fabricante.</summary>
    public bool FullMemory { get => _fullMemory; set => Set(ref _fullMemory, value); }
    public ObservableCollection<Element> Elements { get; init; } = [];

    /// <summary>Arquivo de onde veio; nulo se nunca foi salvo.</summary>
    [JsonIgnore] public string? File { get; set; }

    /// <summary>Qualquer mudança no tema ou em um item.</summary>
    public event Action? Changed;

    public ThemeDoc() => PropertyChanged += (_, _) => Changed?.Invoke();

    /// <summary>Liga os avisos de mudança dos itens. Chamar uma vez depois de criar ou carregar.</summary>
    public ThemeDoc Track()
    {
        foreach (var element in Elements) element.PropertyChanged += OnElement;
        Elements.CollectionChanged += (_, e) =>
        {
            if (e.Action == NotifyCollectionChangedAction.Move) { Changed?.Invoke(); return; }
            foreach (Element old in e.OldItems ?? Array.Empty<Element>()) old.PropertyChanged -= OnElement;
            foreach (Element added in e.NewItems ?? Array.Empty<Element>()) added.PropertyChanged += OnElement;
            Changed?.Invoke();
        };
        return this;
    }

    void OnElement(object? sender, PropertyChangedEventArgs e) => Changed?.Invoke();

    public override string ToString() => Name;

    static readonly JsonSerializerOptions Json = new() { WriteIndented = true };
    public string ToJson() => JsonSerializer.Serialize(this, Json);
    public static ThemeDoc FromJson(string json) =>
        (JsonSerializer.Deserialize<ThemeDoc>(json) ?? throw new JsonException("tema vazio")).Track();
}

/// <summary>Temas salvos, em Documentos\CoolerScreen\temas.</summary>
static class ThemeStore
{
    public static readonly string Folder = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "CoolerScreen", "temas");
    public static readonly string Images = Path.Combine(Folder, "imagens");

    public static List<ThemeDoc> LoadAll()
    {
        Directory.CreateDirectory(Folder);
        var files = Directory.GetFiles(Folder, "*.json");
        if (files.Length == 0)
        {
            foreach (var preset in Presets.All()) Save(preset);
            files = Directory.GetFiles(Folder, "*.json");
        }
        var themes = new List<ThemeDoc>();
        foreach (string file in files.Order())
        {
            try { themes.Add(Load(file)); }
            catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException) { /* ignora arquivo estragado */ }
        }
        return themes;
    }

    public static ThemeDoc Load(string file)
    {
        var doc = ThemeDoc.FromJson(System.IO.File.ReadAllText(file));
        doc.File = file;
        return doc;
    }

    public static void Save(ThemeDoc doc)
    {
        Directory.CreateDirectory(Folder);
        doc.File ??= NewFile(doc.Name);
        string temp = doc.File + ".tmp";
        System.IO.File.WriteAllText(temp, doc.ToJson());
        System.IO.File.Move(temp, doc.File, true);
    }

    /// <summary>Manda para a Lixeira, para dar para desfazer.</summary>
    public static void Delete(ThemeDoc doc)
    {
        if (doc.File is not null)
            Microsoft.VisualBasic.FileIO.FileSystem.DeleteFile(doc.File,
                Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs, Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin);
    }

    /// <summary>Cria um tema de fábrica e devolve o arquivo dele.</summary>
    public static string Create(ThemeDoc preset)
    {
        Save(preset);
        return preset.File!;
    }

    /// <summary>Copia a imagem para a pasta do app, para o tema não quebrar se o original sumir.</summary>
    public static string ImportImage(string source)
    {
        Directory.CreateDirectory(Images);
        string target = Path.Combine(Images, $"{Guid.NewGuid():N}{Path.GetExtension(source).ToLowerInvariant()}");
        System.IO.File.Copy(source, target);
        return target;
    }

    static string NewFile(string name)
    {
        string safe = string.Concat(name.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c)).Trim(' ', '.');
        if (safe.Length == 0) safe = "tema";
        string file = Path.Combine(Folder, safe + ".json");
        for (int i = 2; System.IO.File.Exists(file); i++) file = Path.Combine(Folder, $"{safe} {i}.json");
        return file;
    }
}

static class Presets
{
    static Element Value(int channel, double x, double y, double width, double size, string color, int align = 2) => new()
    {
        Kind = ElementKind.Value, Channel = channel, X = x, Y = y, Width = width, FontSize = size,
        Color = color, Align = align, Unit = SensorCatalog.Get(channel).Unit,
    };

    static Element Label(string text, double x, double y, double size, string color) =>
        new() { Kind = ElementKind.Text, Text = text, X = x, Y = y, FontSize = size, Color = color };

    static Element Ring(double inset, double thickness, string color) => new()
    {
        Kind = ElementKind.Ring, X = inset, Y = inset, Width = 480 - 2 * inset, Height = 480 - 2 * inset,
        Thickness = thickness, Color = color,
    };

    static Element Clock(string format, double x, double y, double width, double size, string color) =>
        new() { Kind = ElementKind.Clock, Text = format, X = x, Y = y, Width = width, FontSize = size, Color = color };

    static Element Box(double x, double y, double width, double height, string color) =>
        new() { Kind = ElementKind.Box, X = x, Y = y, Width = width, Height = height, Color = color };

    static Element Gauge(int channel, double inset, double thickness, string color, string back) => new()
    {
        Kind = ElementKind.Gauge, Channel = channel, X = inset, Y = inset, Width = 480 - 2 * inset, Thickness = thickness, Color = color, BackColor = back,
    };

    static Element Bar(int channel, double x, double y, double width, double height, string color, string back) => new()
    {
        Kind = ElementKind.Bar, Channel = channel, X = x, Y = y, Width = width, Height = height, Color = color, BackColor = back,
    };

    public static ThemeDoc Alert() => new ThemeDoc
    {
        Name = "Alerta", Color1 = "#5A0A12", Color2 = "#140205",
        Elements =
        {
            Ring(8, 18, "#FF4D4D"), Label("TEMPERATURA ALTA", 118, 100, 26, "#FFD0D0"),
            Label("CPU", 96, 160, 30, "#FFFFFF"), Value(1, 48, 200, 120, 72, "#FFFFFF"),
            Label("GPU", 316, 160, 30, "#FFFFFF"), Value(5, 264, 200, 120, 72, "#FFFFFF"),
            Label("FAN", 140, 340, 26, "#FFD0D0"), Value(4, 200, 336, 90, 32, "#FFFFFF"),
        },
    }.Track();

    public static ThemeDoc Game() => new ThemeDoc
    {
        Name = "Jogo", Color1 = "#0A2416", Color2 = "#020604",
        Elements =
        {
            Ring(10, 8, "#2EE6A8"), Label("GPU", 212, 70, 28, "#2EE6A8"), Value(7, 120, 100, 170, 100, "#FFFFFF"),
            Value(5, 186, 228, 70, 40, "#FFFFFF"), Box(120, 292, 240, 2, "#1D4A36"),
            Label("CPU", 100, 312, 28, "#2EE6A8"), Value(3, 164, 308, 70, 36, "#FFFFFF"), Value(1, 270, 308, 70, 36, "#FFFFFF"),
            Clock("4:5", 190, 378, 100, 32, "#9FD8C0"),
        },
    }.Track();

    public static ThemeDoc[] All() =>
    [
        new ThemeDoc
        {
            Name = "Dupla", Color1 = "#10182B", Color2 = "#04060B",
            Elements =
            {
                Ring(10, 6, "#19C8FF"), Box(239, 130, 2, 220, "#2A3547"),
                Label("CPU", 98, 128, 30, "#19C8FF"), Value(1, 48, 170, 120, 72, "#FFFFFF"), Value(3, 66, 280, 80, 40, "#9FB0C6"),
                Label("GPU", 316, 128, 30, "#FF5C8A"), Value(5, 264, 170, 120, 72, "#FFFFFF"), Value(7, 284, 280, 80, 40, "#9FB0C6"),
                Clock("4:5", 180, 374, 120, 34, "#FFFFFF"),
            },
        }.Track(),
        new ThemeDoc
        {
            Name = "Foco CPU", Color1 = "#1B0F2E", Color2 = "#050308",
            Elements =
            {
                Ring(14, 14, "#8A5CFF"), Ring(40, 2, "#3A2A66"),
                Label("CPU", 212, 96, 28, "#B9A3FF"), Value(1, 86, 132, 230, 130, "#FFFFFF"),
                Value(3, 104, 312, 80, 40, "#FFFFFF"), Value(2, 236, 312, 104, 40, "#FFFFFF"),
                Clock("4:5", 190, 384, 100, 30, "#B9A3FF"),
            },
        }.Track(),
        new ThemeDoc
        {
            Name = "Painel completo", Style = BackgroundStyle.Linear, Color1 = "#0C1A1C", Color2 = "#030607",
            Elements =
            {
                Ring(8, 3, "#2EE6A8"), Clock("4:5:6", 130, 58, 220, 46, "#FFFFFF"),
                Box(80, 126, 320, 2, "#1D3A36"),
                Label("CPU", 70, 148, 32, "#2EE6A8"), Value(3, 150, 146, 70, 36, "#FFFFFF"), Value(1, 290, 146, 70, 36, "#FFFFFF"),
                Label("GPU", 70, 212, 32, "#2EE6A8"), Value(7, 150, 210, 70, 36, "#FFFFFF"), Value(5, 290, 210, 70, 36, "#FFFFFF"),
                Label("RAM", 70, 276, 32, "#2EE6A8"), Value(12, 150, 274, 70, 36, "#FFFFFF"), Value(10, 270, 274, 110, 36, "#FFFFFF"),
                Box(80, 340, 320, 2, "#1D3A36"), Label("FAN", 140, 364, 26, "#2EE6A8"), Value(4, 200, 360, 90, 32, "#FFFFFF"),
            },
        }.Track(),
        new ThemeDoc
        {
            Name = "Medidores", Color1 = "#0E1726", Color2 = "#04060B",
            Elements =
            {
                Gauge(3, 10, 20, "#19C8FF", "#12303D"), Gauge(7, 40, 20, "#FF5C8A", "#3A1826"),
                Label("CPU", 118, 128, 28, "#19C8FF"), Value(1, 88, 162, 96, 60, "#FFFFFF"),
                Label("GPU", 296, 128, 28, "#FF5C8A"), Value(5, 264, 162, 96, 60, "#FFFFFF"),
                Label("RAM", 130, 268, 24, "#2EE6A8"), Value(12, 276, 266, 60, 28, "#FFFFFF"), Bar(12, 130, 306, 220, 16, "#2EE6A8", "#12352B"),
                Clock("4:5", 180, 344, 120, 34, "#FFFFFF"),
            },
        }.Track(),
        new ThemeDoc
        {
            Name = "Relógio", Color1 = "#201208", Color2 = "#060302",
            Elements =
            {
                Ring(20, 4, "#FF9F43"), Clock("4:5", 60, 150, 360, 124, "#FFFFFF"), Clock("3/2/1", 140, 296, 200, 34, "#FFC48A"),
                Label("CPU", 134, 366, 24, "#FF9F43"), Value(1, 184, 360, 60, 32, "#FFFFFF"),
            },
        }.Track(),
    ];
}
