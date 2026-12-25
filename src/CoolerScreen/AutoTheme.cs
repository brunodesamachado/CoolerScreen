using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace CoolerScreen;

enum AutoState { Normal, Game, Alert }

/// <summary>
/// Decide quando trocar de tema sozinho. Cada troca regrava a memória da tela e a reinicia,
/// então há espera entre trocas e um teto por dia.
/// </summary>
sealed class AutoTheme(Settings settings, Func<string, bool> exists)
{
    static readonly TimeSpan HotFor = TimeSpan.FromSeconds(15), CoolFor = TimeSpan.FromMinutes(3);
    static readonly TimeSpan BetweenWrites = TimeSpan.FromMinutes(5), BeforeAlert = TimeSpan.FromMinutes(1);
    const int CoolMargin = 10, MaxPerDay = 30;

    DateTime? _hotSince, _coolSince;
    DateTime _lastWrite = DateTime.MinValue, _day;
    int _today;
    bool _hot, _held;

    public AutoState State { get; private set; }

    /// <summary>Devolve o tema que deve ir para a tela agora, ou nulo se não há nada a fazer.</summary>
    public string? Decide(DateTime now, float? cpu, float? gpu, bool game)
    {
        UpdateHeat(now, cpu, gpu);
        var state = _hot && settings.AlertEnabled && exists(settings.AlertTheme) ? AutoState.Alert
            : game && settings.GameEnabled && exists(settings.GameTheme) ? AutoState.Game : AutoState.Normal;
        if (state != State) { State = state; _held = false; }

        string target = state switch { AutoState.Alert => settings.AlertTheme, AutoState.Game => settings.GameTheme, _ => settings.ActiveTheme };
        if (_held || !exists(target) || string.Equals(target, settings.OnScreen, StringComparison.OrdinalIgnoreCase)) return null;
        if (now - _lastWrite < (state == AutoState.Alert ? BeforeAlert : BetweenWrites)) return null;
        if (_day == now.Date && _today >= MaxPerDay) return null;
        return target;
    }

    /// <summary>Conta uma gravação, ou tentativa. Se foi a pessoa que enviou, a escolha dela vale até a situação mudar.</summary>
    public void Wrote(DateTime now, bool manual)
    {
        _lastWrite = now;
        if (manual) { _held = State != AutoState.Normal; return; }
        if (_day != now.Date) (_day, _today) = (now.Date, 0);
        _today++;
    }

    void UpdateHeat(DateTime now, float? cpu, float? gpu)
    {
        if (cpu >= settings.CpuLimit || gpu >= settings.GpuLimit) _hotSince ??= now; else _hotSince = null;
        if (!_hot && now - _hotSince >= HotFor) _hot = true;

        // Só volta quando esfria com folga, para não ficar indo e vindo perto do limite.
        bool cool = !(cpu > settings.CpuLimit - CoolMargin) && !(gpu > settings.GpuLimit - CoolMargin);
        if (_hot && cool) _coolSince ??= now; else _coolSince = null;
        if (now - _coolSince >= CoolFor) { _hot = false; _coolSince = null; }
    }
}

/// <summary>Percebe um jogo pelo programa que está na frente e o acompanha até ele fechar.</summary>
sealed class GameWatcher
{
    static readonly string[] Folders =
        [@"\steamapps\common\", @"\Epic Games\", @"\XboxGames\", @"\GOG Galaxy\Games\", @"\GOG Games\", @"\Riot Games\", @"\Ubisoft Game Launcher\games\", @"\EA Games\", @"\Rockstar Games\"];
    static readonly string[] NotGames = [@"\launcher", "wallpaper_engine", @"\SteamVR\", "Riot Client", "EpicGamesLauncher"];
    int _game;

    public bool Running(string programs)
    {
        if (_game != 0 && PathOf(_game) is { } current && IsGame(current, programs)) return true;
        _game = 0;
        GetWindowThreadProcessId(GetForegroundWindow(), out int process);
        if (process != 0 && PathOf(process) is { } path && IsGame(path, programs)) _game = process;
        return _game != 0;
    }

    /// <param name="programs">Nomes extras separados por vírgula, como "jogo.exe, outro".</param>
    public static bool IsGame(string path, string programs)
    {
        string name = Path.GetFileNameWithoutExtension(path);
        if (programs.Split([',', ';', '\n'], StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .Any(p => string.Equals(p.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? p[..^4] : p, name, StringComparison.OrdinalIgnoreCase))) return true;
        return Folders.Any(f => path.Contains(f, StringComparison.OrdinalIgnoreCase))
            && !NotGames.Any(n => path.Contains(n, StringComparison.OrdinalIgnoreCase));
    }

    static string? PathOf(int process)
    {
        const int limitedInformation = 0x1000; // o mínimo, para não incomodar antitrapaça
        nint handle = OpenProcess(limitedInformation, false, process);
        if (handle == 0) return null;
        try
        {
            if (GetExitCodeProcess(handle, out int code) && code != 259) return null; // 259 = ainda rodando
            var text = new StringBuilder(1024);
            int size = text.Capacity;
            return QueryFullProcessImageName(handle, 0, text, ref size) ? text.ToString() : null;
        }
        finally { CloseHandle(handle); }
    }

    [DllImport("user32.dll")] static extern nint GetForegroundWindow();
    [DllImport("user32.dll")] static extern int GetWindowThreadProcessId(nint window, out int process);
    [DllImport("kernel32.dll")] static extern nint OpenProcess(int access, bool inherit, int process);
    [DllImport("kernel32.dll")] static extern bool GetExitCodeProcess(nint process, out int code);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern bool QueryFullProcessImageName(nint process, int flags, StringBuilder name, ref int size);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(nint handle);
}
