using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;

namespace CoolerScreen;

/// <summary>Atalhos para montar as telas em código com os estilos do app.</summary>
static class Ui
{
    public static Brush Brush(string key) => (Brush)Application.Current.FindResource(key);
    public static Style Style(string key) => (Style)Application.Current.FindResource(key);
    public static TextBlock Text(string text, string style = "H2", double bottom = 0) =>
        new() { Text = text, Style = Style(style), Margin = new Thickness(0, 0, 0, bottom) };

    public static Button Button(string text, Action click, string? style = null, string? tip = null)
    {
        var button = new Button { Content = text, ToolTip = tip };
        if (style is not null) button.Style = Style(style);
        button.Click += (_, _) => click();
        return button;
    }

    public static Border Card(UIElement child, double padding = 18) => new()
    {
        Background = Brush("Card"), BorderBrush = Brush("Line"), BorderThickness = new Thickness(1),
        CornerRadius = new CornerRadius(10), Padding = new Thickness(padding), Child = child,
    };

    public static StackPanel Row(params UIElement[] children)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var child in children) row.Children.Add(child);
        return row;
    }

    public static StackPanel Stack(params UIElement[] children)
    {
        var stack = new StackPanel();
        foreach (var child in children) stack.Children.Add(child);
        return stack;
    }

    /// <summary>Recorta em círculo, como a tela.</summary>
    public static FrameworkElement Round(ImageSource source, double size) => new Ellipse
    {
        Width = size, Height = size, Stroke = Brush("Line"), StrokeThickness = 2, Fill = new ImageBrush(source),
    };
}

/// <summary>Medidor em arco do painel.</summary>
sealed class Gauge : FrameworkElement
{
    double? _value;
    public string Unit { get; init; } = "%";
    public string Caption { get; init; } = "";
    public double Maximum { get; init; } = 100;
    public double? Value { get => _value; set { _value = value; InvalidateVisual(); } }

    public Gauge() { Width = 132; Height = 132; }

    protected override void OnRender(DrawingContext dc)
    {
        const double start = 135, sweep = 270, radius = 56;
        Arc(dc, start, sweep, radius, Ui.Brush("Line"));
        double part = Math.Clamp((_value ?? 0) / Maximum, 0, 1);
        if (part > 0.005) Arc(dc, start, sweep * part, radius, Ui.Brush(part > 0.85 ? "Bad" : "Accent"));
        Center(dc, _value is { } v ? v.ToString("0") : "--", 32, FontWeights.SemiBold, "Fg", 38);
        Center(dc, Unit, 12, FontWeights.Normal, "Muted", 78);
        Center(dc, Caption, 11, FontWeights.Normal, "Muted", 108);
    }

    void Center(DrawingContext dc, string text, double size, FontWeight weight, string brush, double y)
    {
        var formatted = new FormattedText(text, System.Globalization.CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
            new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, weight, FontStretches.Normal), size, Ui.Brush(brush),
            VisualTreeHelper.GetDpi(this).PixelsPerDip);
        dc.DrawText(formatted, new Point((ActualWidth - formatted.Width) / 2, y));
    }

    void Arc(DrawingContext dc, double start, double sweep, double radius, Brush brush)
    {
        Point At(double degrees) => new(ActualWidth / 2 + radius * Math.Cos(degrees * Math.PI / 180),
            ActualHeight / 2 + radius * Math.Sin(degrees * Math.PI / 180));
        var geometry = new StreamGeometry();
        using (var g = geometry.Open())
        {
            g.BeginFigure(At(start), false, false);
            g.ArcTo(At(start + sweep), new Size(radius, radius), 0, sweep > 180, SweepDirection.Clockwise, true, false);
        }
        dc.DrawGeometry(null, new Pen(brush, 8) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }, geometry);
    }
}

sealed class DashboardView : UserControl
{
    readonly MainWindow _window;
    readonly Gauge _cpuLoad = new() { Caption = "Uso" }, _cpuTemp = new() { Unit = "°C", Caption = "Temperatura" };
    readonly Gauge _gpuLoad = new() { Caption = "Uso" }, _gpuTemp = new() { Unit = "°C", Caption = "Temperatura", Maximum = 110 };
    readonly Gauge _ram = new() { Caption = "Uso" }, _disk = new() { Caption = "Uso" };
    readonly TextBlock _cpuInfo = Ui.Text("", "Hint"), _gpuInfo = Ui.Text("", "Hint"), _ramInfo = Ui.Text("", "Hint"),
        _diskInfo = Ui.Text("", "Hint"), _netInfo = Ui.Text("", "H2"), _themeName = Ui.Text("", "H2", 14);
    readonly ThemeSurface _surface = new() { Width = 300, Height = 300 };
    readonly ContentControl _preview = new() { Focusable = false };

    public DashboardView(MainWindow window)
    {
        _window = window;
        var cards = new WrapPanel
        {
            Children =
            {
                Device("Processador", _cpuInfo, _cpuLoad, _cpuTemp), Device("Placa de vídeo", _gpuInfo, _gpuLoad, _gpuTemp),
                Device("Memória RAM", _ramInfo, _ram), Device("Disco do Windows", _diskInfo, _disk),
            },
        };
        var network = Ui.Card(Ui.Stack(Ui.Text("Rede", "H2", 8), _netInfo));
        network.Margin = new Thickness(0, 0, 14, 14);
        network.HorizontalAlignment = HorizontalAlignment.Left;
        var left = Ui.Stack(Ui.Text("Painel", "H1", 18), cards, network);

        _preview.Margin = new Thickness(0, 6, 0, 14);
        var edit = Ui.Button("Trocar tema", () => _window.ShowPage(1), "Primary");
        edit.HorizontalAlignment = HorizontalAlignment.Center;
        _themeName.HorizontalAlignment = HorizontalAlignment.Center;
        var screen = Ui.Card(Ui.Stack(Ui.Text("Na tela agora", "H2", 8), _preview, _themeName, edit));
        screen.VerticalAlignment = VerticalAlignment.Top;
        screen.Margin = new Thickness(0, 48, 0, 0);

        var grid = new Grid { Margin = new Thickness(28, 24, 28, 0) };
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetColumn(screen, 1);
        grid.Children.Add(left);
        grid.Children.Add(screen);
        Content = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = grid, Focusable = false };
    }

    static Border Device(string title, TextBlock info, params Gauge[] gauges)
    {
        foreach (var gauge in gauges) gauge.Margin = new Thickness(0, 0, 14, 0);
        var card = Ui.Card(Ui.Stack(Ui.Text(title, "H2", 12), Ui.Row(gauges), info));
        card.Margin = new Thickness(0, 0, 14, 14);
        return card;
    }

    /// <summary>Atualiza a prévia do tema que está na tela.</summary>
    public void Reload()
    {
        string active = _window.Settings.OnScreen;
        if (active != Settings.Original && File.Exists(active))
        {
            try
            {
                _surface.Doc = ThemeStore.Load(active);
                _themeName.Text = _surface.Doc.Name;
                _preview.Content = _surface;
                return;
            }
            catch (Exception e) when (e is IOException or System.Text.Json.JsonException) { }
        }
        _themeName.Text = "Tema original";
        _preview.Content = File.Exists(MainWindow.OriginalFile)
            ? Ui.Round(ThemeCompiler.FirstFrame(File.ReadAllBytes(MainWindow.OriginalFile)), 300) : null;
    }

    public void Update(Reading r)
    {
        _cpuLoad.Value = r.CpuLoad; _cpuTemp.Value = r.CpuTemp;
        _gpuLoad.Value = r.GpuLoad; _gpuTemp.Value = r.GpuTemp;
        _ram.Value = r.RamLoad; _disk.Value = r.DiskLoad;
        _cpuInfo.Text = $"{r.CpuClock:0} MHz   Fan {r.CpuFan:0} RPM";
        _gpuInfo.Text = $"{r.GpuClock:0} MHz   Memória {r.GpuMemLoad:0}%";
        _ramInfo.Text = $"{r.RamUsedMb / 1024.0:0.0} GB em uso";
        _diskInfo.Text = $"{r.DiskFreeGb} GB livres";
        _netInfo.Text = $"↓ {r.DownloadKb:0} KB/s     ↑ {r.UploadKb:0} KB/s";
        _surface.Values = r.ToChannels();
    }
}

sealed class LibraryView : UserControl
{
    readonly MainWindow _window;
    readonly WrapPanel _cards = new();

    public LibraryView(MainWindow window)
    {
        _window = window;
        var add = Ui.Button("Novo tema", async () => await _window.Edit(new ThemeDoc().Track()), "Primary");
        add.HorizontalAlignment = HorizontalAlignment.Right;
        var header = new Grid { Margin = new Thickness(0, 0, 14, 18), Children = { Ui.Text("Temas", "H1"), add } };
        Content = new ScrollViewer
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false,
            Content = new StackPanel { Margin = new Thickness(28, 24, 14, 14), Children = { header, _cards } },
        };
    }

    public void Reload()
    {
        _cards.Children.Clear();
        foreach (var doc in ThemeStore.LoadAll())
        {
            var edit = Ui.Button("Editar", async () => await _window.Edit(doc));
            var copy = Ui.Button("\uE8C8", () =>
            {
                var clone = ThemeDoc.FromJson(doc.ToJson());
                clone.Name += " (cópia)";
                ThemeStore.Save(clone);
                Reload();
            }, "Flat", "Duplicar");
            var delete = Ui.Button("\uE74D", async () =>
            {
                if (!await _window.Confirm($"Excluir “{doc.Name}”?", "O arquivo do tema vai para a Lixeira.", "Excluir")) return;
                ThemeStore.Delete(doc);
                Reload();
            }, "Flat", "Excluir");
            Add(doc.Name, ThemeRenderer.Render(doc, 0, true), doc.File!, async () => await _window.SendTheme(doc), edit, copy, delete);
        }
        if (File.Exists(MainWindow.OriginalFile))
            Add("Tema original", ThemeCompiler.FirstFrame(File.ReadAllBytes(MainWindow.OriginalFile)), Settings.Original,
                async () => await _window.SendOriginal());
    }

    void Add(string name, BitmapSource image, string id, Action send, params Button[] extra)
    {
        bool active = string.Equals(_window.Settings.OnScreen, id, StringComparison.OrdinalIgnoreCase);
        var title = Ui.Text(name, "H2");
        title.TextTrimming = TextTrimming.CharacterEllipsis;
        title.Margin = new Thickness(0, 14, 0, 2);
        var state = Ui.Text(active ? "Na tela agora" : " ", "Hint", 10);
        if (active) state.Foreground = Ui.Brush("Good");
        var sendButton = Ui.Button("Enviar", send);
        sendButton.Margin = new Thickness(0, 0, 6, 0);
        var row = Ui.Row(sendButton);
        foreach (var button in extra) row.Children.Add(button);
        var card = Ui.Card(Ui.Stack(Ui.Round(image, 200), title, state, row));
        card.Width = 250;
        card.Margin = new Thickness(0, 0, 14, 14);
        if (active) card.BorderBrush = Ui.Brush("Accent");
        _cards.Children.Add(card);
    }
}

sealed class SettingsView : UserControl
{
    readonly MainWindow _window;
    readonly CheckBox _autostart = new() { Content = "Iniciar com o Windows, direto na bandeja" };
    readonly ComboBox _gameTheme = ThemeCombo(), _alertTheme = ThemeCombo();
    readonly TextBox _gamePrograms = new();
    bool _loading;

    static ComboBox ThemeCombo() => new() { DisplayMemberPath = nameof(ThemeDoc.Name) };

    static TextBlock Label(string text)
    {
        var label = Ui.Text(text, "Hint", 5);
        label.Margin = new Thickness(0, 14, 0, 5);
        return label;
    }

    static StackPanel Spaced(StackPanel panel) { panel.Margin = new Thickness(0, 16, 0, 0); return panel; }

    CheckBox Toggle(string text, bool value, Action<bool> apply)
    {
        var box = new CheckBox { Content = text, IsChecked = value };
        box.Click += (_, _) => { apply(box.IsChecked == true); _window.Settings.Save(); };
        return box;
    }

    void FillThemes()
    {
        _loading = true;
        var themes = ThemeStore.LoadAll();
        foreach (var (combo, file) in new[] { (_gameTheme, _window.Settings.GameTheme), (_alertTheme, _window.Settings.AlertTheme) })
        {
            combo.ItemsSource = themes;
            combo.SelectedItem = themes.FirstOrDefault(t => string.Equals(t.File, file, StringComparison.OrdinalIgnoreCase));
        }
        _loading = false;
    }

    public SettingsView(MainWindow window)
    {
        _window = window;
        var settings = window.Settings;
        _autostart.Checked += (_, _) => SetAutostart(true);
        _autostart.Unchecked += (_, _) => SetAutostart(false);

        var brightness = SliderRow("Brilho da tela", 0, 100, settings.Brightness, v => $"{v}%", v => settings.Brightness = v);
        var off = SliderRow("Apagar a tela quando o PC parar", 1, 30, Math.Max(1, settings.OffMinutes),
            v => v == 1 ? "depois de 1 minuto" : $"depois de {v} minutos", v => settings.OffMinutes = v);
        var dark = Toggle("Apagar a tela ao desligar ou suspender o PC", settings.DarkOnShutdown, on => settings.DarkOnShutdown = on);
        dark.Margin = new Thickness(0, 14, 0, 0);
        off.Children.Add(dark);

        _gamePrograms.Text = settings.GamePrograms;
        _gamePrograms.LostFocus += (_, _) => { settings.GamePrograms = _gamePrograms.Text; settings.Save(); };
        var game = Card(Ui.Text("Tema para jogos", "H2", 12),
            Toggle("Trocar quando um jogo abrir", settings.GameEnabled, on =>
            {
                if (on && !File.Exists(settings.GameTheme)) settings.GameTheme = ThemeStore.Create(Presets.Game());
                settings.GameEnabled = on;
                FillThemes();
            }),
            Label("Tema"), _gameTheme,
            Label("Outros programas que contam como jogo, separados por vírgula. Os da Steam, Epic, Xbox, GOG, Riot, Ubisoft, EA e Rockstar já são reconhecidos pela pasta."), _gamePrograms);
        var alert = Card(Ui.Text("Alerta de temperatura", "H2", 12),
            Toggle("Trocar quando a CPU ou a GPU esquentar", settings.AlertEnabled, on =>
            {
                if (on && !File.Exists(settings.AlertTheme)) settings.AlertTheme = ThemeStore.Create(Presets.Alert());
                settings.AlertEnabled = on;
                FillThemes();
            }),
            Label("Tema"), _alertTheme,
            Spaced(SliderRow("Limite da CPU", 60, 100, settings.CpuLimit, v => $"{v} °C por 15 segundos", v => settings.CpuLimit = v)),
            Spaced(SliderRow("Limite da GPU", 60, 105, settings.GpuLimit, v => $"{v} °C por 15 segundos", v => settings.GpuLimit = v)));
        _gameTheme.SelectionChanged += (_, _) => { if (!_loading && _gameTheme.SelectedItem is ThemeDoc d) { settings.GameTheme = d.File!; settings.Save(); } };
        _alertTheme.SelectionChanged += (_, _) => { if (!_loading && _alertTheme.SelectedItem is ThemeDoc d) { settings.AlertTheme = d.File!; settings.Save(); } };
        var note = Ui.Text("Cada troca regrava a tela, que reinicia por alguns segundos. Por isso o app espera 5 minutos entre trocas (1 minuto para o alerta) e faz no máximo 30 por dia.", "Hint", 14);

        var stack = Ui.Stack(Ui.Text("Ajustes", "H1", 18), Card(Ui.Text("Inicialização", "H2", 14), _autostart), Card(brightness), Card(off), game, alert, note);
        stack.Margin = new Thickness(28, 24, 28, 14);
        stack.MaxWidth = 620;
        stack.HorizontalAlignment = HorizontalAlignment.Left;
        Content = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = stack, Focusable = false };
    }

    static Border Card(params UIElement[] children)
    {
        var card = Ui.Card(Ui.Stack(children));
        card.Width = 560;
        card.HorizontalAlignment = HorizontalAlignment.Left;
        card.Margin = new Thickness(0, 0, 0, 14);
        return card;
    }

    StackPanel SliderRow(string title, int min, int max, int value, Func<int, string> format, Action<int> apply)
    {
        var label = Ui.Text(format(value), "Hint", 10);
        var slider = new Slider { Minimum = min, Maximum = max, Value = value, IsSnapToTickEnabled = true, TickFrequency = 1 };
        slider.ValueChanged += (_, _) =>
        {
            apply((int)slider.Value);
            label.Text = format((int)slider.Value);
            _window.Settings.Save();
        };
        return Ui.Stack(Ui.Text(title, "H2", 4), label, slider);
    }

    public async void Reload()
    {
        FillThemes();
        bool enabled = await Task.Run(() => Autostart.Enabled);
        _loading = true;
        _autostart.IsChecked = enabled;
        _loading = false;
    }

    async void SetAutostart(bool on)
    {
        if (_loading) return;
        try { await Task.Run(() => { if (on) Autostart.Enable(); else Autostart.Disable(); }); }
        catch (Exception e)
        {
            await _window.Confirm("Não consegui mudar o início automático", e.Message, "Ok", false);
            Reload();
        }
    }
}
