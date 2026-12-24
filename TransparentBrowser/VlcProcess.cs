using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;

namespace TransparentBrowser;

public sealed record VlcTrack(int Id, string Name);
public sealed record VlcState(string State, long Time, long Length, List<VlcTrack> Audio, int AudioNow, List<VlcTrack> Subtitles, int SubtitleNow);

/// <summary>
/// VLC draait in een apart proces, want codecs zijn een geliefd doelwit: een besmette video zit dan niet in het proces dat je sleutels kent.
/// De inhoud gaat stuk voor stuk door een pijp en komt nooit leesbaar op schijf.
/// </summary>
internal static class Frames
{
    // Elk pakket: soort (1 byte), lengte (4), inhoud. Kind naar FreeW3: R = lees, S = toestand. FreeW3 naar kind: D = inhoud, C = opdracht.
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
        if (length is < 0 or > 4 << 20) throw new InvalidDataException("Onverwacht pakket.");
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

    public VlcPlayer(string folder, nint window, Stream media)
    {
        _media = media;
        _process = Process.Start(new ProcessStartInfo(Environment.ProcessPath!, $"{VlcChild.Argument} {window} \"{folder}\" {media.Length}")
            { UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true, RedirectStandardOutput = true, WorkingDirectory = folder })!;
        new Thread(Listen) { IsBackground = true, Name = "VLC" }.Start();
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
                {
                    long offset = BinaryPrimitives.ReadInt64LittleEndian(frame.Data);
                    var part = new byte[Math.Clamp(BinaryPrimitives.ReadInt32LittleEndian(frame.Data.AsSpan(8)), 0, 1 << 20)];
                    int read = 0;
                    if (offset >= 0 && offset < _media.Length) { _media.Position = offset; read = _media.ReadAtLeast(part, part.Length, false); }
                    Frames.Write(to, 'D', part.AsSpan(0, read));
                }
                else if (frame.Kind == 'S' && JsonSerializer.Deserialize<VlcState>(frame.Data) is { } state) Changed?.Invoke(state);
            }
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or ObjectDisposedException or JsonException or InvalidOperationException) { }
        if (!_disposed) Exited?.Invoke();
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

/// <summary>De kant van het aparte proces: alleen libvlc, geen instellingen, geen sleutels.</summary>
public static class VlcChild
{
    public const string Argument = "--speler";
    private static Stream _in = Stream.Null, _out = Stream.Null;
    private static readonly BlockingCollection<byte[]> Answers = new();
    private static long _position, _size;
    private static readonly object Reading = new();

    public static int? RunFromArguments(string[] args)
    {
        if (args is not [Argument, var window, var folder, var size] || !long.TryParse(window, out long handle) || !long.TryParse(size, out _size)) return null;
        (_in, _out) = (Console.OpenStandardInput(), Console.OpenStandardOutput());
        SetDllDirectory(folder);
        if (NativeLibrary.TryLoad(Path.Combine(folder, "libvlccore.dll"), out _) is false || !NativeLibrary.TryLoad(Path.Combine(folder, "libvlc.dll"), out var library)) return 3;
        NativeLibrary.SetDllImportResolver(typeof(VlcChild).Assembly, (name, _, _) => name == "libvlc" ? library : 0);
        string[] options = ["--no-video-title-show", "--no-metadata-network-access", "--no-osd", "--no-snapshot-preview", "--no-stats", "--no-sub-autodetect-file", "--quiet"];
        var vlc = libvlc_new(options.Length, options);
        if (vlc == 0) return 4;
        var commands = new BlockingCollection<string>();
        new Thread(() =>
        {
            try { while (Frames.Read(_in) is { } frame) if (frame.Kind == 'D') Answers.Add(frame.Data); else if (frame.Kind == 'C') commands.Add(Encoding.UTF8.GetString(frame.Data)); }
            catch (Exception ex) when (ex is IOException or InvalidDataException) { }
            Environment.Exit(0); // FreeW3 is weg.
        }) { IsBackground = true }.Start();

        OpenCallback open = Open; ReadCallback read = Read; SeekCallback seek = Seek; CloseCallback close = _ => { };
        var media = libvlc_media_new_callbacks(vlc, open, read, seek, close, 0);
        var player = libvlc_media_player_new_from_media(media);
        libvlc_media_player_set_hwnd(player, (nint)handle);
        libvlc_video_set_mouse_input(player, 0); // Klikken en toetsen blijven bij FreeW3.
        libvlc_video_set_key_input(player, 0);
        libvlc_media_player_play(player);
        while (true)
        {
            if (commands.TryTake(out var command, 300))
            {
                var parts = command.Split(' ', 2);
                long value = parts.Length > 1 && long.TryParse(parts[1], out long n) ? n : 0;
                switch (parts[0])
                {
                    case "play": if (libvlc_media_player_get_state(player) is 5 or 6) libvlc_media_player_stop(player); libvlc_media_player_play(player); break;
                    case "pause": libvlc_media_player_set_pause(player, 1); break;
                    case "time": libvlc_media_player_set_time(player, value); break;
                    case "volume": libvlc_audio_set_volume(player, (int)Math.Clamp(value, 0, 150)); break;
                    case "audio": libvlc_audio_set_track(player, (int)value); break;
                    case "subtitle": libvlc_video_set_spu(player, (int)value); break;
                    case "rate": libvlc_media_player_set_rate(player, value / 100f); break;
                    case "stop": Environment.Exit(0); break;
                }
            }
            var state = new VlcState(libvlc_media_player_get_state(player) switch { 1 or 2 => "laden", 3 => "speelt", 4 => "pauze", 5 or 6 => "klaar", 7 => "fout", _ => "" },
                Math.Max(0, libvlc_media_player_get_time(player)), Math.Max(0, libvlc_media_player_get_length(player)),
                Tracks(libvlc_audio_get_track_description(player)), libvlc_audio_get_track(player), Tracks(libvlc_video_get_spu_description(player)), libvlc_video_get_spu(player));
            Frames.Write(_out, 'S', JsonSerializer.SerializeToUtf8Bytes(state));
            GC.KeepAlive(open); GC.KeepAlive(read); GC.KeepAlive(seek); GC.KeepAlive(close);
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

    private static int Open(nint opaque, out nint data, out ulong size) { (data, size) = (0, (ulong)_size); lock (Reading) _position = 0; return 0; }

    private static nint Read(nint opaque, nint buffer, nuint length)
    {
        lock (Reading)
        {
            if (_position >= _size) return 0;
            var ask = new byte[12];
            BinaryPrimitives.WriteInt64LittleEndian(ask, _position);
            BinaryPrimitives.WriteInt32LittleEndian(ask.AsSpan(8), (int)Math.Min(length, 256 << 10));
            Frames.Write(_out, 'R', ask);
            var data = Answers.Take();
            Marshal.Copy(data, 0, buffer, data.Length);
            _position += data.Length;
            return data.Length;
        }
    }

    private static int Seek(nint opaque, ulong offset) { lock (Reading) _position = (long)offset; return 0; }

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
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern bool SetDllDirectory(string folder);
}
