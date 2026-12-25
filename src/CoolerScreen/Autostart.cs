using System.Diagnostics;
using System.IO;
using System.Security;
using System.Security.Principal;

namespace CoolerScreen;

/// <summary>
/// Início automático por tarefa agendada no logon. A chave Run do registro não serve bem
/// para programas que pedem administrador, que é o problema do software original.
/// </summary>
static class Autostart
{
    const string TaskName = "CoolerScreen";

    public static bool Enabled => Schtasks("/Query", "/TN", TaskName).Code == 0;

    public static void Enable()
    {
        string user = SecurityElement.Escape(WindowsIdentity.GetCurrent().Name);
        string exe = SecurityElement.Escape(Environment.ProcessPath!);
        string xml = $"""
            <?xml version="1.0" encoding="UTF-16"?>
            <Task version="1.2" xmlns="http://schemas.microsoft.com/windows/2004/02/mit/task">
              <Triggers><LogonTrigger><Enabled>true</Enabled><UserId>{user}</UserId></LogonTrigger></Triggers>
              <Principals><Principal id="Author"><UserId>{user}</UserId><LogonType>InteractiveToken</LogonType><RunLevel>HighestAvailable</RunLevel></Principal></Principals>
              <Settings>
                <MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy>
                <DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries>
                <StopIfGoingOnBatteries>false</StopIfGoingOnBatteries>
                <ExecutionTimeLimit>PT0S</ExecutionTimeLimit>
                <RestartOnFailure><Interval>PT1M</Interval><Count>3</Count></RestartOnFailure>
              </Settings>
              <Actions Context="Author"><Exec><Command>{exe}</Command><Arguments>--tray</Arguments></Exec></Actions>
            </Task>
            """;
        string file = Path.GetTempFileName();
        try
        {
            File.WriteAllText(file, xml, System.Text.Encoding.Unicode);
            var (code, output) = Schtasks("/Create", "/F", "/TN", TaskName, "/XML", file);
            if (code != 0) throw new InvalidOperationException(output);
        }
        finally { File.Delete(file); }
    }

    public static void Disable()
    {
        var (code, output) = Schtasks("/Delete", "/F", "/TN", TaskName);
        if (code != 0) throw new InvalidOperationException(output);
    }

    static (int Code, string Output) Schtasks(params string[] arguments)
    {
        var info = new ProcessStartInfo("schtasks.exe", arguments)
        {
            CreateNoWindow = true, UseShellExecute = false,
            RedirectStandardError = true, RedirectStandardOutput = true,
        };
        using var process = Process.Start(info)!;
        var error = process.StandardError.ReadToEndAsync();
        string output = process.StandardOutput.ReadToEnd() + error.Result;
        process.WaitForExit();
        return (process.ExitCode, output.Trim());
    }
}
