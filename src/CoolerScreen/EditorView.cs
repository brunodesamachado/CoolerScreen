using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace CoolerScreen;

/// <summary>Editor: componentes à esquerda, tela no meio, propriedades à direita.</summary>
sealed class EditorView : UserControl
{
    static readonly string[] Fonts = ["Segoe UI", "Bahnschrift", "Consolas", "Arial", "Arial Black", "Impact", "Trebuchet MS", "Verdana", "Georgia"];
    static readonly string[] Swatches = ["#FFFFFF", "#9FB0C6", "#000000", "#19C8FF", "#2EE6A8", "#8A5CFF", "#FF5C8A", "#FF4D4D", "#FF9F43", "#FFE14D"];

    readonly MainWindow _window;
    readonly StackPanel _properties = new() { Margin = new Thickness(16) };
    readonly ListBox _layers = new() { DisplayMemberPath = nameof(Element.Title) };
    readonly TextBox _name = new() { Width = 220 };
    readonly TextBlock _dirtyText = Ui.Text("", "Hint");
    readonly Button _undo, _redo;
    readonly Border _ghost = new() { IsHitTestVisible = false, CornerRadius = new CornerRadius(6), Padding = new Thickness(10, 6, 10, 6), Visibility = Visibility.Collapsed };
    readonly Canvas _ghostLayer = new() { IsHitTestVisible = false };

    // O histórico guarda o tema inteiro; as mudanças de um mesmo arraste viram um passo só.
    readonly List<string> _history = [];
    readonly DispatcherTimer _settle = new() { Interval = TimeSpan.FromMilliseconds(350) };
    int _position;
    string _saved = "";
    bool _syncing;

    public ThemeSurface Surface { get; } = new() { Interactive = true, Margin = new Thickness(24) };
    public ThemeDoc Doc { get; private set; } = null!;
    public bool Dirty => Doc.ToJson() != _saved;

    public EditorView(MainWindow window)
    {
        _window = window;
        Focusable = false;
        _undo = Ui.Button("\uE7A7", () => Step(-1), "Flat", "Desfazer (Ctrl+Z)");
        _redo = Ui.Button("\uE7A6", () => Step(1), "Flat", "Refazer (Ctrl+Y)");
        _settle.Tick += (_, _) => Commit();
        Surface.SelectionChanged += OnSelection;
        _layers.SelectionChanged += (_, _) => { if (!_syncing && _layers.SelectedItem is Element e) { Surface.Selected = e; Surface.Focus(); } };
        PreviewKeyDown += OnKey;

        var save = Ui.Button("Salvar", Save, null, "Ctrl+S");
        var send = Ui.Button("Enviar para a tela", async () => { Save(); await _window.SendTheme(Doc); }, "Primary");
        save.Margin = new Thickness(12, 0, 8, 0);
        _dirtyText.VerticalAlignment = VerticalAlignment.Center;
        _dirtyText.Margin = new Thickness(12, 0, 0, 0);
        var right = Ui.Row(_undo, _redo, save, send);
        right.HorizontalAlignment = HorizontalAlignment.Right;
        var bar = new Border
        {
            Padding = new Thickness(16, 10, 16, 10), Background = Ui.Brush("Panel"), BorderBrush = Ui.Brush("Line"), BorderThickness = new Thickness(0, 0, 0, 1),
            Child = new Grid { Children = { Ui.Row(_name, _dirtyText), right } },
        };

        var hint = Ui.Text("Arraste os componentes para a tela. Alt desliga o encaixe, setas movem 1 px, Delete apaga.", "Hint");
        hint.HorizontalAlignment = HorizontalAlignment.Center;
        hint.VerticalAlignment = VerticalAlignment.Bottom;
        hint.Margin = new Thickness(0, 0, 0, 10);
        Surface.Margin = new Thickness(24, 20, 24, 40);
        var middle = new Grid { Children = { Surface, hint }, ClipToBounds = true };

        _ghost.Background = Ui.Brush("CardHover");
        _ghost.BorderBrush = Ui.Brush("Accent");
        _ghost.BorderThickness = new Thickness(1);
        _ghostLayer.Children.Add(_ghost);

        var body = new Grid();
        body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(230) });
        body.ColumnDefinitions.Add(new ColumnDefinition());
        body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(276) });
        var palette = Side(Palette(), new Thickness(0, 0, 1, 0));
        var properties = Side(_properties, new Thickness(1, 0, 0, 0));
        Grid.SetColumn(middle, 1);
        Grid.SetColumn(properties, 2);
        body.Children.Add(palette);
        body.Children.Add(middle);
        body.Children.Add(properties);

        var layout = new DockPanel();
        DockPanel.SetDock(bar, Dock.Top);
        layout.Children.Add(bar);
        layout.Children.Add(body);
        Content = new Grid { Children = { layout, _ghostLayer } };
        Open(ThemeStore.LoadAll().FirstOrDefault() ?? new ThemeDoc().Track());
    }

    static Border Side(UIElement content, Thickness border) => new()
    {
        Background = Ui.Brush("Panel"), BorderBrush = Ui.Brush("Line"), BorderThickness = border,
        Child = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = content, Focusable = false },
    };

    // ---------- Componentes ----------

    StackPanel Palette()
    {
        var panel = new StackPanel { Margin = new Thickness(14) };
        void Group(string title, params (string Name, Func<Element> Make)[] items)
        {
            panel.Children.Add(new TextBlock { Text = title, Style = Ui.Style("Hint"), Margin = new Thickness(2, panel.Children.Count == 0 ? 0 : 12, 0, 6) });
            foreach (var (name, make) in items) panel.Children.Add(PaletteItem(name, make));
        }
        Group("Básicos",
            ("Texto", () => new Element { Kind = ElementKind.Text, Text = "Texto", FontSize = 32 }),
            ("Relógio", () => new Element { Kind = ElementKind.Clock, Text = "4:5", FontSize = 56, Width = 180 }),
            ("Data", () => new Element { Kind = ElementKind.Clock, Text = "3/2/1", FontSize = 30, Width = 190 }),
            ("Anel", () => new Element { Kind = ElementKind.Ring, Width = 440, Height = 440, Color = "#19C8FF" }),
            ("Retângulo", () => new Element { Kind = ElementKind.Box, Width = 160, Height = 60, Color = "#1D2A3A" }),
            ("Imagem…", () => new Element { Kind = ElementKind.Image, Width = 120, Height = 120 }));
        Group("Medidores ao vivo",
            ("Anel que enche", () => new Element { Kind = ElementKind.Gauge, Channel = 3, Width = 440, Thickness = 20, Color = "#19C8FF" }),
            ("Barra que enche", () => new Element { Kind = ElementKind.Bar, Channel = 3, Width = 240, Height = 18, Color = "#19C8FF" }));
        Group("Sensores ao vivo", SensorCatalog.All.Select(s => (s.Name, (Func<Element>)(() => new Element
        {
            Kind = ElementKind.Value, Channel = s.Channel, Unit = s.Unit, Align = 2, FontSize = 48, Width = 28 * s.Digits + 12,
        }))).ToArray());
        return panel;
    }

    /// <summary>Clique adiciona no centro; arrastar solta onde o mouse estiver.</summary>
    Border PaletteItem(string name, Func<Element> make)
    {
        var item = new Border
        {
            Background = Ui.Brush("Card"), CornerRadius = new CornerRadius(6), Padding = new Thickness(11, 8, 11, 8),
            Margin = new Thickness(0, 0, 0, 5), Cursor = Cursors.Hand, Child = new TextBlock { Text = name },
        };
        Point start = default;
        bool dragging = false;
        item.MouseEnter += (_, _) => item.Background = Ui.Brush("CardHover");
        item.MouseLeave += (_, _) => item.Background = Ui.Brush("Card");
        item.MouseLeftButtonDown += (_, e) => { start = e.GetPosition(this); dragging = false; item.CaptureMouse(); };
        item.MouseMove += (_, e) =>
        {
            if (!item.IsMouseCaptured) return;
            var p = e.GetPosition(this);
            if (!dragging && (p - start).Length < 5) return;
            dragging = true;
            _ghost.Child = new TextBlock { Text = name };
            _ghost.Visibility = Visibility.Visible;
            Canvas.SetLeft(_ghost, p.X + 10);
            Canvas.SetTop(_ghost, p.Y + 6);
        };
        item.MouseLeftButtonUp += (_, e) =>
        {
            if (!item.IsMouseCaptured) return;
            item.ReleaseMouseCapture();
            if (!dragging) { Add(make(), new Point(240, 240)); return; }
            var p = Surface.ToScreen(e.GetPosition(Surface));
            if (p.X is >= 0 and <= 480 && p.Y is >= 0 and <= 480) Add(make(), p);
        };
        item.LostMouseCapture += (_, _) => _ghost.Visibility = Visibility.Collapsed;
        return item;
    }

    public void Add(Element e, Point center)
    {
        if (e.Kind == ElementKind.Image)
        {
            if (PickImage() is not { } file) return;
            e.Text = file;
            double aspect = ThemeRenderer.PictureAspect(file);
            if (aspect > 1) e.Height = e.Width / aspect; else e.Width = e.Height * aspect;
        }
        var size = ThemeRenderer.Bounds(e).Size;
        e.X = center.X - size.Width / 2;
        e.Y = center.Y - size.Height / 2;
        Doc.Elements.Add(e);
        Surface.Selected = e;
        Surface.Focus();
    }

    async void PickBackground()
    {
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = "Escolher fundo",
            Filter = $"Imagens, GIFs e vídeos|*.png;*.jpg;*.jpeg;*.bmp;*.gif;{VideoSource.Extensions}",
        };
        if (dialog.ShowDialog() != true) return;
        var doc = Doc;
        try
        {
            bool video = VideoSource.Extensions.Contains($"*{System.IO.Path.GetExtension(dialog.FileName)};", StringComparison.OrdinalIgnoreCase)
                || dialog.FileName.EndsWith(".webm", StringComparison.OrdinalIgnoreCase);
            string? background = video ? await VideoDialog.Show((Panel)Content, dialog.FileName) : ThemeStore.ImportImage(dialog.FileName);
            if (background is null || doc != Doc) return;
            Doc.Image = background;
            OnSelection();
        }
        catch (Exception e) when (e is System.IO.IOException or UnauthorizedAccessException)
        {
            await _window.Confirm("Não consegui usar este arquivo", e.Message, "Ok", false);
        }
    }

    static string? PickImage()
    {
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = "Escolher imagem", Filter = "Imagens|*.png;*.jpg;*.jpeg;*.bmp",
        };
        return dialog.ShowDialog() == true ? ThemeStore.ImportImage(dialog.FileName) : null;
    }

    // ---------- Documento e histórico ----------

    public void Open(ThemeDoc doc)
    {
        Attach(doc);
        _saved = doc.File is null ? "" : doc.ToJson();
        _history.Clear();
        _history.Add(doc.ToJson());
        _position = 0;
        UpdateBar();
    }

    void Attach(ThemeDoc doc)
    {
        if (Doc is not null) Doc.Changed -= OnChanged;
        Doc = doc;
        Doc.Changed += OnChanged;
        Surface.Doc = doc;
        _syncing = true;
        _layers.ItemsSource = doc.Elements;
        _syncing = false;
        _name.SetBinding(TextBox.TextProperty, new Binding(nameof(ThemeDoc.Name)) { Source = doc, UpdateSourceTrigger = UpdateSourceTrigger.PropertyChanged });
        OnSelection();
    }

    void OnChanged()
    {
        _settle.Stop();
        _settle.Start();
    }

    void Commit()
    {
        _settle.Stop();
        string json = Doc.ToJson();
        if (json != _history[_position])
        {
            _history.RemoveRange(_position + 1, _history.Count - _position - 1);
            _history.Add(json);
            if (_history.Count > 100) _history.RemoveAt(0);
            _position = _history.Count - 1;
        }
        _syncing = true;
        _layers.Items.Refresh(); // o título do item pode ter mudado
        _syncing = false;
        UpdateBar();
    }

    public void Step(int direction)
    {
        Commit();
        int target = _position + direction;
        if (target < 0 || target >= _history.Count) return;
        int selected = Surface.Selected is { } e ? Doc.Elements.IndexOf(e) : -1;
        string? file = Doc.File;
        var doc = ThemeDoc.FromJson(_history[target]);
        doc.File = file;
        _position = target;
        Attach(doc);
        if (selected >= 0 && selected < doc.Elements.Count) Surface.Selected = doc.Elements[selected];
        UpdateBar();
    }

    void UpdateBar()
    {
        _undo.IsEnabled = _position > 0;
        _redo.IsEnabled = _position < _history.Count - 1;
        _dirtyText.Text = Dirty ? "Mudanças não salvas" : "Salvo";
    }

    void Save()
    {
        if (Doc.Name.Trim().Length == 0) Doc.Name = "Tema sem nome";
        ThemeStore.Save(Doc);
        _saved = Doc.ToJson();
        Commit();
    }

    void OnKey(object sender, KeyEventArgs e)
    {
        bool ctrl = Keyboard.Modifiers.HasFlag(ModifierKeys.Control);
        if (ctrl && e.Key == Key.S) { Save(); e.Handled = true; return; }
        if (Keyboard.FocusedElement is TextBoxBase) return; // Delete, setas e Ctrl+Z são do campo de texto
        if (ctrl && e.Key == Key.Z) Step(-1);
        else if (ctrl && e.Key == Key.Y) Step(1);
        else if (Surface.Selected is { } selected && Surface.IsKeyboardFocused)
        {
            double step = Keyboard.Modifiers.HasFlag(ModifierKeys.Shift) ? 10 : 1;
            switch (e.Key)
            {
                case Key.Delete: Remove(selected); break;
                case Key.D when ctrl: Duplicate(selected); break;
                case Key.Left: selected.X -= step; break;
                case Key.Right: selected.X += step; break;
                case Key.Up: selected.Y -= step; break;
                case Key.Down: selected.Y += step; break;
                case Key.Escape: Surface.Selected = null; break;
                default: return;
            }
        }
        else return;
        e.Handled = true;
    }

    public void Remove(Element e)
    {
        Surface.Selected = null;
        Doc.Elements.Remove(e);
    }

    void Duplicate(Element e)
    {
        var copy = e.Clone();
        copy.X += 16;
        copy.Y += 16;
        Doc.Elements.Add(copy);
        Surface.Selected = copy;
    }

    void Reorder(Element e, int direction)
    {
        int from = Doc.Elements.IndexOf(e), to = from + direction;
        if (to >= 0 && to < Doc.Elements.Count) Doc.Elements.Move(from, to);
    }

    // ---------- Propriedades ----------

    void OnSelection()
    {
        _syncing = true;
        _layers.SelectedItem = Surface.Selected;
        _syncing = false;
        (_layers.Parent as Panel)?.Children.Remove(_layers);
        _properties.Children.Clear();
        if (Surface.Selected is { } e) ShowElement(e); else ShowBackground();
        _properties.Children.Add(Header("Camadas"));
        _properties.Children.Add(_layers);
    }

    void ShowElement(Element e)
    {
        var actions = Ui.Row(
            Ui.Button("\uE74A", () => Reorder(e, 1), "Flat", "Trazer para a frente"),
            Ui.Button("\uE74B", () => Reorder(e, -1), "Flat", "Mandar para trás"),
            Ui.Button("\uE8C8", () => Duplicate(e), "Flat", "Duplicar (Ctrl+D)"),
            Ui.Button("\uE74D", () => Remove(e), "Flat", "Apagar (Delete)"));
        actions.HorizontalAlignment = HorizontalAlignment.Right;
        var title = Ui.Text(e.Kind switch
        {
            ElementKind.Value => "Sensor", ElementKind.Clock => "Relógio", ElementKind.Text => "Texto",
            ElementKind.Image => "Imagem", ElementKind.Ring => "Anel",
            ElementKind.Gauge => "Anel ao vivo", ElementKind.Bar => "Barra ao vivo", _ => "Retângulo",
        }, "H2");
        title.VerticalAlignment = VerticalAlignment.Center;
        _properties.Children.Add(new Grid { Children = { title, actions } });

        switch (e.Kind)
        {
            case ElementKind.Value:
                var sensor = new ComboBox { ItemsSource = SensorCatalog.All, DisplayMemberPath = nameof(SensorInfo.Name), SelectedItem = SensorCatalog.Get(e.Channel) };
                sensor.SelectionChanged += (_, _) => { if (sensor.SelectedItem is SensorInfo s) { e.Channel = s.Channel; e.Unit = s.Unit; } };
                Field("Sensor", sensor);
                Field("Unidade ao lado", TextField(e, nameof(Element.Unit)));
                break;
            case ElementKind.Gauge or ElementKind.Bar:
                Field("Sensor", Choice(SensorCatalog.All.Where(s => s.IsScale).Select(s => (s.Name, s.Channel)), e.Channel, v => e.Channel = v));
                break;
            case ElementKind.Text: Field("Texto", TextField(e, nameof(Element.Text))); break;
            case ElementKind.Clock:
                Field("Formato", Choice([("Hora e minuto", "4:5"), ("Com segundos", "4:5:6"), ("Dia/mês/ano", "3/2/1"), ("Dia/mês", "3/2")], e.Text, v => e.Text = v));
                break;
            case ElementKind.Image:
                Field("", Ui.Button("Trocar imagem", () => { if (PickImage() is { } file) e.Text = file; }));
                break;
        }
        if (e.Kind != ElementKind.Image) Field("Cor", ColorField(e, nameof(Element.Color)));
        if (e.IsMeter) Field("Cor da parte vazia", ColorField(e, nameof(Element.BackColor)));
        if (e.HasFont)
        {
            Field("Fonte", Choice(Fonts.Append(e.Font).Distinct().Select(f => (f, f)), e.Font, v => e.Font = v));
            var bold = new CheckBox { Content = "Negrito" };
            bold.SetBinding(ToggleButton.IsCheckedProperty, new Binding(nameof(Element.Bold)) { Source = e });
            Pair("Tamanho", NumberField(e, nameof(Element.FontSize)), "", bold);
        }
        if (e.IsLiveText) Field("Alinhamento na caixa", Choice([("Esquerda", 0), ("Centro", 1), ("Direita", 2)], e.Align, v => e.Align = v));
        if (e.Kind is ElementKind.Ring or ElementKind.Gauge) Field("Espessura", NumberField(e, nameof(Element.Thickness)));
        Pair("X", NumberField(e, nameof(Element.X)), "Y", NumberField(e, nameof(Element.Y)));
        if (e.Kind == ElementKind.Gauge) Field("Diâmetro", NumberField(e, nameof(Element.Width)));
        else if (e.IsLiveText) Field("Largura da caixa", NumberField(e, nameof(Element.Width)));
        else if (!e.HasFont) Pair("Largura", NumberField(e, nameof(Element.Width)), "Altura", NumberField(e, nameof(Element.Height)));
    }

    void ShowBackground()
    {
        _properties.Children.Add(Ui.Text("Fundo"));
        Field("Estilo", Choice([("Cor única", BackgroundStyle.Solid), ("Degradê vertical", BackgroundStyle.Linear), ("Degradê circular", BackgroundStyle.Radial)], Doc.Style, v => Doc.Style = v));
        Field("Cor 1", ColorField(Doc, nameof(ThemeDoc.Color1)));
        Field("Cor 2", ColorField(Doc, nameof(ThemeDoc.Color2)));
        Field("Imagem, GIF ou vídeo", Ui.Button("Escolher arquivo", PickBackground));
        if (Doc.Image.Length == 0) return;
        Field("", Ui.Button("Tirar o fundo", () => { Doc.Image = ""; OnSelection(); }));
        var dim = new Slider { Maximum = 100 };
        dim.SetBinding(RangeBase.ValueProperty, new Binding(nameof(ThemeDoc.Dim)) { Source = Doc });
        Field("Escurecer o fundo", dim);
        if (ThemeRenderer.FrameCount(Doc) < 2) return;
        var memory = new CheckBox { Content = "Usar a memória toda (3,8 MB)" };
        memory.SetBinding(ToggleButton.IsCheckedProperty, new Binding(nameof(ThemeDoc.FullMemory)) { Source = Doc });
        Field("Animação mais longa e nítida. Se os números sumirem da tela, desligue e envie de novo.", memory);
    }

    static TextBlock Header(string text) => new() { Text = text, Style = Ui.Style("H2"), Margin = new Thickness(0, 22, 0, 6) };

    static StackPanel Labeled(string label, UIElement control)
    {
        var stack = new StackPanel { Margin = new Thickness(0, 12, 0, 0) };
        stack.Children.Add(Ui.Text(label, "Hint", 5));
        stack.Children.Add(control);
        return stack;
    }

    void Field(string label, UIElement control)
    {
        if (label.Length > 0) { _properties.Children.Add(Labeled(label, control)); return; }
        ((FrameworkElement)control).Margin = new Thickness(0, 8, 0, 0);
        _properties.Children.Add(control);
    }

    void Pair(string label1, UIElement control1, string label2, UIElement control2) =>
        _properties.Children.Add(new UniformGrid
        {
            Columns = 2, Children = { new Border { Padding = new Thickness(0, 0, 5, 0), Child = Labeled(label1, control1) }, new Border { Padding = new Thickness(5, 0, 0, 0), Child = Labeled(label2, control2) } },
        });

    static TextBox TextField(object source, string property)
    {
        var box = new TextBox();
        box.SetBinding(TextBox.TextProperty, new Binding(property) { Source = source, UpdateSourceTrigger = UpdateSourceTrigger.PropertyChanged });
        return box;
    }

    /// <summary>Número: Enter confirma, a roda do mouse ajusta.</summary>
    static TextBox NumberField(Element source, string property)
    {
        var box = new TextBox();
        box.SetBinding(TextBox.TextProperty, new Binding(property) { Source = source, UpdateSourceTrigger = UpdateSourceTrigger.LostFocus });
        box.KeyDown += (_, e) => { if (e.Key == Key.Enter) box.GetBindingExpression(TextBox.TextProperty)?.UpdateSource(); };
        box.PreviewMouseWheel += (_, e) =>
        {
            if (!box.IsKeyboardFocused) return;
            var p = typeof(Element).GetProperty(property)!;
            p.SetValue(source, (double)p.GetValue(source)! + Math.Sign(e.Delta));
            e.Handled = true;
        };
        return box;
    }

    static ComboBox Choice<T>(IEnumerable<(string Name, T Value)> options, T current, Action<T> apply)
    {
        var list = options.ToList();
        var combo = new ComboBox { ItemsSource = list.Select(o => o.Name).ToList(), SelectedIndex = list.FindIndex(o => Equals(o.Value, current)) };
        combo.SelectionChanged += (_, _) => { if (combo.SelectedIndex >= 0) apply(list[combo.SelectedIndex].Value); };
        return combo;
    }

    static StackPanel ColorField(object source, string property)
    {
        var p = source.GetType().GetProperty(property)!;
        var chips = new UniformGrid { Columns = 5, Margin = new Thickness(0, 0, 0, 6) };
        foreach (string color in Swatches)
        {
            var chip = new Border
            {
                Height = 24, Margin = new Thickness(2), CornerRadius = new CornerRadius(5), Cursor = Cursors.Hand, ToolTip = color,
                Background = new SolidColorBrush(ThemeRenderer.ParseColor(color)), BorderBrush = Ui.Brush("Line"), BorderThickness = new Thickness(1),
            };
            chip.MouseLeftButtonUp += (_, _) => p.SetValue(source, color);
            chips.Children.Add(chip);
        }
        var box = TextField(source, property);
        box.ToolTip = "Código da cor, como #19C8FF";
        return Ui.Stack(chips, box);
    }
}
