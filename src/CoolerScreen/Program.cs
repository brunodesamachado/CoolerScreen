using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace CoolerScreen;

static class Program
{
    /// <summary>
    /// --tray: inicia só na bandeja. --autostart on|off: liga ou desliga o início com o Windows e sai.
    /// Diagnóstico, sem abrir a porta da tela:
    /// --dump ARQUIVO grava os sensores; --export PASTA compila todos os temas; --shots PASTA VIDEO fotografa a interface;
    /// --selftest PASTA GIF VIDEO exercita o editor, os fundos animados e a troca automática.
    /// </summary>
    [STAThread]
    static void Main(string[] args)
    {
        switch (args)
        {
            case ["--dump", var file]:
                using (var sensors = new Sensors())
                {
                    sensors.Read();
                    Thread.Sleep(1000);
                    File.WriteAllText(file, $"{sensors.Dump()}\n\n{sensors.Read()}");
                }
                return;
            case ["--autostart", var state]:
                if (state == "on") Autostart.Enable(); else Autostart.Disable();
                return;
            case ["--export", var folder]:
                Export(folder);
                return;
            case ["--selftest", var folder, var gif, var video]:
                SelfTest(folder, gif, video);
                return;
            case ["--shots", var folder, var video]:
                Shots(folder, video);
                return;
        }

        using var single = new Mutex(true, "CoolerScreen.SingleInstance", out bool first);
        using var show = new EventWaitHandle(false, EventResetMode.AutoReset, "CoolerScreen.Show");
        if (!first) { show.Set(); return; } // já está aberto: mostra a janela dele

        var app = CreateApp();
        var settings = Settings.Load();
        using var monitor = new Monitor(settings);
        var window = new MainWindow(monitor, settings);
        using var tray = new Tray(window.Reveal, () => { window.Exiting = true; app.Shutdown(); });
        ThreadPool.RegisterWaitForSingleObject(show, (_, _) => app.Dispatcher.BeginInvoke(window.Reveal), null, -1, false);
        app.SessionEnding += (_, _) => { if (settings.DarkOnShutdown) monitor.GoDark(); };
        Microsoft.Win32.SystemEvents.PowerModeChanged += (_, e) =>
        {
            if (e.Mode == Microsoft.Win32.PowerModes.Suspend && settings.DarkOnShutdown) monitor.GoDark();
        };
        if (!args.Contains("--tray")) window.Reveal();
        app.Run();
    }

    static Application CreateApp()
    {
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        app.Resources = new ResourceDictionary { Source = new Uri("/CoolerScreen;component/Styles.xaml", UriKind.Relative) };
        return app;
    }

    static void Export(string folder)
    {
        Directory.CreateDirectory(folder);
        int index = 0;
        foreach (var doc in ThemeStore.LoadAll())
        {
            byte[] blob = ThemeCompiler.Compile(doc).Blob;
            string file = Path.Combine(folder, $"tema{index++}");
            SavePackets(file, blob);
            var png = new PngBitmapEncoder { Frames = { BitmapFrame.Create(ThemeRenderer.Render(doc, 0, true)) } };
            using var preview = File.Create(file + ".png");
            png.Save(preview);
        }
    }

    static void SavePackets(string file, byte[] blob)
    {
        ushort crc = Protocol.Crc16(blob, blob.Length);
        File.WriteAllBytes(file + ".dat", blob);
        using var packets = File.Create(file + ".pkt");
        for (int i = 0; i < ThemeUpload.BlockCount(blob); i++) packets.Write(ThemeUpload.Data(blob, crc, i));
        packets.Write(ThemeUpload.End(blob, crc));
    }

    /// <summary>Roda código assíncrono com a fila de mensagens do WPF, como no app de verdade.</summary>
    static void RunAsync(Func<Task> action)
    {
        var frame = new DispatcherFrame();
        Exception? error = null;
        _ = Dispatcher.CurrentDispatcher.BeginInvoke(async () =>
        {
            try { await action(); }
            catch (Exception e) { error = e; }
            finally { frame.Continue = false; }
        });
        Dispatcher.PushFrame(frame);
        if (error is not null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(error);
    }

    static void TestAutoTheme(Action<string, bool> check)
    {
        var s = new Settings { ActiveTheme = "base", OnScreen = "base", GameEnabled = true, GameTheme = "jogo", AlertEnabled = true, AlertTheme = "alerta", CpuLimit = 85, GpuLimit = 90 };
        var auto = new AutoTheme(s, id => id.Length > 0);
        var t = new DateTime(2026, 1, 1, 12, 0, 0);
        string? Step(int seconds, float cpu, bool game, bool apply = true)
        {
            string? result = null;
            for (int i = 0; i < seconds; i++)
            {
                t = t.AddSeconds(1);
                if (auto.Decide(t, cpu, 60, game) is not { } id) continue;
                result = id;
                if (apply) { s.OnScreen = id; auto.Wrote(t, false); }
            }
            return result;
        }
        check("nada muda em uso normal", Step(60, 60, false) is null);
        check("jogo troca o tema", Step(5, 60, true) == "jogo");
        check("fechar o jogo espera 5 minutos", Step(280, 60, false) is null && Step(30, 60, false) == "base");
        check("pico curto não dispara o alerta", Step(400, 60, false) is null && Step(10, 95, false) is null && Step(5, 60, false) is null);
        check("15 s de calor disparam o alerta", Step(14, 95, false) is null && Step(3, 95, false) == "alerta");
        check("perto do limite o alerta continua", Step(600, 80, true) is null);
        check("depois de esfriar volta para o jogo", Step(200, 60, true) == "jogo");
        s.ActiveTheme = s.OnScreen = "manual";
        auto.Wrote(t, true);
        check("envio manual durante o jogo é respeitado", Step(900, 60, true) is null);
        check("jogo da Steam é reconhecido", GameWatcher.IsGame(@"D:\SteamLibrary\steamapps\common\Jogo\bin\jogo.exe", ""));
        check("launcher e navegador não contam", !GameWatcher.IsGame(@"C:\Program Files\Epic Games\Launcher\a.exe", "") && !GameWatcher.IsGame(@"C:\x\chrome.exe", "outro"));
        check("programa da lista conta", GameWatcher.IsGame(@"C:\x\Meu Jogo.exe", "outro, meu jogo.exe"));
    }

    static void SelfTest(string folder, string gif, string video)
    {
        Directory.CreateDirectory(folder);
        var log = new List<string>();
        void Check(string name, bool ok) => log.Add($"{(ok ? "OK" : "FALHOU")} {name}");
        try
        {
            var app = CreateApp();
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(app.Dispatcher));
            var editor = new MainWindow(null, new Settings()).Editor;
            var surface = editor.Surface;
            editor.Measure(new Size(1148, 760));
            editor.Arrange(new Rect(0, 0, 1148, 760));
            editor.Open(new ThemeDoc { Name = "Teste" }.Track());

            var text = new Element { Kind = ElementKind.Text, Text = "Oi", FontSize = 40 };
            editor.Add(text, new Point(100, 100));
            var bounds = ThemeRenderer.Bounds(text);
            Check("item solto fica centrado no mouse", Math.Abs(bounds.X + bounds.Width / 2 - 100) <= 1 && Math.Abs(bounds.Y + bounds.Height / 2 - 100) <= 1);
            editor.Step(0); // fecha o passo do histórico e recarrega o tema
            text = editor.Doc.Elements[0];

            Check("pega o item no ponto", surface.Press(new Point(100, 100)) && surface.Selected == text);
            surface.Drag(new Point(237, 300), true, true);
            bounds = ThemeRenderer.Bounds(text);
            Check("encaixa no centro da tela", Math.Abs(bounds.X + bounds.Width / 2 - 240) <= 1);
            surface.Drag(new Point(230, 300), false, true);
            bounds = ThemeRenderer.Bounds(text);
            Check("Alt desliga o encaixe", Math.Abs(bounds.X + bounds.Width / 2 - 230) <= 1);
            surface.Release();

            Check("clique no vazio tira a seleção", !surface.Press(new Point(20, 240)) && surface.Selected is null);

            var value = new Element { Kind = ElementKind.Value, Channel = 1, Unit = "°C", FontSize = 40, Width = 80 };
            editor.Add(value, new Point(240, 120));
            bounds = ThemeRenderer.Bounds(value);
            Check("canto aumenta a fonte", surface.Press(bounds.BottomRight));
            surface.Drag(bounds.BottomRight + new Vector(bounds.Width, bounds.Height), true, true);
            surface.Release();
            Check("fonte e caixa dobraram", value.FontSize is > 76 and < 84 && value.Width is > 152 and < 168);

            editor.Step(-1);
            Check("desfazer volta um passo", editor.Doc.Elements.Count == 1);
            editor.Step(1);
            Check("refazer avança", editor.Doc.Elements.Count == 2 && editor.Doc.Elements[1].FontSize > 76);
            editor.Remove(editor.Doc.Elements[0]);
            Check("apagar", editor.Doc.Elements.Count == 1);
            Check("acusa mudança não salva", editor.Dirty);

            editor.Doc.Image = gif;
            Check("GIF tem vários quadros", ThemeRenderer.FrameCount(editor.Doc) > 1);
            byte[] blob = ThemeCompiler.Compile(editor.Doc).Blob;
            Check($"tema animado com números cabe em 1,9 MB ({blob.Length} bytes)", blob.Length <= 1_900_000);
            SavePackets(Path.Combine(folder, "gif"), blob);

            var gauge = new Element { Kind = ElementKind.Gauge, Channel = 3, Width = 200, Thickness = 20 };
            editor.Add(gauge, new Point(240, 240));
            Check("anel ao vivo só pega no traço", !surface.Press(new Point(240, 240)) && surface.Press(new Point(148, 240)) && surface.Selected == gauge);
            surface.Release();
            surface.Press(ThemeRenderer.Bounds(gauge).BottomRight);
            surface.Drag(ThemeRenderer.Bounds(gauge).BottomRight + new Vector(100, 20), true, false);
            surface.Release();
            Check("anel ao vivo continua redondo", gauge.Width == 300 && gauge.Height == 300);
            foreach (var preset in Presets.All().Where(p => p.Name == "Medidores"))
            {
                File.WriteAllText(Path.Combine(folder, "Medidores.json"), preset.ToJson());
                SavePackets(Path.Combine(folder, "medidores"), ThemeCompiler.Compile(preset).Blob);
                var png = new PngBitmapEncoder { Frames = { BitmapFrame.Create(ThemeRenderer.Render(preset, 0, true)) } };
                using var preview = File.Create(Path.Combine(folder, "medidores.png"));
                png.Save(preview);
            }
            editor.Remove(gauge);

            TestAutoTheme(Check);
            RunAsync(async () =>
            {
                var source = await VideoSource.Open(video);
                Check($"vídeo aberto ({source.Duration.TotalSeconds:0.0} s)", source.Duration > TimeSpan.FromSeconds(1));
                var clock = System.Diagnostics.Stopwatch.StartNew();
                string frames = await source.Extract(folder, TimeSpan.FromSeconds(0.5), TimeSpan.FromSeconds(4), 24, new Progress<double>());
                editor.Doc.Image = frames;
                Check($"trecho virou 96 quadros de 42 ms, em {clock.Elapsed.TotalSeconds:0.0} s",
                    ThemeRenderer.FrameCount(editor.Doc) == 96 && ThemeRenderer.FrameDelay(editor.Doc) == 42);
                clock.Restart();
                var theme = await ThemeCompiler.CompileAsync(editor.Doc);
                Check($"vídeo cabe em 1,9 MB: {theme.Blob.Length} bytes, {theme.Frames} de {theme.SourceFrames} quadros, em {clock.Elapsed.TotalSeconds:0.0} s",
                    theme.Blob.Length <= 1_900_000 && theme.Frames > 1);
                SavePackets(Path.Combine(folder, "video"), theme.Blob);
                editor.Doc.FullMemory = true;
                theme = await ThemeCompiler.CompileAsync(editor.Doc);
                Check($"com a memória toda: {theme.Blob.Length} bytes, {theme.Frames} de {theme.SourceFrames} quadros", theme.Blob.Length <= 3_800_000);
                SavePackets(Path.Combine(folder, "video-cheio"), theme.Blob);
            });
        }
        catch (Exception e) { log.Add($"FALHOU {e}"); }
        File.WriteAllLines(Path.Combine(folder, "resultado.txt"), log);
    }

    static void Shots(string folder, string video)
    {
        Directory.CreateDirectory(folder);
        var app = CreateApp();
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(app.Dispatcher));
        using var sensors = new Sensors();
        sensors.Read();
        Thread.Sleep(1000);
        var window = new MainWindow(null, new Settings()) { ShowInTaskbar = false, Left = -4000, WindowStartupLocation = WindowStartupLocation.Manual };
        window.Show();
        window.Refresh(sensors.Read());

        void Shot(string name)
        {
            window.UpdateLayout();
            window.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
            var root = (FrameworkElement)window.Content;
            var bitmap = new RenderTargetBitmap((int)root.ActualWidth, (int)root.ActualHeight, 96, 96, PixelFormats.Pbgra32);
            bitmap.Render(root);
            var png = new PngBitmapEncoder { Frames = { BitmapFrame.Create(bitmap) } };
            using var file = File.Create(Path.Combine(folder, name + ".png"));
            png.Save(file);
        }

        Shot("1-painel");
        window.ShowPage(1); Shot("2-temas");
        window.ShowPage(2); Shot("3-editor");
        window.Editor.Surface.Selected = window.Editor.Doc.Elements.First(e => e.Kind == ElementKind.Value);
        Shot("4-editor-item");
        RunAsync(async () =>
        {
            _ = VideoDialog.Show((System.Windows.Controls.Panel)window.Editor.Content, video);
            await Task.Delay(3000);
            Shot("7-video");
        });
        window.Height = 1300;
        window.ShowPage(3);
        RunAsync(() => Task.Delay(1500)); // o estado do início automático chega depois
        Shot("5-ajustes");
        _ = window.Confirm("Excluir “Dupla”?", "O arquivo do tema vai para a Lixeira.", "Excluir"); Shot("6-aviso");
        window.Exiting = true;
        window.Close();
    }
}
