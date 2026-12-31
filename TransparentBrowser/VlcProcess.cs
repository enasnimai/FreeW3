using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;

namespace TransparentBrowser;

public sealed record VlcTrack(int Id, string Name);
public sealed record VlcState(string State, long Time, long Length, List<VlcTrack> Audio, int AudioNow, List<VlcTrack> Subtitles, int SubtitleNow, int Width = 0, int Height = 0);

/// <summary>Eén beeld, zoals het in de film zit: 4 bytes per punt, blauw groen rood.</summary>
public sealed record VlcPicture(int Width, int Height, byte[] Pixels);

/// <summary>
/// VLC draait in een apart proces, want codecs zijn een geliefd doelwit: een besmette video zit dan niet in het proces dat je sleutels kent.
/// De inhoud gaat stuk voor stuk door een pijp en komt nooit leesbaar op schijf.
/// </summary>
internal static class Frames
{
    // Elk pakket: soort (1 byte), lengte (4), inhoud. Kind naar FreeW3: R = lees, S = toestand, P = stuk van een schermafbeelding. FreeW3 naar kind: D = inhoud, C = opdracht.
    public static void Write(Stream stream, char kind, ReadOnlySpan<byte> data)
    {
        var packet = new byte[5 + data.Length];
        packet[0] = (byte)kind;
        BinaryPrimitives.WriteInt32LittleEndian(packet.AsSpan(1), data.Length);
        data.CopyTo(packet.AsSpan(5));
        lock (stream) { stream.Write(packet); stream.Flush(); }
    }

    public static (char Kind, byte[] Data)? Read(Stream stream)
    {
        var head = new byte[5];
        if (stream.ReadAtLeast(head, 5, false) < 5) return null;
        int length = BinaryPrimitives.ReadInt32LittleEndian(head.AsSpan(1));
        if (length is < 0 or > 4 << 20) throw new InvalidDataException("Unexpected package.");
        var data = new byte[length];
        stream.ReadExactly(data);
        return ((char)head[0], data);
    }
}

/// <summary>De kant van FreeW3.</summary>
public sealed class VlcPlayer : IDisposable
{
    private readonly Process _process;
    private readonly Stream _media;
    private bool _disposed;
    public event Action<VlcState>? Changed;
    public event Action? Exited;
    public event Action<VlcPicture?>? Pictured; // null: het lukte niet.
    private VlcPicture? _picture;

    public VlcPlayer(string folder, nint window, Stream media)
    {
        _media = media;
        _process = Process.Start(new ProcessStartInfo(Environment.ProcessPath!, [.. Before, VlcChild.Argument, window.ToString(CultureInfo.InvariantCulture), folder, media.Length.ToString(CultureInfo.InvariantCulture)])
            { UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true, RedirectStandardOutput = true, WorkingDirectory = folder })!;
        new Thread(Listen) { IsBackground = true, Name = "VLC" }.Start();
    }

    /// <summary>Alleen voor de tests: daar is dit programma geen exe.</summary>
    internal static string[] Before { get; set; } = [];

    /// <summary>Geeft het gevraagde stuk: plaats (8 bytes) en lengte (4).</summary>
    internal static void Answer(byte[] ask, Stream media, Stream to)
    {
        long offset = BinaryPrimitives.ReadInt64LittleEndian(ask);
        var part = new byte[Math.Clamp(BinaryPrimitives.ReadInt32LittleEndian(ask.AsSpan(8)), 0, 1 << 20)];
        int read = 0;
        if (offset >= 0 && offset < media.Length) { media.Position = offset; read = media.ReadAtLeast(part, part.Length, false); }
        Frames.Write(to, 'D', part.AsSpan(0, read));
    }

    private void Listen()
    {
        var from = _process.StandardOutput.BaseStream;
        var to = _process.StandardInput.BaseStream;
        try
        {
            while (Frames.Read(from) is { } frame)
            {
                if (frame.Kind == 'R' && frame.Data.Length == 12)
                    Answer(frame.Data, _media, to);
                else if (frame.Kind == 'P') Take(frame.Data);
                else if (frame.Kind == 'S' && JsonSerializer.Deserialize<VlcState>(frame.Data) is { } state) Changed?.Invoke(state);
            }
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or ObjectDisposedException or JsonException or InvalidOperationException) { }
        if (!_disposed) Exited?.Invoke();
    }

    /// <summary>Een groot beeld komt in stukken: breedte, hoogte, plaats, inhoud. Zonder inhoud is het mislukt.</summary>
    private void Take(byte[] data)
    {
        int At(int i) => BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(i));
        if (data.Length < 12) return;
        var (width, height, place) = (At(0), At(4), At(8));
        if (data.Length == 12 || width is < 1 or > VlcChild.Widest || height is < 1 or > VlcChild.Widest) { _picture = null; Pictured?.Invoke(null); return; }
        if (place == 0) _picture = new(width, height, new byte[width * height * 4]);
        if (_picture is not { } picture || place < 0 || place + data.Length - 12 > picture.Pixels.Length) return;
        data.AsSpan(12).CopyTo(picture.Pixels.AsSpan(place));
        if (place + data.Length - 12 < picture.Pixels.Length) return;
        _picture = null;
        Pictured?.Invoke(picture);
    }

    public void Send(string command)
    {
        try { Frames.Write(_process.StandardInput.BaseStream, 'C', Encoding.UTF8.GetBytes(command)); }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException or InvalidOperationException) { }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        Send("stop");
        Task.Run(() =>
        {
            try { if (!_process.WaitForExit(2000)) _process.Kill(); } catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception) { }
            _process.Dispose();
            _media.Dispose();
        });
    }
}

/// <summary>Bewaart een stuk van een film, van en tot in milliseconden, zonder het te hercoderen.</summary>
public static class VlcCut
{
    /// <param name="take">Krijgt de uitvoer terwijl VLC ze maakt. Is die niet volledig, dan eindigt het lezen met een fout, zodat er nooit een half stuk bewaard blijft.</param>
    public static async Task<T> RunAsync<T>(string folder, Stream media, long from, long to, string mux, Func<Stream, Task<T>> take, CancellationToken stop)
    {
        using var asks = new AnonymousPipeServerStream(PipeDirection.In, HandleInheritability.Inheritable);
        static string Seconds(long ms) => (ms / 1000.0).ToString(CultureInfo.InvariantCulture);
        using var process = Process.Start(new ProcessStartInfo(Environment.ProcessPath!, [.. VlcPlayer.Before, VlcChild.CutArgument, folder, media.Length.ToString(CultureInfo.InvariantCulture), Seconds(from), Seconds(to), mux, asks.GetClientHandleAsString()])
            { UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true, RedirectStandardOutput = true, WorkingDirectory = folder })!;
        asks.DisposeLocalCopyOfClientHandle();
        using var kill = stop.Register(() => { try { process.Kill(); } catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception) { } });
        var answer = Task.Run(() =>
        {
            try { while (Frames.Read(asks) is { Kind: 'R', Data.Length: 12 } frame) VlcPlayer.Answer(frame.Data, media, process.StandardInput.BaseStream); }
            catch (Exception ex) when (ex is IOException or InvalidDataException or ObjectDisposedException) { } // Het andere proces is klaar.
        }, CancellationToken.None);
        try
        {
            return await take(new CutOutput(process, stop));
        }
        finally
        {
            try { if (!process.HasExited) process.Kill(); } catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception) { }
            await answer;
        }
    }
}

/// <summary>De uitvoer van het knippen. Het einde telt pas als VLC zelf netjes klaar is en er echt beeld of geluid in zit.</summary>
file sealed class CutOutput(Process process, CancellationToken stop) : Stream
{
    private const int HeadersOnly = 1_500; // Zoveel schrijft VLC ook als er niets in het formaat past.
    private readonly Stream _from = process.StandardOutput.BaseStream;
    private long _total;

    private int Seen(int count)
    {
        stop.ThrowIfCancellationRequested();
        if (count > 0) { _total += count; return count; }
        process.WaitForExit();
        stop.ThrowIfCancellationRequested();
        if (process.ExitCode != 0 || _total <= HeadersOnly) throw new IOException("VLC cannot save this part.");
        return 0;
    }

    public override int Read(byte[] buffer, int offset, int count) => count == 0 ? 0 : Seen(_from.Read(buffer, offset, count));
    public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancel = default) => buffer.Length == 0 ? 0 : Seen(await _from.ReadAsync(buffer, cancel));
    public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancel) => ReadAsync(buffer.AsMemory(offset, count), cancel).AsTask();
    public override bool CanRead => true;
    public override bool CanSeek => false;
    public override bool CanWrite => false;
    public override long Length => throw new NotSupportedException();
    public override long Position { get => _total; set => throw new NotSupportedException(); }
    public override void Flush() { }
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();
    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
}

/// <summary>De kant van het aparte proces: alleen libvlc, geen instellingen, geen sleutels.</summary>
public static class VlcChild
{
    public const string Argument = "--speler", CutArgument = "--knip";
    public const int Widest = 8192;
    private static Stream _in = Stream.Null, _out = Stream.Null;
    private static readonly BlockingCollection<byte[]> Answers = new();
    private static long _size;
    private static readonly object Reading = new();
    private static readonly Dictionary<nint, long> Places = new(); // Elke lezer heeft zijn eigen plaats in het bestand.
    private static nint _readers;
    // Blijven leven zolang het proces leeft: VLC roept ze op.
    private static readonly OpenCallback OpenIt = Open;
    private static readonly ReadCallback ReadIt = Read;
    private static readonly SeekCallback SeekIt = Seek;
    private static readonly CloseCallback CloseIt = data => { lock (Reading) Places.Remove(data); };

    public static int? RunFromArguments(string[] args)
    {
        if (args is [CutArgument, var home, var length, var from, var to, var mux, var pipe] && long.TryParse(length, out _size)) return Cut(home, from, to, mux, pipe);
        if (args is not [Argument, var window, var folder, var size] || !long.TryParse(window, out long handle) || !long.TryParse(size, out _size)) return null;
        (_in, _out) = (Console.OpenStandardInput(), Console.OpenStandardOutput());
        if (!Load(folder)) return 3;
        string[] options = ["--no-video-title-show", "--no-metadata-network-access", "--no-osd", "--no-snapshot-preview", "--no-stats", "--no-sub-autodetect-file", "--quiet"];
        var vlc = libvlc_new(options.Length, options);
        if (vlc == 0) return 4;
        var commands = new BlockingCollection<string>();
        Listen(commands);
        var media = Media(vlc);
        var player = libvlc_media_player_new_from_media(media);
        if (handle != 0) libvlc_media_player_set_hwnd(player, (nint)handle);
        libvlc_video_set_mouse_input(player, 0); // Klikken en toetsen blijven bij FreeW3.
        libvlc_video_set_key_input(player, 0);
        libvlc_media_player_play(player);
        new Play(vlc, media, player).Run(commands);
        return 0;
    }

    private static bool Load(string folder)
    {
        nint library;
        if (OperatingSystem.IsWindows())
        {
            SetDllDirectory(folder);
            if (!NativeLibrary.TryLoad(Path.Combine(folder, "libvlccore.dll"), out _) || !NativeLibrary.TryLoad(Path.Combine(folder, "libvlc.dll"), out library)) return false;
        }
        else if (!NativeLibrary.TryLoad("libvlc.so.5", out library)) return false; // Alleen voor de tests.
        NativeLibrary.SetDllImportResolver(typeof(VlcChild).Assembly, (name, _, _) => name == "libvlc" ? library : 0);
        return true;
    }

    private static void Listen(BlockingCollection<string>? commands) => new Thread(() =>
    {
        try { while (Frames.Read(_in) is { } frame) if (frame.Kind == 'D') Answers.Add(frame.Data); else if (frame.Kind == 'C') commands?.Add(Encoding.UTF8.GetString(frame.Data)); }
        catch (Exception ex) when (ex is IOException or InvalidDataException) { }
        Environment.Exit(0); // FreeW3 is weg.
    }) { IsBackground = true }.Start();

    /// <summary>
    /// Een stuk van de film bewaren, zonder opnieuw te coderen. VLC schrijft het naar de uitvoer van dit proces en FreeW3 versleutelt het meteen;
    /// de vragen om het volgende stuk gaan daarom langs een aparte pijp.
    /// </summary>
    private static int Cut(string folder, string from, string to, string mux, string pipe)
    {
        if (mux is not ("ts" or "mkv") || !double.TryParse(from, CultureInfo.InvariantCulture, out _) || !double.TryParse(to, CultureInfo.InvariantCulture, out _)) return 2;
        _in = Console.OpenStandardInput();
        _out = new AnonymousPipeClientStream(PipeDirection.Out, pipe);
        if (!Load(folder)) return 3;
        string[] options = ["--no-metadata-network-access", "--no-sub-autodetect-file", "--no-stats", "--quiet", "--intf=dummy", "--vout=dummy", "--aout=dummy"];
        var vlc = libvlc_new(options.Length, options);
        if (vlc == 0) return 4;
        Listen(null);
        var media = Media(vlc);
        foreach (var option in (string[])[$":start-time={from}", $":stop-time={to}", $":sout=#std{{access=file,mux={(mux == "ts" ? "ts" : "avformat{mux=matroska}")},dst=-}}", ":sout-all", ":no-sout-spu"]) libvlc_media_add_option(media, option);
        var player = libvlc_media_player_new_from_media(media);
        libvlc_media_player_play(player);
        for (int state; (state = libvlc_media_player_get_state(player)) is not (5 or 6);) { if (state == 7) return 5; Thread.Sleep(50); }
        libvlc_media_player_stop(player); // Schrijft ook het einde weg.
        libvlc_media_player_release(player);
        return 0;
    }

    /// <summary>De film die speelt, met alles wat je eraan kan draaien.</summary>
    private sealed class Play(nint vlc, nint media, nint player)
    {
        private List<SubtitleLine> _lines = [];
        private string _shown = "";
        private bool _own; // Het eigen ondertitelbestand staat aan.
        private long _late, _from = -1, _to = -1, _jump = -1, _length;
        private bool _hold; // Na de sprong meteen op pauze.
        private long _lastTime = -1, _lastTicks;
        private (int Width, int Height) _size;

        public void Run(BlockingCollection<string> commands)
        {
            long told = 0;
            while (true)
            {
                bool close = _lines.Count > 0 || _to > 0;
                if (commands.TryTake(out var command, close ? 40 : 300)) { var parts = command.Split(' ', 2); Do(parts[0], parts.Length > 1 ? parts[1] : ""); }
                long now = Now();
                int state = libvlc_media_player_get_state(player);
                if (_jump >= 0 && state == 3)
                {
                    libvlc_media_player_set_time(player, _jump);
                    if (_hold) libvlc_media_player_next_frame(player); // Toont dat beeld en zet op pauze.
                    (_jump, _lastTime, now, _hold) = (-1, -1, 0, false);
                }
                _length = Math.Max(_length, libvlc_media_player_get_length(player)); // Op het einde weet VLC de lengte soms niet meer.
                if (_to > 0 && state is 3 or 5 or 6 && (now >= _to || state is 5 or 6))
                {
                    if (state is 5 or 6) Again(_from);
                    else libvlc_media_player_set_time(player, _from);
                    _lastTime = -1;
                }
                if (_own && _lines.Count > 0) Write(Subtitles.At(_lines, now - _late));
                if (command is null && Environment.TickCount64 - told < 280) continue;
                told = Environment.TickCount64;
                if (_size.Width == 0) _size = Size();
                Frames.Write(_out, 'S', JsonSerializer.SerializeToUtf8Bytes(new VlcState(state switch { 1 or 2 => "laden", 3 => "speelt", 4 => "pauze", 5 or 6 => "klaar", 7 => "fout", _ => "" },
                    Math.Max(0, libvlc_media_player_get_time(player)), _length,
                    Tracks(libvlc_audio_get_track_description(player)), libvlc_audio_get_track(player), Tracks(libvlc_video_get_spu_description(player)), libvlc_video_get_spu(player), _size.Width, _size.Height)));
            }
        }

        /// <summary>VLC vernieuwt zijn tijd maar enkele keren per seconde; daartussen tellen we zelf verder.</summary>
        private long Now()
        {
            long time = libvlc_media_player_get_time(player), ticks = Environment.TickCount64;
            if (time != _lastTime) { (_lastTime, _lastTicks) = (time, ticks); return time; }
            return libvlc_media_player_get_state(player) == 3 ? time + Math.Min(1000, (long)((ticks - _lastTicks) * libvlc_media_player_get_rate(player))) : time;
        }

        private bool Ended => libvlc_media_player_get_state(player) is 5 or 6;

        /// <summary>Na het einde luistert VLC nergens meer naar: dan opnieuw starten, en springen zodra hij weer speelt.</summary>
        private void Again(long to, bool hold = false)
        {
            libvlc_media_player_stop(player);
            libvlc_media_player_play(player);
            (_jump, _hold, _lastTime) = (Math.Clamp(to, 0, Math.Max(0, _length - 200)), hold, -1);
        }

        private void Do(string name, string text)
        {
            long value = long.TryParse(text, CultureInfo.InvariantCulture, out long n) ? n : 0;
            float[] Values() => text.Split(' ').Select(v => float.TryParse(v, CultureInfo.InvariantCulture, out float f) ? f : 0).ToArray();
            switch (name)
            {
                case "play": if (libvlc_media_player_get_state(player) is 5 or 6) libvlc_media_player_stop(player); libvlc_media_player_play(player); break;
                case "pause": libvlc_media_player_set_pause(player, 1); break;
                case "time": if (_jump >= 0) _jump = value; else if (Ended) Again(value); else libvlc_media_player_set_time(player, value); _lastTime = -1; break;
                case "volume": libvlc_audio_set_volume(player, (int)Math.Clamp(value, 0, 200)); break;
                case "audio": libvlc_audio_set_track(player, (int)value); break;
                case "subtitle": libvlc_video_set_spu(player, (int)value); break;
                case "rate": libvlc_media_player_set_rate(player, Math.Clamp(value, 25, 400) / 100f); break;
                case "frame": libvlc_media_player_next_frame(player); break; // Zet ook op pauze.
                case "audiolate": libvlc_audio_set_delay(player, value * 1000); break;
                case "textlate": _late = value; libvlc_video_set_spu_delay(player, value * 1000); break;
                case "aspect": libvlc_video_set_aspect_ratio(player, text.Length == 0 ? null : text); Redraw(); break;
                case "crop": libvlc_video_set_crop_geometry(player, text.Length == 0 ? null : text); Redraw(); break;
                case "repeat": var points = Values(); (_from, _to) = points.Length == 2 && points[1] > points[0] ? ((long)points[0], (long)points[1]) : (-1, -1); break;
                case "light": // Helderheid, contrast, kleur en gamma, in procent.
                    var light = Values();
                    if (light.Length != 4) break;
                    libvlc_video_set_adjust_int(player, 0, light.Any(v => v != 100) ? 1 : 0);
                    foreach (var (option, amount) in new[] { (2u, light[0]), (1u, light[1]), (4u, light[2]), (5u, light[3]) }) libvlc_video_set_adjust_float(player, option, amount / 100);
                    Redraw();
                    break;
                case "equalizer": // Voorversterking en de tien banden, in dB.
                    var bands = Values();
                    if (bands.Length != 11) { libvlc_media_player_set_equalizer(player, 0); break; }
                    var equalizer = libvlc_audio_equalizer_new();
                    libvlc_audio_equalizer_set_preamp(equalizer, bands[0]);
                    for (uint i = 0; i < 10; i++) libvlc_audio_equalizer_set_amp_at_index(equalizer, bands[i + 1], i);
                    libvlc_media_player_set_equalizer(player, equalizer);
                    libvlc_audio_equalizer_release(equalizer);
                    break;
                case "lines":
                    _lines = text.Length == 0 ? [] : JsonSerializer.Deserialize<List<SubtitleLine>>(text) ?? [];
                    Write("");
                    break;
                case "own": _own = value == 1; Write(""); break;
                case "picture": Picture(Now()); break;
                case "stop": Environment.Exit(0); break;
            }
        }

        /// <summary>Het laatste beeld blijft na het einde staan zoals het was; met een andere vorm zou het vak dan niet meer kloppen.</summary>
        private void Redraw() { if (Ended && _jump < 0 && _size.Width > 0) Again(_length - 400, hold: true); }

        private void Write(string text)
        {
            if (text == _shown) return;
            _shown = text;
            libvlc_video_set_marquee_int(player, 0, 1);
            libvlc_video_set_marquee_int(player, 4, 8); // Onderaan in het midden.
            libvlc_video_set_marquee_int(player, 6, Math.Max(14, _size.Height / 17));
            libvlc_video_set_marquee_int(player, 9, Math.Max(8, _size.Height / 25));
            libvlc_video_set_marquee_int(player, 7, 0);
            libvlc_video_set_marquee_string(player, 1, text.Replace("%", "%%")); // Anders leest VLC het als een klok.
        }

        /// <summary>De afmetingen zoals je de film ziet, dus met punten die niet vierkant zijn en een gsm-film die rechtop staat.</summary>
        private (int, int) Size()
        {
            if (libvlc_media_player_get_state(player) is not (3 or 4)) return default;
            uint count = libvlc_media_tracks_get(media, out var list);
            try
            {
                for (int i = 0; i < count; i++)
                {
                    var track = Marshal.PtrToStructure<MediaTrack>(Marshal.ReadIntPtr(list, i * nint.Size));
                    if (track.Type != 1 || track.Details == 0) continue;
                    var video = Marshal.PtrToStructure<VideoTrack>(track.Details);
                    if (video.Width is 0 or > Widest || video.Height is 0 or > Widest) continue;
                    double wide = video.Width * (video.SarNum > 0 && video.SarDen > 0 ? (double)video.SarNum / video.SarDen : 1);
                    var (width, height) = ((int)Math.Clamp(Math.Round(wide), 1, Widest), (int)video.Height);
                    return video.Orientation >= 4 ? (height, width) : (width, height);
                }
                return default;
            }
            finally { if (count > 0) libvlc_media_tracks_release(list, count); }
        }

        /// <summary>Een tweede speler haalt dat ene beeld op, in het geheugen en in de volle grootte. VLC zelf kan een beeld alleen op schijf zetten.</summary>
        private void Picture(long time)
        {
            var (width, height) = _size;
            var single = width > 0 ? Marshal.AllocHGlobal(width * height * 4) : 0;
            using var seen = new ManualResetEventSlim();
            bool ok = false;
            var pixels = Array.Empty<byte>();
            if (single != 0)
            {
                // Een eigen lezer van hetzelfde bestand.
                var again = Media(vlc);
                foreach (var option in (string[])[$":start-time={(time / 1000.0).ToString(CultureInfo.InvariantCulture)}", ":no-audio", ":no-spu", ":avcodec-hw=none"]) libvlc_media_add_option(again, option);
                var other = libvlc_media_player_new_from_media(again);
                LockCallback hold = (nint _, nint planes) => { Marshal.WriteIntPtr(planes, single); return 0; };
                UnlockCallback free = (_, _, _) => { };
                DisplayCallback show = (_, _) => { if (seen.IsSet) return; pixels = new byte[width * height * 4]; Marshal.Copy(single, pixels, 0, pixels.Length); seen.Set(); };
                libvlc_video_set_callbacks(other, hold, free, show, 0);
                libvlc_video_set_format(other, "RV32", (uint)width, (uint)height, (uint)width * 4);
                libvlc_media_player_play(other);
                ok = seen.Wait(15_000);
                libvlc_media_player_stop(other);
                libvlc_media_player_release(other);
                libvlc_media_release(again);
                GC.KeepAlive(hold); GC.KeepAlive(free); GC.KeepAlive(show);
                Marshal.FreeHGlobal(single);
                if (ok)
                    for (int at = 0; at < pixels.Length; at += 1 << 20) Send(width, height, at, pixels.AsSpan(at, Math.Min(1 << 20, pixels.Length - at)));
            }
            if (!ok) Send(0, 0, 0, []);
        }

        private static void Send(int width, int height, int place, ReadOnlySpan<byte> part)
        {
            var data = new byte[12 + part.Length];
            BinaryPrimitives.WriteInt32LittleEndian(data, width);
            BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(4), height);
            BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(8), place);
            part.CopyTo(data.AsSpan(12));
            Frames.Write(_out, 'P', data);
        }
    }

    private static List<VlcTrack> Tracks(nint list)
    {
        var tracks = new List<VlcTrack>();
        for (var at = list; at != 0;)
        {
            var track = Marshal.PtrToStructure<TrackDescription>(at);
            tracks.Add(new(track.Id, Marshal.PtrToStringUTF8(track.Name) ?? ""));
            at = track.Next;
        }
        if (list != 0) libvlc_track_description_list_release(list);
        return tracks;
    }

    private static nint Media(nint vlc)
    {
        var media = libvlc_media_new_callbacks(vlc, OpenIt, ReadIt, SeekIt, CloseIt, 0);
        // Een ts-bestand noemt nergens zijn lengte, en VLC zoekt ze niet als het bestand langs ons komt. Dan kan je ook niet springen; de lezer van FFmpeg zoekt ze wel.
        if (_transport ??= IsTransport(Ask(0, 377))) libvlc_media_add_option(media, ":demux=avformat,any");
        return media;
    }

    private static bool? _transport;
    private static bool IsTransport(byte[] start) => start.Length == 377 && start[0] == 0x47 && start[188] == 0x47 && start[376] == 0x47;

    /// <summary>Vraagt een stuk van het bestand aan FreeW3.</summary>
    private static byte[] Ask(long place, int count)
    {
        lock (Reading)
        {
            var ask = new byte[12];
            BinaryPrimitives.WriteInt64LittleEndian(ask, place);
            BinaryPrimitives.WriteInt32LittleEndian(ask.AsSpan(8), count);
            Frames.Write(_out, 'R', ask);
            return Answers.Take();
        }
    }

    private static int Open(nint opaque, out nint data, out ulong size) { lock (Reading) { data = ++_readers; Places[data] = 0; } size = (ulong)_size; return 0; }

    private static nint Read(nint reader, nint buffer, nuint length)
    {
        lock (Reading)
        {
            if (!Places.TryGetValue(reader, out long place) || place >= _size) return 0;
            var data = Ask(place, (int)Math.Min(length, 256 << 10));
            Marshal.Copy(data, 0, buffer, data.Length);
            Places[reader] = place + data.Length;
            return data.Length;
        }
    }

    private static int Seek(nint reader, ulong offset) { lock (Reading) Places[reader] = (long)offset; return 0; }

    [StructLayout(LayoutKind.Sequential)] private struct MediaTrack { public uint Codec, Original; public int Id, Type, Profile, Level; public nint Details; public uint Bitrate; public nint Language, Description; }
    [StructLayout(LayoutKind.Sequential)] private struct VideoTrack { public uint Height, Width, SarNum, SarDen, RateNum, RateDen; public int Orientation, Projection; }
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate nint LockCallback(nint opaque, nint planes);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate void UnlockCallback(nint opaque, nint picture, nint planes);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate void DisplayCallback(nint opaque, nint picture);
    [StructLayout(LayoutKind.Sequential)] private struct TrackDescription { public int Id; public nint Name, Next; }
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int OpenCallback(nint opaque, out nint data, out ulong size);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate nint ReadCallback(nint opaque, nint buffer, nuint length);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int SeekCallback(nint opaque, ulong offset);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate void CloseCallback(nint opaque);
    private const CallingConvention C = CallingConvention.Cdecl;
    [DllImport("libvlc", CallingConvention = C)] private static extern nint libvlc_new(int count, [In, MarshalAs(UnmanagedType.LPArray, ArraySubType = UnmanagedType.LPStr)] string[] args);
    [DllImport("libvlc", CallingConvention = C)] private static extern nint libvlc_media_new_callbacks(nint vlc, OpenCallback open, ReadCallback read, SeekCallback seek, CloseCallback close, nint opaque);
    [DllImport("libvlc", CallingConvention = C)] private static extern nint libvlc_media_player_new_from_media(nint media);
    [DllImport("libvlc", CallingConvention = C)] private static extern void libvlc_media_player_set_hwnd(nint player, nint window);
    [DllImport("libvlc", CallingConvention = C)] private static extern int libvlc_media_player_play(nint player);
    [DllImport("libvlc", CallingConvention = C)] private static extern void libvlc_media_player_set_pause(nint player, int pause);
    [DllImport("libvlc", CallingConvention = C)] private static extern void libvlc_media_player_stop(nint player);
    [DllImport("libvlc", CallingConvention = C)] private static extern int libvlc_media_player_get_state(nint player);
    [DllImport("libvlc", CallingConvention = C)] private static extern long libvlc_media_player_get_time(nint player);
    [DllImport("libvlc", CallingConvention = C)] private static extern void libvlc_media_player_set_time(nint player, long time);
    [DllImport("libvlc", CallingConvention = C)] private static extern long libvlc_media_player_get_length(nint player);
    [DllImport("libvlc", CallingConvention = C)] private static extern int libvlc_media_player_set_rate(nint player, float rate);
    [DllImport("libvlc", CallingConvention = C)] private static extern int libvlc_audio_set_volume(nint player, int volume);
    [DllImport("libvlc", CallingConvention = C)] private static extern nint libvlc_audio_get_track_description(nint player);
    [DllImport("libvlc", CallingConvention = C)] private static extern int libvlc_audio_get_track(nint player);
    [DllImport("libvlc", CallingConvention = C)] private static extern int libvlc_audio_set_track(nint player, int track);
    [DllImport("libvlc", CallingConvention = C)] private static extern nint libvlc_video_get_spu_description(nint player);
    [DllImport("libvlc", CallingConvention = C)] private static extern int libvlc_video_get_spu(nint player);
    [DllImport("libvlc", CallingConvention = C)] private static extern int libvlc_video_set_spu(nint player, int track);
    [DllImport("libvlc", CallingConvention = C)] private static extern void libvlc_track_description_list_release(nint list);
    [DllImport("libvlc", CallingConvention = C)] private static extern void libvlc_video_set_mouse_input(nint player, uint on);
    [DllImport("libvlc", CallingConvention = C)] private static extern void libvlc_video_set_key_input(nint player, uint on);
    [DllImport("libvlc", CallingConvention = C)] private static extern void libvlc_media_add_option(nint media, [MarshalAs(UnmanagedType.LPUTF8Str)] string option);
    [DllImport("libvlc", CallingConvention = C)] private static extern void libvlc_media_release(nint media);
    [DllImport("libvlc", CallingConvention = C)] private static extern void libvlc_media_player_release(nint player);
    [DllImport("libvlc", CallingConvention = C)] private static extern float libvlc_media_player_get_rate(nint player);
    [DllImport("libvlc", CallingConvention = C)] private static extern void libvlc_media_player_next_frame(nint player);
    [DllImport("libvlc", CallingConvention = C)] private static extern int libvlc_audio_set_delay(nint player, long microseconds);
    [DllImport("libvlc", CallingConvention = C)] private static extern int libvlc_video_set_spu_delay(nint player, long microseconds);
    [DllImport("libvlc", CallingConvention = C)] private static extern void libvlc_video_set_aspect_ratio(nint player, [MarshalAs(UnmanagedType.LPUTF8Str)] string? ratio);
    [DllImport("libvlc", CallingConvention = C)] private static extern void libvlc_video_set_crop_geometry(nint player, [MarshalAs(UnmanagedType.LPUTF8Str)] string? ratio);
    [DllImport("libvlc", CallingConvention = C)] private static extern void libvlc_video_set_adjust_int(nint player, uint option, int value);
    [DllImport("libvlc", CallingConvention = C)] private static extern void libvlc_video_set_adjust_float(nint player, uint option, float value);
    [DllImport("libvlc", CallingConvention = C)] private static extern void libvlc_video_set_marquee_int(nint player, uint option, int value);
    [DllImport("libvlc", CallingConvention = C)] private static extern void libvlc_video_set_marquee_string(nint player, uint option, [MarshalAs(UnmanagedType.LPUTF8Str)] string text);
    [DllImport("libvlc", CallingConvention = C)] private static extern nint libvlc_audio_equalizer_new();
    [DllImport("libvlc", CallingConvention = C)] private static extern void libvlc_audio_equalizer_release(nint equalizer);
    [DllImport("libvlc", CallingConvention = C)] private static extern int libvlc_audio_equalizer_set_preamp(nint equalizer, float level);
    [DllImport("libvlc", CallingConvention = C)] private static extern int libvlc_audio_equalizer_set_amp_at_index(nint equalizer, float level, uint band);
    [DllImport("libvlc", CallingConvention = C)] private static extern int libvlc_media_player_set_equalizer(nint player, nint equalizer);
    [DllImport("libvlc", CallingConvention = C)] private static extern uint libvlc_media_tracks_get(nint media, out nint tracks);
    [DllImport("libvlc", CallingConvention = C)] private static extern void libvlc_media_tracks_release(nint tracks, uint count);
    [DllImport("libvlc", CallingConvention = C)] private static extern void libvlc_video_set_callbacks(nint player, LockCallback hold, UnlockCallback free, DisplayCallback show, nint opaque);
    [DllImport("libvlc", CallingConvention = C)] private static extern void libvlc_video_set_format(nint player, [MarshalAs(UnmanagedType.LPUTF8Str)] string chroma, uint width, uint height, uint pitch);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern bool SetDllDirectory(string folder);
}
