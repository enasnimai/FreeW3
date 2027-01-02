using System.IO;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;

namespace TransparentBrowser;

/// <summary>Eén FreeW3 per gebruiker: een tweede start geeft zijn link door aan het venster dat al open is.</summary>
public sealed class SingleInstance : IDisposable
{
    private static readonly string Name = $"FreeW3-{WindowsIdentity.GetCurrent().User?.Value}-{System.Diagnostics.Process.GetCurrentProcess().SessionId}";
    private readonly CancellationTokenSource _stop = new();
    private Mutex? _mutex;

    /// <summary>Luistert niet en houdt niemand tegen.</summary>
    public static SingleInstance None => new();

    /// <returns>null: het open venster heeft de vraag overgenomen en dit programma mag stoppen.</returns>
    public static SingleInstance? Claim(string? url)
    {
        // Sluit de vorige net af, dan wachten we tot die weg is.
        for (int i = 0; i < 40; i++)
        {
            var mutex = new Mutex(false, @"Local\" + Name, out bool first);
            if (first) return new SingleInstance { _mutex = mutex };
            mutex.Dispose();
            if (Send(url ?? "")) return null;
            Thread.Sleep(250);
        }
        return new SingleInstance(); // Het andere venster antwoordt niet: liever een tweede venster dan geen.
    }

    private static bool Send(string text)
    {
        try
        {
            using var pipe = new NamedPipeClientStream(".", Name, PipeDirection.InOut, PipeOptions.CurrentUserOnly);
            pipe.Connect(500);
            AllowSetForegroundWindow(-1); // Anders mag het open venster zichzelf niet naar voren halen.
            using var writer = new StreamWriter(pipe, new UTF8Encoding(false), 1024, leaveOpen: true) { AutoFlush = true };
            writer.WriteLine(text);
            using var reader = new StreamReader(pipe, Encoding.UTF8, false, 1024, leaveOpen: true);
            return reader.ReadLine() == "ok";
        }
        catch (Exception ex) when (ex is IOException or TimeoutException or UnauthorizedAccessException or ObjectDisposedException) { return false; }
    }

    /// <summary>Luistert naar volgende starts. accept geeft false als het venster aan het sluiten is.</summary>
    public async void Listen(Func<string, bool> accept)
    {
        if (_mutex is null) return;
        while (!_stop.IsCancellationRequested)
        {
            try
            {
                await using var pipe = new NamedPipeServerStream(Name, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.CurrentUserOnly | PipeOptions.Asynchronous);
                await pipe.WaitForConnectionAsync(_stop.Token);
                using var limit = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token);
                limit.CancelAfter(3000);
                using var reader = new StreamReader(pipe, Encoding.UTF8, false, 1024, leaveOpen: true);
                var line = await reader.ReadLineAsync(limit.Token) ?? "";
                await using var writer = new StreamWriter(pipe, new UTF8Encoding(false), 1024, leaveOpen: true);
                await writer.WriteLineAsync(accept(line) ? "ok" : "nee");
                await writer.FlushAsync(limit.Token);
                pipe.WaitForPipeDrain();
            }
            catch (OperationCanceledException) { }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { await Task.Delay(200); }
        }
    }

    public void Dispose()
    {
        _stop.Cancel();
        _mutex?.Dispose();
        _mutex = null;
    }

    [DllImport("user32.dll")] private static extern bool AllowSetForegroundWindow(int processId);
}
