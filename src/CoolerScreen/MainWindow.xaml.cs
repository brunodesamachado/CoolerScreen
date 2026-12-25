using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace CoolerScreen;

internal partial class MainWindow : Window
{
    readonly Monitor? _monitor;
    readonly DashboardView _home;
    readonly LibraryView _library;
    readonly SettingsView _settingsView;
    readonly AutoTheme _auto;
    readonly GameWatcher _games = new();
    TaskCompletionSource<bool>? _dialog;
    bool _sending;
    int _ticks, _connectedFor;
    bool _gameRunning;

    public EditorView Editor { get; }
    public Settings Settings { get; }
    public bool Exiting { get; set; }

    /// <summary>Tema original da tela, copiado da instalação do fabricante.</summary>
    public static readonly string OriginalFile = Path.Combine(Path.GetDirectoryName(ThemeStore.Folder)!, "backup", "tema_original.dat");

    /// <summary>Guarda uma cópia do tema do fabricante, se o programa dele estiver instalado.</summary>
    static void BackupOriginal()
    {
        string source = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "SmartMonitorX28", "img.dat");
        if (File.Exists(OriginalFile) || !File.Exists(source)) return;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(OriginalFile)!);
            File.Copy(source, OriginalFile);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* fica sem o cartão do original */ }
    }

    /// <param name="monitor">Nulo no modo de captura de telas, que não toca na porta.</param>
    public MainWindow(Monitor? monitor, Settings settings)
    {
        _monitor = monitor;
        Settings = settings;
        _auto = new AutoTheme(settings, id => File.Exists(id == Settings.Original ? OriginalFile : id));
        BackupOriginal();
        InitializeComponent();
        _home = new DashboardView(this);
        _library = new LibraryView(this);
        Editor = new EditorView(this);
        _settingsView = new SettingsView(this);
        NavHome.IsChecked = true;

        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        timer.Tick += async (_, _) =>
        {
            if (IsVisible) Refresh(_monitor?.Last);
            await Automate();
        };
        timer.Start();
    }

    public void Refresh(Reading? reading)
    {
        StatusText.Text = _monitor?.Status ?? "Conectado em COM3";
        StatusDot.Fill = (Brush)FindResource(_monitor?.Connected ?? true ? "Good" : "Bad");
        if (reading is null) return;
        _home.Update(reading);
        Editor.Surface.Values = reading.ToChannels();
    }

    /// <summary>Troca de tema por jogo ou temperatura, uma vez por segundo.</summary>
    async Task Automate()
    {
        if (_monitor is null || _sending) return;
        _connectedFor = _monitor.Connected ? _connectedFor + 1 : 0;
        if (_connectedFor < 10 || _monitor.Last is not { } reading) return; // espera a conexão firmar
        if (_ticks++ % 5 == 0) _gameRunning = Settings.GameEnabled && _games.Running(Settings.GamePrograms);
        if (_auto.Decide(DateTime.Now, reading.CpuTemp, reading.GpuTemp, _gameRunning) is not { } id) return;

        _sending = true;
        _auto.Wrote(DateTime.Now, false); // conta a tentativa, para não insistir se der errado
        try
        {
            byte[] blob = id == Settings.Original ? File.ReadAllBytes(OriginalFile) : (await ThemeCompiler.CompileAsync(ThemeStore.Load(id))).Blob;
            await _monitor.SendTheme(blob, new Progress<double>());
            Settings.OnScreen = id;
            Settings.Save();
            _home.Reload();
        }
        catch (Exception e) when (e is IOException or InvalidOperationException or UnauthorizedAccessException or System.Text.Json.JsonException)
        {
            Monitor.Log($"Troca automática falhou: {e.Message}");
        }
        finally { _sending = false; }
    }

    void OnNavigate(object sender, RoutedEventArgs e)
    {
        if (Host is null) return;
        if (sender == NavHome) { _home.Reload(); Host.Content = _home; }
        else if (sender == NavThemes) { _library.Reload(); Host.Content = _library; }
        else if (sender == NavEditor) Host.Content = Editor;
        else { _settingsView.Reload(); Host.Content = _settingsView; }
    }

    public void ShowPage(int index) => new[] { NavHome, NavThemes, NavEditor, NavSettings }[index].IsChecked = true;

    /// <summary>Abre no editor, avisando se houver mudanças não salvas no tema atual.</summary>
    public async Task Edit(ThemeDoc doc)
    {
        if (Editor.Dirty && !await Confirm("Descartar mudanças?", $"“{Editor.Doc.Name}” tem mudanças que não foram salvas.", "Descartar")) return;
        Editor.Open(doc);
        NavEditor.IsChecked = true;
    }

    public async Task SendTheme(ThemeDoc doc)
    {
        if (doc.File is null) ThemeStore.Save(doc);
        await Send(doc.Name, doc.File!, () => ThemeCompiler.CompileAsync(doc));
    }

    public Task SendOriginal() => Send("Tema original", Settings.Original, async () => new CompiledTheme(await File.ReadAllBytesAsync(OriginalFile), 1, 1));

    async Task Send(string name, string id, Func<Task<CompiledTheme>> compile)
    {
        if (_monitor is null) return;
        if (!await Confirm($"Enviar “{name}”?", "Isso substitui o tema que está gravado na tela. Ela reinicia no fim, e não desligue o PC durante o envio. Dá para voltar ao original em Temas.", "Enviar")) return;
        if (_sending) { await Confirm("Aguarde um instante", "A troca automática está enviando um tema agora.", "Ok", false); return; }
        _sending = true;
        ShowOverlay("Enviando para a tela", "Preparando o tema…", null, false);
        OverlayProgress.Value = 0;
        OverlayProgress.Visibility = Visibility.Visible;
        string? error = null, note = null;
        try
        {
            var theme = await compile();
            byte[] blob = theme.Blob;
            if (theme.Frames < theme.SourceFrames) note = $" Para caber na memória dela, a animação foi de {theme.SourceFrames} para {theme.Frames} quadros.";
            await _monitor.SendTheme(blob, new Progress<double>(p =>
            {
                OverlayProgress.Value = p;
                OverlayText.Text = p < 1 ? $"{p * blob.Length / 1024:0} de {blob.Length / 1024} KB" : "Esperando a tela confirmar…";
            }));
            _auto.Wrote(DateTime.Now, true);
            Settings.ActiveTheme = Settings.OnScreen = id;
            Settings.Save();
            _home.Reload();
        }
        catch (Exception e) when (e is IOException or InvalidOperationException or UnauthorizedAccessException) { error = e.Message; }
        finally { _sending = false; }
        OverlayProgress.Visibility = Visibility.Collapsed;
        await Confirm(error is null ? "Tema enviado" : "Não consegui enviar",
            error ?? $"A tela está reiniciando e volta em alguns segundos.{note}", "Ok", false);
    }

    public Task<bool> Confirm(string title, string text, string ok, bool cancel = true)
    {
        _dialog?.TrySetResult(false);
        ShowOverlay(title, text, ok, cancel);
        _dialog = new TaskCompletionSource<bool>();
        return _dialog.Task;
    }

    void ShowOverlay(string title, string text, string? ok, bool cancel)
    {
        OverlayTitle.Text = title;
        OverlayText.Text = text;
        OverlayButtons.Visibility = ok is null ? Visibility.Collapsed : Visibility.Visible;
        OverlayOk.Content = ok;
        OverlayCancel.Visibility = cancel ? Visibility.Visible : Visibility.Collapsed;
        Overlay.Visibility = Visibility.Visible;
        if (ok is not null) Dispatcher.BeginInvoke(OverlayOk.Focus, DispatcherPriority.Input);
    }

    void CloseOverlay(bool result)
    {
        Overlay.Visibility = Visibility.Collapsed;
        _dialog?.TrySetResult(result);
    }

    void OnOverlayOk(object sender, RoutedEventArgs e) => CloseOverlay(true);
    void OnOverlayCancel(object sender, RoutedEventArgs e) => CloseOverlay(false);
    void OnMinimize(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;
    void OnMaximize(object sender, RoutedEventArgs e) => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
    void OnClose(object sender, RoutedEventArgs e) => Close();

    protected override void OnStateChanged(EventArgs e)
    {
        // Sem a moldura do Windows, a janela maximizada passa um pouco da borda do monitor.
        Root.Margin = new Thickness(WindowState == WindowState.Maximized ? 7 : 0);
        base.OnStateChanged(e);
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        if (!Exiting) { e.Cancel = true; Hide(); }
        base.OnClosing(e);
    }

    public void Reveal()
    {
        Show();
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Activate();
    }
}
