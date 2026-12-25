using System.Diagnostics;
using System.IO;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using LibreHardwareMonitor.Hardware;

namespace CoolerScreen;

/// <summary>Uma leitura. Nulo quer dizer que o sensor não respondeu.</summary>
sealed record Reading(
    float? CpuTemp, float? CpuClock, float? CpuLoad, float? CpuFan,
    float? GpuTemp, float? GpuClock, float? GpuLoad, float? GpuMemClock, float? GpuMemLoad,
    long RamUsedMb, long RamFreeMb, float RamLoad,
    long DiskTotalGb, long DiskUsedGb, long DiskFreeGb, float DiskLoad,
    double UploadKb, double DownloadKb)
{
    /// <summary>Canais da tela; os números estão no PROTOCOLO.md.</summary>
    public Dictionary<int, int> ToChannels()
    {
        double?[] ordered =
        [
            CpuTemp, CpuClock, CpuLoad, CpuFan,
            GpuTemp, GpuClock, GpuLoad, GpuMemClock, GpuMemLoad,
            RamUsedMb, RamFreeMb, RamLoad,
            null, DiskTotalGb, DiskUsedGb, DiskFreeGb, DiskLoad,
            UploadKb, DownloadKb,
        ];
        var channels = new Dictionary<int, int>();
        for (int i = 0; i < ordered.Length; i++)
            if (ordered[i] is double value && double.IsFinite(value))
                channels[i + 1] = (int)Math.Round(value);
        return channels;
    }
}

sealed class Sensors : IDisposable
{
    // Discos e memória ficam fora daqui: a leitura SMART/SPD é lenta e não é necessária.
    readonly Computer _computer = new() { IsCpuEnabled = true, IsGpuEnabled = true, IsMotherboardEnabled = true };
    readonly Stopwatch _netClock = Stopwatch.StartNew();
    (long Sent, long Received)? _netLast;

    public Sensors() => _computer.Open();

    public Reading Read()
    {
        foreach (var hardware in _computer.Hardware) Update(hardware);

        var cpu = All(h => h.HardwareType == HardwareType.Cpu);
        var gpu = PickGpu();
        var board = All(h => h.HardwareType == HardwareType.Motherboard);

        var memory = new MemoryStatus { Length = (uint)Marshal.SizeOf<MemoryStatus>() };
        GlobalMemoryStatusEx(ref memory);
        ulong ramUsed = memory.Total - memory.Available;

        var disk = new DriveInfo(Path.GetPathRoot(Environment.SystemDirectory)!);
        long diskUsed = disk.TotalSize - disk.TotalFreeSpace;
        var (upload, download) = ReadNetwork();

        float? gpuMemUsed = Value(gpu, SensorType.SmallData, "GPU Memory Used");
        float? gpuMemTotal = Value(gpu, SensorType.SmallData, "GPU Memory Total");

        return new Reading(
            // Sem o driver PawnIO a biblioteca devolve 0; tratamos como "sem leitura".
            Positive(Value(cpu, SensorType.Temperature, "Core (Tctl/Tdie)", "CPU Package")
                ?? Max(cpu, SensorType.Temperature, "")),
            Positive(Max(cpu, SensorType.Clock, "Core")),
            Value(cpu, SensorType.Load, "CPU Total"),
            Value(board, SensorType.Fan, "CPU Fan", "Fan #1"),
            Positive(Value(gpu, SensorType.Temperature, "GPU Core")),
            Value(gpu, SensorType.Clock, "GPU Core"),
            Value(gpu, SensorType.Load, "GPU Core", "D3D 3D"),
            Value(gpu, SensorType.Clock, "GPU Memory"),
            gpuMemTotal > 0 ? gpuMemUsed / gpuMemTotal * 100 : Value(gpu, SensorType.Load, "GPU Memory"),
            (long)(ramUsed >> 20), (long)(memory.Available >> 20), memory.Load,
            disk.TotalSize >> 30, diskUsed >> 30, disk.TotalFreeSpace >> 30, 100f * diskUsed / disk.TotalSize,
            upload, download);
    }

    /// <summary>Tudo que a biblioteca enxerga, para diagnóstico.</summary>
    public string Dump()
    {
        Read();
        return string.Join(Environment.NewLine, All(_ => true)
            .Select(s => $"{s.Hardware.Name} | {s.SensorType} | {s.Name} | {s.Value}"));
    }

    static void Update(IHardware hardware)
    {
        hardware.Update();
        foreach (var sub in hardware.SubHardware) Update(sub);
    }

    List<ISensor> All(Func<IHardware, bool> filter) =>
        _computer.Hardware.Where(filter).SelectMany(Flatten).ToList();

    static IEnumerable<ISensor> Flatten(IHardware hardware) =>
        hardware.Sensors.Concat(hardware.SubHardware.SelectMany(Flatten));

    /// <summary>Com mais de uma GPU, usa a que tem mais memória (a dedicada).</summary>
    List<ISensor> PickGpu() => _computer.Hardware
        .Where(h => h.HardwareType is HardwareType.GpuAmd or HardwareType.GpuNvidia or HardwareType.GpuIntel)
        .Select(h => Flatten(h).ToList())
        .OrderByDescending(s => Value(s, SensorType.SmallData, "GPU Memory Total") ?? 0)
        .FirstOrDefault() ?? [];

    static float? Value(List<ISensor> sensors, SensorType type, params string[] names) => names
        .Select(name => sensors.FirstOrDefault(s => s.SensorType == type && s.Name == name)?.Value)
        .FirstOrDefault(value => value is not null);

    static float? Max(List<ISensor> sensors, SensorType type, string prefix) => sensors
        .Where(s => s.SensorType == type && s.Name.StartsWith(prefix, StringComparison.Ordinal))
        .Max(s => s.Value);

    static float? Positive(float? value) => value > 0 ? value : null;

    (double Upload, double Download) ReadNetwork()
    {
        long sent = 0, received = 0;
        foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
        {
            // Só placas com gateway, para não contar em dobro adaptadores virtuais.
            if (nic.OperationalStatus != OperationalStatus.Up || nic.GetIPProperties().GatewayAddresses.Count == 0) continue;
            var stats = nic.GetIPStatistics();
            sent += stats.BytesSent;
            received += stats.BytesReceived;
        }
        double seconds = _netClock.Elapsed.TotalSeconds;
        _netClock.Restart();
        var last = _netLast;
        _netLast = (sent, received);
        if (last is null || seconds <= 0) return (0, 0);
        return (Math.Max(0, sent - last.Value.Sent) / 1024.0 / seconds,
                Math.Max(0, received - last.Value.Received) / 1024.0 / seconds);
    }

    public void Dispose() => _computer.Close();

    [StructLayout(LayoutKind.Sequential)]
    struct MemoryStatus
    {
        public uint Length, Load;
        public ulong Total, Available, PageTotal, PageAvailable, VirtualTotal, VirtualAvailable, Extended;
    }

    [DllImport("kernel32.dll")]
    static extern bool GlobalMemoryStatusEx(ref MemoryStatus status);
}
