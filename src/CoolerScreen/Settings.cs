using System.IO;
using System.Text.Json;

namespace CoolerScreen;

/// <summary>Preferências, em Documentos\CoolerScreen\config.json.</summary>
sealed class Settings
{
    public const string Original = "original";
    static readonly string File = Path.Combine(Path.GetDirectoryName(ThemeStore.Folder)!, "config.json");

    public int Brightness { get; set; } = 100;
    /// <summary>Minutos até a tela apagar quando o PC para de mandar dados.</summary>
    public int OffMinutes { get; set; } = 5;
    /// <summary>Tema que a pessoa escolheu: o arquivo dele, ou "original".</summary>
    public string ActiveTheme { get; set; } = Original;
    /// <summary>O que está gravado na tela; difere de ActiveTheme durante uma troca automática.</summary>
    public string OnScreen { get; set; } = "";

    public bool GameEnabled { get; set; }
    public string GameTheme { get; set; } = "";
    public string GamePrograms { get; set; } = "";
    public bool AlertEnabled { get; set; }
    public string AlertTheme { get; set; } = "";
    public int CpuLimit { get; set; } = 85;
    public int GpuLimit { get; set; } = 90;
    /// <summary>Apagar a tela ao desligar ou suspender o PC.</summary>
    public bool DarkOnShutdown { get; set; } = true;

    public static Settings Load()
    {
        try
        {
            var s = JsonSerializer.Deserialize<Settings>(System.IO.File.ReadAllText(File)) ?? new Settings();
            s.Brightness = Math.Clamp(s.Brightness, 0, 100);
            s.OffMinutes = Math.Clamp(s.OffMinutes, 0, 30);
            if (s.OnScreen.Length == 0) s.OnScreen = s.ActiveTheme;
            return s;
        }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) { return new Settings { OnScreen = Original }; }
    }

    public void Save()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(File)!);
        System.IO.File.WriteAllText(File, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
    }
}
