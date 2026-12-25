using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace CoolerScreen;

/// <summary>Escolha do trecho do vídeo, por cima do editor.</summary>
sealed class VideoDialog : Grid
{
    readonly TaskCompletionSource<string?> _done = new();
    readonly VideoSource _video;
    readonly Slider _start = new(), _length = new();
    readonly ImageBrush _image = new() { Stretch = Stretch.UniformToFill };
    readonly TextBlock _startText = Ui.Text("", "Hint", 4), _lengthText = Ui.Text("", "Hint", 4), _note = Ui.Text("", "Hint");
    readonly ComboBox _fps = new() { ItemsSource = new[] { 8, 12, 16, 24, 30 }, SelectedItem = 24, Width = 90, HorizontalAlignment = HorizontalAlignment.Left };
    readonly ProgressBar _progress = new() { Maximum = 1, Visibility = Visibility.Collapsed, Margin = new Thickness(0, 14, 0, 0) };
    readonly DispatcherTimer _preview = new() { Interval = TimeSpan.FromMilliseconds(200) };
    readonly StackPanel _buttons;
    bool _loading;

    int Fps => (int)_fps.SelectedItem;

    /// <summary>Mostra o diálogo dentro de <paramref name="host"/>. Nulo se a pessoa cancelar.</summary>
    public static async Task<string?> Show(Panel host, string file)
    {
        var dialog = new VideoDialog(await VideoSource.Open(file));
        host.Children.Add(dialog);
        try { return await dialog._done.Task; }
        finally { dialog._preview.Stop(); host.Children.Remove(dialog); }
    }

    VideoDialog(VideoSource video)
    {
        _video = video;
        Background = new SolidColorBrush(Color.FromArgb(0xB0, 0, 0, 0));
        double total = video.Duration.TotalSeconds;
        _start.Maximum = Math.Max(0, total - 0.5);
        _length.Minimum = Math.Min(0.5, total);
        _length.Maximum = Math.Min(15, total);
        _length.Value = Math.Min(5, total);
        _start.ValueChanged += (_, _) => { Describe(); _preview.Stop(); _preview.Start(); };
        _length.ValueChanged += (_, _) => Describe();
        _fps.SelectionChanged += (_, _) => Describe();
        _preview.Tick += async (_, _) => { _preview.Stop(); await LoadPreview(); };

        var cancel = Ui.Button("Cancelar", () => _done.TrySetResult(null));
        cancel.Margin = new Thickness(0, 0, 10, 0);
        _buttons = Ui.Row(cancel, Ui.Button("Usar este trecho", Extract, "Primary"));
        _buttons.HorizontalAlignment = HorizontalAlignment.Right;
        _buttons.Margin = new Thickness(0, 18, 0, 0);

        var circle = new Ellipse { Width = 240, Height = 240, Fill = _image, Stroke = Ui.Brush("Line"), StrokeThickness = 2, Margin = new Thickness(0, 14, 0, 14) };
        var card = Ui.Card(Ui.Stack(Ui.Text("Escolha o trecho do vídeo", "H1"), circle, _startText, _start, _lengthText, _length,
            Ui.Text("Quadros por segundo", "Hint", 4), _fps, _note, _progress, _buttons), 24);
        _note.Margin = new Thickness(0, 12, 0, 0);
        card.Width = 460;
        card.VerticalAlignment = VerticalAlignment.Center;
        Children.Add(card);
        Describe();
        _preview.Start();
    }

    void Describe()
    {
        double length = Math.Min(_length.Value, _video.Duration.TotalSeconds - _start.Value);
        int wanted = (int)Math.Round(length * Fps), frames = Math.Clamp(wanted, 1, VideoSource.MaxFrames);
        _startText.Text = $"Começa em {_start.Value:0.0} s de {_video.Duration.TotalSeconds:0.0} s";
        _lengthText.Text = $"Dura {length:0.0} s e repete sem parar";
        _note.Text = $"{frames} quadros{(wanted > frames ? $" (o máximo é {VideoSource.MaxFrames})" : "")}. A memória da tela é pequena: quanto menos quadros, melhor a imagem. Sem som.";
    }

    async Task LoadPreview()
    {
        if (_loading) { _preview.Start(); return; }
        _loading = true;
        try { _image.ImageSource = await _video.Frame(TimeSpan.FromSeconds(_start.Value)); }
        catch (Exception e) when (e is not OutOfMemoryException) { _note.Text = $"Não consegui ler este ponto do vídeo: {e.Message.Trim()}"; }
        finally { _loading = false; }
    }

    async void Extract()
    {
        _buttons.IsEnabled = _start.IsEnabled = _length.IsEnabled = _fps.IsEnabled = false;
        _progress.Visibility = Visibility.Visible;
        try
        {
            double length = Math.Min(_length.Value, _video.Duration.TotalSeconds - _start.Value);
            _done.TrySetResult(await _video.Extract(ThemeStore.Images, TimeSpan.FromSeconds(_start.Value), TimeSpan.FromSeconds(length), Fps,
                new Progress<double>(p => _progress.Value = p)));
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            _note.Text = $"Não consegui ler o vídeo: {e.Message.Trim()}";
            _progress.Visibility = Visibility.Collapsed;
            _buttons.IsEnabled = _start.IsEnabled = _length.IsEnabled = _fps.IsEnabled = true;
        }
    }
}
