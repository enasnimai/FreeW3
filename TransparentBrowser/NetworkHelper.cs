using Microsoft.Win32;
using System.Diagnostics;
using System.IO;
using System.Net.NetworkInformation;
using System.Text;
using System.Text.Json;
using System.Windows;

namespace TransparentBrowser;

/// <summary>
/// Past Windows-netwerkinstellingen aan. De browser zelf draait zonder beheerdersrechten; hij start zichzelf kort
/// met verhoogde rechten (Windows vraagt dan toestemming) voor precies één wijziging.
/// </summary>
public static class NetworkHelper
{
    public const string ApplyArgument = "--network-apply";
    public const string BootArgument = "--network-boot";
    public const string ResetArgument = "--network-reset";
    public const string RepairArgument = "--network-repair";

    private const string AdapterClass = @"SYSTEM\CurrentControlSet\Control\Class\{4d36e972-e325-11ce-bfc1-08002be10318}";
    // De oude naam blijft hier staan, zodat een aangepast MAC-adres van een vorige versie altijd hersteld kan worden.
    private const string StateKey = @"SOFTWARE\TransparentBrowser";
    private const string TaskName = @"TransparentBrowser\RandomMac";

    // ---- Kant van de browser (gewone rechten) ----

    public static List<NetworkInterface> Adapters() => NetworkInterface.GetAllNetworkInterfaces()
        .Where(n => n.NetworkInterfaceType is NetworkInterfaceType.Ethernet or NetworkInterfaceType.Wireless80211
                    && n.Supports(NetworkInterfaceComponent.IPv4))
        .OrderByDescending(n => n.OperationalStatus == OperationalStatus.Up).ThenBy(n => n.Name).ToList();

    public static bool HasManualDns(string adapterId)
    {
        using var key = Registry.LocalMachine.OpenSubKey($@"SYSTEM\CurrentControlSet\Services\Tcpip\Parameters\Interfaces\{adapterId}");
        return key?.GetValue("NameServer") is string { Length: > 0 };
    }

    public static string? RandomMacAdapter()
    {
        using var key = Registry.LocalMachine.OpenSubKey(StateKey);
        return key?.GetValue("RandomMacAdapter") as string;
    }

    /// <summary>Een taak die als systeem draait, mag alleen naar een map wijzen waar gewone programma's niet kunnen schrijven.</summary>
    public static bool IsInstalled => Environment.ProcessPath is { } path && path.StartsWith(
        Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);

    /// <returns>true als de wijziging is uitgevoerd; false als ze mislukte of als je de Windows-vraag weigerde.</returns>
    public static async Task<bool> RequestAsync(NetworkChange change)
    {
        var data = Convert.ToBase64String(JsonSerializer.SerializeToUtf8Bytes(change));
        try
        {
            using var process = Process.Start(new ProcessStartInfo(Environment.ProcessPath!, $"{ApplyArgument} {data}")
            {
                UseShellExecute = true,
                Verb = "runas"
            })!;
            await process.WaitForExitAsync();
            return process.ExitCode == 0;
        }
        catch (System.ComponentModel.Win32Exception ex) when (ex.NativeErrorCode == 1223) // Geweigerd door de gebruiker.
        {
            return false;
        }
    }

    // ---- Kant met beheerdersrechten ----

    /// <returns>De afsluitcode, of null als dit een gewone start van de browser is.</returns>
    public static int? RunFromArguments(string[] args)
    {
        if (args.Length == 0) return null;
        try
        {
            switch (args[0])
            {
                case ApplyArgument when args.Length == 2:
                    Apply(JsonSerializer.Deserialize<NetworkChange>(Encoding.UTF8.GetString(Convert.FromBase64String(args[1])))!);
                    return 0;
                case BootArgument:
                    if (RandomMacAdapter() is { } adapter) SetMac(adapter, NetworkChange.RandomMac());
                    return 0;
                case RepairArgument: // Na een nieuwe installatie: de taak naar dit programma laten wijzen.
                    if (RandomMacAdapter() is not null && IsInstalled) CreateBootTask();
                    return 0;
                case ResetArgument:
                    Reset();
                    return 0;
                default:
                    return null;
            }
        }
        catch (Exception ex)
        {
            if (args[0] == ApplyArgument)
                MessageBox.Show(ex.Message, "Netwerkinstellingen niet aangepast", MessageBoxButton.OK, MessageBoxImage.Error);
            return 1;
        }
    }

    private static void Apply(NetworkChange change)
    {
        if (change.Validate() is { } problem) throw new InvalidDataException(problem);
        var adapter = Find(change.AdapterId) ?? throw new InvalidDataException("De netwerkadapter is niet gevonden.");
        var ipv4 = adapter.GetIPProperties().GetIPv4Properties();
        var index = ipv4.Index.ToString();
        // Eerst controleren, zodat er niets half aangepast wordt.
        if (change.Mac != MacMode.Keep || change.RandomMacAtBoot) OpenAdapterKey(change.AdapterId).Dispose();

        if (!change.Dhcp)
        {
            List<string> address = ["interface", "ipv4", "set", "address", $"name={index}", "source=static",
                $"address={change.Address}", $"mask={change.Mask}"];
            address.Add(change.Gateway.Length > 0 ? $"gateway={change.Gateway}" : "gateway=none");
            Run("netsh.exe", address);
        }
        else if (!ipv4.IsDhcpEnabled) Run("netsh.exe", ["interface", "ipv4", "set", "address", $"name={index}", "source=dhcp"]);

        if (!change.AutoDns)
        {
            Run("netsh.exe", ["interface", "ipv4", "set", "dnsservers", $"name={index}", "source=static",
                $"address={change.Dns1}", "register=primary", "validate=no"]);
            if (change.Dns2.Length > 0)
                Run("netsh.exe", ["interface", "ipv4", "add", "dnsservers", $"name={index}", $"address={change.Dns2}", "index=2", "validate=no"]);
        }
        else if (HasManualDns(change.AdapterId))
            Run("netsh.exe", ["interface", "ipv4", "set", "dnsservers", $"name={index}", "source=dhcp"]);

        SetRandomAtBoot(change.AdapterId, change.RandomMacAtBoot);
        var mac = change.Mac switch
        {
            MacMode.Random => NetworkChange.RandomMac(),
            MacMode.Fixed => NetworkChange.NormalizeMac(change.MacAddress),
            _ => null
        };
        if (change.Mac != MacMode.Keep) SetMac(change.AdapterId, mac);
    }

    private static void SetRandomAtBoot(string adapterId, bool enable)
    {
        var current = RandomMacAdapter();
        if (enable)
        {
            if (!IsInstalled) throw new InvalidOperationException("Een willekeurig MAC-adres bij het opstarten werkt alleen als de browser met de MSI geïnstalleerd is.");
            using (var key = Registry.LocalMachine.CreateSubKey(StateKey)) key.SetValue("RandomMacAdapter", adapterId);
            CreateBootTask();
        }
        else if (string.Equals(current, adapterId, StringComparison.OrdinalIgnoreCase)) RemoveBootTask();
    }

    /// <summary>Via XML, want een gewone schtasks-taak start niet op batterijvoeding. De programmamap is beschermd tegen andere programma's.</summary>
    private static void CreateBootTask()
    {
        var file = Path.Combine(AppContext.BaseDirectory, "RandomMac.xml");
        try
        {
            File.WriteAllText(file, BootTaskXml(Environment.ProcessPath!), Encoding.Unicode);
            Run("schtasks.exe", ["/Create", "/F", "/TN", TaskName, "/XML", file]);
        }
        finally { File.Delete(file); }
    }

    private static string BootTaskXml(string program) => $"""
        <?xml version="1.0" encoding="UTF-16"?>
        <Task version="1.2" xmlns="http://schemas.microsoft.com/windows/2004/02/mit/task">
          <Triggers><BootTrigger><Enabled>true</Enabled></BootTrigger></Triggers>
          <Principals><Principal id="System"><UserId>S-1-5-18</UserId><RunLevel>HighestAvailable</RunLevel></Principal></Principals>
          <Settings>
            <DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries>
            <StopIfGoingOnBatteries>false</StopIfGoingOnBatteries>
            <ExecutionTimeLimit>PT5M</ExecutionTimeLimit>
          </Settings>
          <Actions Context="System"><Exec>
            <Command>{System.Security.SecurityElement.Escape(program)}</Command>
            <Arguments>{BootArgument}</Arguments>
          </Exec></Actions>
        </Task>
        """;

    private static void RemoveBootTask()
    {
        Run("schtasks.exe", ["/Delete", "/F", "/TN", TaskName]);
        using var key = Registry.LocalMachine.OpenSubKey(StateKey, writable: true);
        key?.DeleteValue("RandomMacAdapter", throwOnMissingValue: false);
    }

    /// <returns>false als een aangepast MAC-adres niet hersteld kon worden; dan moet onze sleutel blijven staan.</returns>
    public static bool ResetAll()
    {
        try { Reset(); return true; }
        catch (Exception ex) when (ex is InvalidOperationException or InvalidDataException or IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception) { return false; }
    }

    /// <summary>Bij het verwijderen van de browser: taak weg en alle aangepaste MAC-adressen terug naar het origineel.</summary>
    private static void Reset()
    {
        if (RandomMacAdapter() is not null) RemoveBootTask();
        using var key = Registry.LocalMachine.OpenSubKey(StateKey);
        foreach (var id in key?.GetValue("ChangedMac") as string[] ?? []) SetMac(id, null);
    }

    /// <param name="mac">12 hexadecimale tekens, of null voor het originele adres van de fabrikant.</param>
    private static void SetMac(string adapterId, string? mac)
    {
        var adapter = Find(adapterId) ?? throw new InvalidDataException("De netwerkadapter is niet gevonden.");
        using (var key = OpenAdapterKey(adapterId))
        {
            if (mac is null) key.DeleteValue("NetworkAddress", throwOnMissingValue: false);
            else key.SetValue("NetworkAddress", mac, RegistryValueKind.String);
        }
        using (var state = Registry.LocalMachine.CreateSubKey(StateKey))
        {
            var changed = (state.GetValue("ChangedMac") as string[] ?? []).Where(id => id != adapterId);
            state.SetValue("ChangedMac", (mac is null ? changed : changed.Append(adapterId)).ToArray(), RegistryValueKind.MultiString);
        }

        // Het nieuwe adres geldt pas nadat de adapter opnieuw gestart is.
        try { Run("netsh.exe", ["interface", "set", "interface", $"name={adapter.Name}", "admin=disabled"]); }
        finally { Run("netsh.exe", ["interface", "set", "interface", $"name={adapter.Name}", "admin=enabled"]); }

        if (mac is null) return;
        for (int i = 0; i < 40; i++)
        {
            if (Find(adapterId)?.GetPhysicalAddress().ToString() == mac) return;
            Thread.Sleep(500);
        }
        throw new InvalidOperationException("Het stuurprogramma van deze netwerkadapter nam het nieuwe MAC-adres niet over.");
    }

    private static NetworkInterface? Find(string adapterId) => NetworkInterface.GetAllNetworkInterfaces()
        .FirstOrDefault(n => string.Equals(n.Id, adapterId, StringComparison.OrdinalIgnoreCase));

    private static RegistryKey OpenAdapterKey(string adapterId)
    {
        using var root = Registry.LocalMachine.OpenSubKey(AdapterClass)!;
        foreach (var name in root.GetSubKeyNames().Where(n => n.All(char.IsAsciiDigit)))
        {
            using var key = root.OpenSubKey(name);
            if (string.Equals(key?.GetValue("NetCfgInstanceId") as string, adapterId, StringComparison.OrdinalIgnoreCase))
                return root.OpenSubKey(name, writable: true)!;
        }
        throw new InvalidDataException("Deze netwerkadapter laat geen ander MAC-adres toe.");
    }

    private static void Run(string tool, IEnumerable<string> arguments)
    {
        var start = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, tool))
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true
        };
        foreach (var argument in arguments) start.ArgumentList.Add(argument);
        using var process = Process.Start(start)!;
        var output = process.StandardOutput.ReadToEnd().Trim();
        process.WaitForExit();
        if (process.ExitCode != 0) throw new InvalidOperationException($"{tool} meldde een fout: {output}");
    }
}
