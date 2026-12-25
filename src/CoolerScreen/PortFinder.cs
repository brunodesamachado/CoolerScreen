using System.IO.Ports;
using Microsoft.Win32;

namespace CoolerScreen;

static class PortFinder
{
    static readonly string[] UsbIds = ["VID_1A86&PID_5722", "VID_1A86&PID_8040"];

    /// <summary>Acha a COM da tela pelo id USB, já que o número pode mudar.</summary>
    public static string? Find()
    {
        var present = SerialPort.GetPortNames().ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (string id in UsbIds)
        {
            using var device = Registry.LocalMachine.OpenSubKey($@"SYSTEM\CurrentControlSet\Enum\USB\{id}");
            foreach (string instance in device?.GetSubKeyNames() ?? [])
            {
                using var parameters = device!.OpenSubKey($@"{instance}\Device Parameters");
                if (parameters?.GetValue("PortName") is string port && present.Contains(port))
                    return port;
            }
        }
        return null;
    }
}
