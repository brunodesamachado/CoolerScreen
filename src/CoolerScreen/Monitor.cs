using System.IO;
using System.IO.Ports;

namespace CoolerScreen;

/// <summary>Laço em segundo plano, único dono da porta: lê os sensores, alimenta a tela e envia temas.</summary>
sealed class Monitor : IDisposable
{
    sealed record Upload(byte[] Blob, IProgress<double> Progress, TaskCompletionSource Done);

    static readonly string LogFile = Path.Combine(AppContext.BaseDirectory, "coolerscreen.log");
    readonly CancellationTokenSource _stop = new();
    readonly Settings _settings;
    readonly Task _loop;
    Upload? _pending;
    readonly ManualResetEventSlim _dark = new(true);
    volatile bool _uploading;
    long _quietUntil;
    string _status = "Iniciando…";

    public volatile Reading? Last;
    public volatile bool Connected;

    /// <summary>Cada mudança vai para o log, que recomeça a cada execução.</summary>
    public string Status
    {
        get => Volatile.Read(ref _status);
        private set
        {
            if (value == _status) return;
            Volatile.Write(ref _status, value);
            Log(value);
        }
    }

    public static void Log(string text)
    {
        try { File.AppendAllText(LogFile, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {text}{Environment.NewLine}"); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* sem log, segue */ }
    }

    public Monitor(Settings settings)
    {
        _settings = settings;
        try { File.Delete(LogFile); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        _loop = Task.Run(Run);
    }

    /// <summary>Grava um tema na tela. Termina quando o envio acaba; a tela reinicia em seguida.</summary>
    public Task SendTheme(byte[] blob, IProgress<double> progress)
    {
        var job = new Upload(blob, progress, new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously));
        if (Interlocked.CompareExchange(ref _pending, job, null) is not null)
            throw new InvalidOperationException("Já existe um tema sendo enviado.");
        return job.Done.Task;
    }

    /// <summary>
    /// Apaga a tela: manda o tempo mínimo de espera e fica em silêncio, que é o que faz a luz desligar.
    /// Volta sozinho depois de 30 s, caso o desligamento seja cancelado ou o PC volte da suspensão.
    /// </summary>
    public void GoDark()
    {
        _dark.Reset();
        // Um tema pela metade é pior que a tela acesa, então o envio em andamento termina antes.
        _dark.Wait(_uploading ? 45000 : 3000);
    }

    void SendDark(SerialPort? port)
    {
        try
        {
            for (int i = 0; port is not null && Last is { } last && i < 3; i++)
            {
                Send(port, Protocol.EmptyWidgets());
                Thread.Sleep(80);
                Send(port, Protocol.Telemetry(DateTime.Now, last.ToChannels(), _settings.Brightness, 1));
                Thread.Sleep(80);
            }
        }
        finally
        {
            Interlocked.Exchange(ref _quietUntil, Environment.TickCount64 + 30000);
            Log("Tela apagando: o PC vai desligar ou suspender");
            _dark.Set();
        }
    }

    void Run()
    {
        Sensors? sensors = null;
        SerialPort? port = null;
        try
        {
            while (!_stop.IsCancellationRequested)
            {
                try
                {
                    if (!_dark.IsSet) SendDark(port);
                    if (Environment.TickCount64 < Interlocked.Read(ref _quietUntil)) { Wait(250); continue; }
                    sensors ??= new Sensors();
                    var reading = sensors.Read();
                    Last = reading;
                    port ??= Open();
                    if (port is null)
                    {
                        Connected = false;
                        Status = "Tela não encontrada. Confira o cabo USB.";
                        FailPending("A tela não foi encontrada. Confira o cabo USB.");
                        Wait(2000);
                        continue;
                    }
                    Connected = true;
                    Status = $"Conectado em {port.PortName}";
                    if (Volatile.Read(ref _pending) is { } job)
                    {
                        _uploading = true;
                        try { RunUpload(port, job); }
                        finally { _uploading = false; }
                        Close(port);
                        port = null;
                        Connected = false;
                        Status = "A tela está reiniciando com o tema novo…";
                        Wait(3000);
                        continue;
                    }
                    Send(port, Protocol.EmptyWidgets());
                    Wait(500);
                    Send(port, Protocol.Telemetry(DateTime.Now, reading.ToChannels(), _settings.Brightness, _settings.OffMinutes));
                    Wait(500);
                }
                catch (Exception error)
                {
                    // Cabo solto, PC voltando da suspensão ou porta em uso: fecha e tenta de novo.
                    Connected = false;
                    Status = error is UnauthorizedAccessException
                        ? "Porta em uso. Feche o SmartMonitorX28."
                        : $"Reconectando: {error.Message}";
                    FailPending(Status);
                    Close(port);
                    port = null;
                    Wait(2000);
                }
            }
        }
        finally
        {
            _dark.Set();
            FailPending("O app foi fechado.");
            Close(port);
            sensors?.Dispose();
        }
    }

    void Wait(int milliseconds) => _stop.Token.WaitHandle.WaitOne(milliseconds);

    void FailPending(string reason) =>
        Interlocked.Exchange(ref _pending, null)?.Done.TrySetException(new IOException(reason));

    void RunUpload(SerialPort port, Upload job)
    {
        byte[] blob = job.Blob;
        ushort crc = Protocol.Crc16(blob, blob.Length);
        int count = ThemeUpload.BlockCount(blob), retries = 0;
        Log($"Enviando tema: {blob.Length} bytes, {count} blocos");
        port.DiscardInBuffer();

        for (int i = 0; i < count; i++)
        {
            _stop.Token.ThrowIfCancellationRequested();
            byte[] packet = ThemeUpload.Data(blob, crc, i);
            port.Write(packet, 0, packet.Length);
            job.Progress.Report((i + 1.0) / count);
            if ((i + 1) % ThemeUpload.AckEvery != 0) continue;
            int? reply = Reply(port, 5000);
            Log($"Resposta após o bloco {i}: {reply?.ToString("X2") ?? "nenhuma"}");
            if (reply != ThemeUpload.Nak) continue; // sem resposta, segue: outros programas nem esperam
            if (++retries > 3) throw new IOException("A tela recusou o tema.");
            i -= ThemeUpload.AckEvery;
        }

        byte[] end = ThemeUpload.End(blob, crc);
        port.Write(end, 0, end.Length);
        int? final;
        try { final = Reply(port, 10000); }
        catch (Exception e) when (e is IOException or InvalidOperationException) { final = null; } // já reiniciou
        Log($"Resposta final: {final?.ToString("X2") ?? "nenhuma"}");
        if (final == ThemeUpload.Nak) throw new IOException("A tela recusou o tema.");
        Interlocked.Exchange(ref _pending, null);
        job.Done.TrySetResult();
    }

    /// <summary>Espera um 'C' ou NAK, ignorando outras mensagens da tela.</summary>
    int? Reply(SerialPort port, int timeoutMs)
    {
        long end = Environment.TickCount64 + timeoutMs;
        while (Environment.TickCount64 < end && !_stop.IsCancellationRequested)
        {
            while (port.BytesToRead > 0)
                if (port.ReadByte() is var b and (ThemeUpload.Ack or ThemeUpload.Nak)) return b;
            Thread.Sleep(10);
        }
        return null;
    }

    static SerialPort? Open()
    {
        if (PortFinder.Find() is not string name) return null;
        var port = new SerialPort(name, Protocol.Baud, Parity.None, 8, StopBits.One)
        {
            WriteTimeout = 5000, DtrEnable = true, RtsEnable = true,
        };
        try { port.Open(); }
        catch { port.Dispose(); throw; }
        return port;
    }

    static void Send(SerialPort port, byte[] packet)
    {
        port.DiscardInBuffer();
        port.Write(packet, 0, packet.Length);
    }

    static void Close(SerialPort? port)
    {
        try { port?.Dispose(); } catch (IOException) { /* o dispositivo já sumiu */ }
    }

    public void Dispose()
    {
        _stop.Cancel();
        _loop.Wait(5000);
    }
}
