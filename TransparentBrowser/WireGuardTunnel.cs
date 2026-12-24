using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;

namespace TransparentBrowser;

/// <summary>
/// Start wireproxy: WireGuard volledig in een gewoon proces, met een SOCKS5-poort op 127.0.0.1.
/// Er komt geen netwerkadapter bij en er zijn geen beheerdersrechten nodig, dus enkel deze browser gebruikt de VPN.
/// </summary>
public sealed class WireGuardTunnel : IDisposable
{
    private readonly Process _process;
    private readonly string _config;
    private readonly IntPtr _job;

    public VpnRoute Route { get; }
    public event Action? Stopped;

    private WireGuardTunnel(Process process, string config, IntPtr job, VpnRoute route) =>
        (_process, _config, _job, Route) = (process, config, job, route);

    public static async Task<WireGuardTunnel> StartAsync(string executable, string wireGuardConfig, string folder)
    {
        if (!File.Exists(executable)) throw new FileNotFoundException("wireproxy.exe ontbreekt naast de browser.", executable);
        if (VpnRoute.ValidateWireGuard(wireGuardConfig) is { } problem) throw new InvalidDataException(problem);

        int port;
        using (var probe = new TcpListener(IPAddress.Loopback, 0))
        {
            probe.Start();
            port = ((IPEndPoint)probe.LocalEndpoint).Port;
        }
        // Verwijst naar het originele bestand, zodat de privésleutel niet gekopieerd wordt.
        Directory.CreateDirectory(folder);
        var config = Path.Combine(folder, "wireproxy.conf");
        await File.WriteAllTextAsync(config,
            $"WGConfig = {Path.GetFullPath(wireGuardConfig)}\n\n[Socks5]\nBindAddress = 127.0.0.1:{port}\n");

        var process = new Process
        {
            StartInfo = new ProcessStartInfo(executable) { UseShellExecute = false, CreateNoWindow = true, ArgumentList = { "-s", "-c", config } },
            EnableRaisingEvents = true
        };
        process.Start();
        var tunnel = new WireGuardTunnel(process, config, TieToThisProcess(process), new VpnRoute("socks5", "127.0.0.1", port));
        try
        {
            for (var deadline = DateTime.UtcNow.AddSeconds(10); ;)
            {
                if (process.HasExited) throw new InvalidOperationException("WireGuard kon niet starten. Controleer het configuratiebestand.");
                try
                {
                    using var client = new TcpClient();
                    await client.ConnectAsync(IPAddress.Loopback, port);
                    break;
                }
                catch (SocketException) when (DateTime.UtcNow < deadline) { await Task.Delay(150); }
            }
        }
        catch
        {
            tunnel.Dispose();
            throw;
        }
        process.Exited += (_, _) => tunnel.Stopped?.Invoke();
        return tunnel;
    }

    public void Dispose()
    {
        Stopped = null;
        try { if (!_process.HasExited) _process.Kill(); } catch (InvalidOperationException) { }
        _process.Dispose();
        if (_job != IntPtr.Zero) CloseHandle(_job);
        try { File.Delete(_config); } catch (IOException) { }
    }

    // Een job-object zorgt dat wireproxy ook stopt als de browser crasht.
    private static IntPtr TieToThisProcess(Process process)
    {
        var job = CreateJobObject(IntPtr.Zero, null);
        if (job == IntPtr.Zero) return job;
        var info = new ExtendedLimits { LimitFlags = 0x2000 }; // JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE
        SetInformationJobObject(job, 9, ref info, Marshal.SizeOf<ExtendedLimits>());
        AssignProcessToJobObject(job, process.Handle);
        return job;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ExtendedLimits
    {
        public long PerProcessUserTimeLimit, PerJobUserTimeLimit;
        public uint LimitFlags;
        public UIntPtr MinimumWorkingSetSize, MaximumWorkingSetSize;
        public uint ActiveProcessLimit;
        public UIntPtr Affinity;
        public uint PriorityClass, SchedulingClass;
        public ulong ReadOperations, WriteOperations, OtherOperations, ReadBytes, WriteBytes, OtherBytes;
        public UIntPtr ProcessMemoryLimit, JobMemoryLimit, PeakProcessMemoryUsed, PeakJobMemoryUsed;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr CreateJobObject(IntPtr security, string? name);
    [DllImport("kernel32.dll")] private static extern bool SetInformationJobObject(IntPtr job, int infoClass, ref ExtendedLimits info, int length);
    [DllImport("kernel32.dll")] private static extern bool AssignProcessToJobObject(IntPtr job, IntPtr process);
    [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr handle);
}
