using System.Buffers.Binary;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace TransparentBrowser;

/// <summary>Wat je nodig hebt om te openen. Combinaties kunnen.</summary>
[Flags]
public enum LockKind { None = 0, Password = 1, Pin = 2, Usb = 4 }

/// <summary>Waar de sleutel aan vast zit.</summary>
public enum DeviceKind { None, Tpm, Board }

/// <summary>Eén manier om de kluis te openen. Bevat geen geheimen: zonder wachtwoord, stick of code is dit waardeloos.</summary>
public sealed class VaultSlot
{
    public string Kind { get; set; } = "";       // "gewoon" of "herstel"
    public LockKind Lock { get; set; }
    public DeviceKind Device { get; set; }
    public byte[]? DeviceData { get; set; }      // Alleen te openen door de TPM van deze pc.
    public string UsbId { get; set; } = "";
    public byte[] Salt { get; set; } = [];
    public int N { get; set; }
    public byte[] Wrapped { get; set; } = [];    // De hoofdsleutel, versleuteld.
}

public sealed class VaultHeader
{
    public int Version { get; set; } = 1;
    public List<VaultSlot> Slots { get; set; } = [];

    /// <summary>Oudere hoofdsleutels, versleuteld met de nieuwste. Nodig tot alles opnieuw versleuteld is.</summary>
    public byte[] Older { get; set; } = [];
}

/// <summary>De invoer bij het openen.</summary>
public sealed record VaultInput(string Secret, byte[]? UsbKey, byte[]? DeviceKey);

/// <summary>
/// De kluis: AES-256-GCM met een willekeurige hoofdsleutel. Die ligt versleuteld in de kop, per manier van openen één keer.
/// Er is geen achterdeur: zonder een van die manieren of de herstelcode is er niets te lezen.
/// </summary>
public sealed class Vault
{
    private static readonly byte[] Magic = "FW3K"u8.ToArray();
    private const int IdSize = 8, NonceSize = 12, TagSize = 16;
    public const int Cost = 1 << 18; // 256 MB per poging.

    private readonly string _file;
    private readonly Dictionary<string, byte[]> _ring = [];
    private string _current = "";

    private Vault(string file) => _file = file;

    public static bool Exists(string file) => File.Exists(file);
    public static VaultHeader ReadHeader(string file) => JsonSerializer.Deserialize<VaultHeader>(File.ReadAllBytes(file)) ?? throw new InvalidDataException("De kop van de kluis is leeg.");

    public VaultHeader Header { get; private set; } = new();
    public VaultSlot Slot => Header.Slots.First(s => s.Kind == "gewoon");

    // ---- Herstelcode ----

    private const string Letters = "ABCDEFGHJKMNPQRSTUVWXYZ23456789"; // Zonder tekens die op elkaar lijken.

    /// <summary>8 groepen van 4 tekens: ruim 158 bits.</summary>
    public static string NewCode() => string.Join("-", Enumerable.Range(0, 8).Select(_ => RandomNumberGenerator.GetString(Letters, 4)));
    public static string CleanCode(string code) => new(code.ToUpperInvariant().Where(char.IsAsciiLetterOrDigit).ToArray());

    // ---- Maken, openen, wijzigen ----

    public static Vault Create(string file, VaultSlot slot, VaultInput input, string code, int cost = Cost)
    {
        var vault = new Vault(file);
        vault.Rekey(slot, input, code, cost);
        return vault;
    }

    /// <returns>null als de invoer niet klopt.</returns>
    public static Vault? Open(string file, VaultInput input)
    {
        var header = ReadHeader(file);
        return header.Slots.Where(s => s.Kind == "gewoon").Select(slot => TryOpen(file, header, slot, KeyOf(slot, input))).FirstOrDefault(v => v is not null);
    }

    public static Vault? OpenWithCode(string file, string code)
    {
        var header = ReadHeader(file);
        return header.Slots.Where(s => s.Kind == "herstel").Select(slot => TryOpen(file, header, slot, KeyOf(slot, new(CleanCode(code), null, null)))).FirstOrDefault(v => v is not null);
    }

    private static Vault? TryOpen(string file, VaultHeader header, VaultSlot slot, byte[]? key)
    {
        if (key is null || Decrypt(key, slot.Wrapped, "hoofdsleutel"u8) is not { } master) return null;
        var vault = new Vault(file) { Header = header, _current = IdOf(master) };
        vault._ring[vault._current] = master;
        if (header.Older.Length > 0 && Decrypt(master, header.Older, "oudere"u8) is { } older)
            for (int i = 0; i + 32 <= older.Length; i += 32) vault._ring[IdOf(older[i..(i + 32)])] = older[i..(i + 32)];
        return vault;
    }

    /// <summary>
    /// Een nieuwe hoofdsleutel met een nieuwe manier van openen en een nieuwe herstelcode. In één keer weggeschreven: tot dan werkt de oude
    /// manier nog, daarna alleen de nieuwe.
    /// </summary>
    public void Rekey(VaultSlot slot, VaultInput input, string code, int cost = Cost)
    {
        var master = RandomNumberGenerator.GetBytes(32);
        (slot.Kind, slot.Salt, slot.N) = ("gewoon", RandomNumberGenerator.GetBytes(32), cost);
        var recovery = new VaultSlot { Kind = "herstel", Salt = RandomNumberGenerator.GetBytes(32), N = cost };
        slot.Wrapped = Encrypt(KeyOf(slot, input) ?? throw new ArgumentException("Er ontbreekt een sleutel."), master, "hoofdsleutel"u8);
        recovery.Wrapped = Encrypt(KeyOf(recovery, new(CleanCode(code), null, null))!, master, "hoofdsleutel"u8);
        var older = _ring.Values.SelectMany(k => k).ToArray();
        var header = new VaultHeader { Slots = [slot, recovery], Older = older.Length == 0 ? [] : Encrypt(master, older, "oudere"u8) };
        WriteHeader(header);
        Header = header;
        _ring[_current = IdOf(master)] = master;
    }

    /// <summary>Pas aanroepen als alles met de nieuwste sleutel versleuteld is.</summary>
    public void ForgetOlder()
    {
        if (Header.Older.Length == 0) return;
        var header = new VaultHeader { Slots = Header.Slots };
        WriteHeader(header);
        Header = header;
        foreach (var id in _ring.Keys.Where(id => id != _current).ToList()) { CryptographicOperations.ZeroMemory(_ring[id]); _ring.Remove(id); }
    }

    public bool HasOlder => Header.Older.Length > 0;

    private void WriteHeader(VaultHeader header)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_file)!);
        using (var stream = new FileStream(_file + ".nieuw", FileMode.Create, FileAccess.Write)) { stream.Write(JsonSerializer.SerializeToUtf8Bytes(header)); stream.Flush(true); }
        File.Move(_file + ".nieuw", _file, overwrite: true);
    }

    private static byte[]? KeyOf(VaultSlot slot, VaultInput input)
    {
        if (slot.Lock.HasFlag(LockKind.Usb) && input.UsbKey is null || slot.Device != DeviceKind.None && input.DeviceKey is null) return null;
        if (slot.N is < 1024 or > 1 << 20) return null;
        bool typed = slot.Kind == "herstel" || slot.Lock.HasFlag(LockKind.Password) || slot.Lock.HasFlag(LockKind.Pin);
        var secret = typed ? Scrypt.Derive(Encoding.UTF8.GetBytes(input.Secret.Normalize()), slot.Salt, slot.N, 8, 1, 32) : new byte[32];
        // Elk deel heeft een vaste plaats en lengte, dus twee verschillende combinaties geven nooit dezelfde invoer.
        byte[] all = [.. secret, .. slot.Lock.HasFlag(LockKind.Usb) ? SHA256.HashData(input.UsbKey!) : new byte[32], .. slot.Device != DeviceKind.None ? SHA256.HashData(input.DeviceKey!) : new byte[32]];
        return HKDF.DeriveKey(HashAlgorithmName.SHA256, all, 32, slot.Salt, Encoding.ASCII.GetBytes($"FreeW3 kluis {slot.Kind} {(int)slot.Lock} {(int)slot.Device}"));
    }

    private static string IdOf(byte[] key) => Convert.ToHexString(HKDF.Expand(HashAlgorithmName.SHA256, key, IdSize, "FreeW3 kenmerk"u8.ToArray()));

    // ---- Gegevens ----

    public static bool IsSealed(ReadOnlySpan<byte> data) => data.Length >= Magic.Length + IdSize + NonceSize + TagSize && data[..4].SequenceEqual(Magic);

    public byte[] Protect(byte[] data) => [.. Magic, .. Convert.FromHexString(_current), .. Encrypt(_ring[_current], data, "bestand"u8)];

    public byte[] Unprotect(byte[] data)
    {
        if (!IsSealed(data)) throw new CryptographicException("Dit is geen versleuteld bestand van FreeW3.");
        return _ring.TryGetValue(Convert.ToHexString(data, 4, IdSize), out var key) && Decrypt(key, data.AsSpan(4 + IdSize), "bestand"u8) is { } plain
            ? plain : throw new CryptographicException("Dit bestand hoort bij een andere sleutel of is beschadigd.");
    }

    public bool IsCurrent(byte[] data) => IsSealed(data) && Convert.ToHexString(data, 4, IdSize) == _current;

    private static byte[] Encrypt(byte[] key, ReadOnlySpan<byte> data, ReadOnlySpan<byte> about)
    {
        var result = new byte[NonceSize + data.Length + TagSize];
        RandomNumberGenerator.Fill(result.AsSpan(0, NonceSize));
        using var aes = new AesGcm(key, TagSize);
        aes.Encrypt(result.AsSpan(0, NonceSize), data, result.AsSpan(NonceSize, data.Length), result.AsSpan(NonceSize + data.Length), about);
        return result;
    }

    private static byte[]? Decrypt(byte[] key, ReadOnlySpan<byte> data, ReadOnlySpan<byte> about)
    {
        if (data.Length < NonceSize + TagSize) return null;
        var result = new byte[data.Length - NonceSize - TagSize];
        try
        {
            using var aes = new AesGcm(key, TagSize);
            aes.Decrypt(data[..NonceSize], data[NonceSize..^TagSize], data[^TagSize..], result, about);
            return result;
        }
        catch (AuthenticationTagMismatchException) { return null; }
    }
}

/// <summary>
/// Een groot bestand in versleutelde stukken van 1 MB, zodat video's kunnen beginnen zonder alles te lezen. Elk bestand heeft zijn eigen sleutel;
/// volgnummer en einde zijn mee beveiligd, dus stukken weglaten of verwisselen valt op.
/// </summary>
public static class SealedFile
{
    private const int Part = 1 << 20, Tag = 16;

    public static async Task<long> WriteAsync(Stream from, string path, byte[] key, CancellationToken stop = default)
    {
        await using var to = new Writer(path, key);
        await from.CopyToAsync(to, Part, stop);
        await to.FinishAsync();
        return to.Written;
    }

    /// <summary>Een stroom die alles versleuteld wegschrijft. Zonder Finish is het bestand onvolledig, en dat valt bij het lezen op.</summary>
    public sealed class Writer : Stream
    {
        private readonly FileStream _file;
        private readonly AesGcm _aes;
        private readonly byte[] _part = new byte[Part], _sealed = new byte[Part + Tag];
        private int _have;
        private long _index;
        private bool _done;

        /// <param name="head">Leesbare kop voor de versleutelde delen.</param>
        public Writer(string path, byte[] key, byte[]? head = null)
        {
            _file = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 16);
            if (head is not null) _file.Write(head);
            _aes = new AesGcm(key, Tag);
        }

        public long Written { get; private set; }

        public override void Write(ReadOnlySpan<byte> data)
        {
            while (data.Length > 0)
            {
                if (_have == Part) Emit(last: false); // Pas als er nog iets volgt; het laatste stuk krijgt een merkteken.
                int count = Math.Min(Part - _have, data.Length);
                data[..count].CopyTo(_part.AsSpan(_have));
                _have += count;
                Written += count;
                data = data[count..];
            }
        }

        private void Emit(bool last)
        {
            _aes.Encrypt(Nonce(_index++, last), _part.AsSpan(0, _have), _sealed.AsSpan(0, _have), _sealed.AsSpan(_have, Tag));
            _file.Write(_sealed, 0, _have + Tag);
            _have = 0;
        }

        public Task FinishAsync()
        {
            if (!_done) { _done = true; Emit(last: true); _file.Flush(true); }
            return Task.CompletedTask;
        }

        public override void Write(byte[] buffer, int offset, int count) => Write(buffer.AsSpan(offset, count));
        public override Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken stop) { stop.ThrowIfCancellationRequested(); Write(buffer.AsSpan(offset, count)); return Task.CompletedTask; }
        public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken stop = default) { stop.ThrowIfCancellationRequested(); Write(buffer.Span); return ValueTask.CompletedTask; }
        public override bool CanRead => false;
        public override bool CanSeek => false;
        public override bool CanWrite => true;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();

        protected override void Dispose(bool disposing)
        {
            if (disposing) { _file.Dispose(); _aes.Dispose(); CryptographicOperations.ZeroMemory(_part); }
            base.Dispose(disposing);
        }
    }

    // Een bestand krijgt altijd een nieuwe sleutel, dus een teller als nonce is veilig.
    private static byte[] Nonce(long index, bool last)
    {
        var nonce = new byte[12];
        nonce[0] = last ? (byte)1 : (byte)0;
        BinaryPrimitives.WriteInt64BigEndian(nonce.AsSpan(4), index);
        return nonce;
    }

    /// <param name="head">Zoveel bytes kop overslaan.</param>
    public static Stream OpenRead(string path, byte[] key, int head = 0) => new Reader(path, key, head);

    private sealed class Reader : Stream
    {
        private readonly FileStream _file;
        private readonly AesGcm _aes;
        private readonly byte[] _part = new byte[Part];
        private readonly long _length, _parts;
        private readonly int _head;
        private long _index = -1, _position;

        public Reader(string path, byte[] key, int head)
        {
            _head = head;
            _file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            _aes = new AesGcm(key, Tag);
            _parts = Math.Max(1, (_file.Length - head + Part + Tag - 1) / (Part + Tag));
            _length = _file.Length - head - _parts * Tag;
            if (_length < 0) throw new InvalidDataException("Het bestand is onvolledig.");
        }

        public override long Length => _length;
        public override long Position { get => _position; set => _position = value >= 0 ? value : throw new IOException("Ongeldige plaats."); }
        public override bool CanRead => true;
        public override bool CanSeek => true;
        public override bool CanWrite => false;

        public override int Read(Span<byte> buffer)
        {
            if (buffer.Length == 0) return 0;
            Load(Math.Min(_position / Part, _parts - 1)); // Ook aan het einde: zo is het laatste stuk altijd gecontroleerd.
            if (_position >= _length) return 0;
            int start = (int)(_position % Part), count = (int)Math.Min(Math.Min(Part - start, buffer.Length), _length - _position);
            _part.AsSpan(start, count).CopyTo(buffer);
            _position += count;
            return count;
        }

        private void Load(long index)
        {
            if (index == _index) return;
            int size = (int)Math.Min(Part, _length - index * Part);
            var data = new byte[size + Tag];
            _file.Position = _head + index * (Part + Tag);
            _file.ReadExactly(data);
            _index = -1;
            try { _aes.Decrypt(Nonce(index, index == _parts - 1), data.AsSpan(0, size), data.AsSpan(size), _part.AsSpan(0, size)); }
            catch (AuthenticationTagMismatchException) { throw new InvalidDataException("Het bestand is beschadigd of onvolledig."); }
            _index = index;
        }

        public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));
        public override long Seek(long offset, SeekOrigin origin) => Position = origin switch { SeekOrigin.Begin => offset, SeekOrigin.Current => _position + offset, _ => _length + offset };
        public override void Flush() { }
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        protected override void Dispose(bool disposing)
        {
            if (disposing) { _file.Dispose(); _aes.Dispose(); CryptographicOperations.ZeroMemory(_part); }
            base.Dispose(disposing);
        }
    }
}

/// <summary>Hoe goed een wachtwoord tegen raden kan. Een ruwe schatting, bewust streng.</summary>
public static class Strength
{
    private static readonly string[] Common = ["wachtwoord", "password", "welkom", "qwerty", "azerty", "admin", "freew3", "iloveyou", "zomer", "winter", "belgie", "letmein", "abc123", "123456"];

    public static (int Level, string Text) Of(string text)
    {
        var lower = text.ToLowerInvariant();
        int distinct = lower.Distinct().Count(), effective = text.Length;
        foreach (var word in Common) if (lower.Contains(word)) effective -= word.Length - 1;
        for (int i = 2; i < lower.Length; i++) if (lower[i] - lower[i - 1] == lower[i - 1] - lower[i - 2] && Math.Abs(lower[i] - lower[i - 1]) <= 1) effective--; // aaa, abc, 321
        int pool = (text.Any(char.IsAsciiLetterLower) ? 26 : 0) + (text.Any(char.IsAsciiLetterUpper) ? 26 : 0) + (text.Any(char.IsAsciiDigit) ? 10 : 0) + (text.Any(c => !char.IsAsciiLetterOrDigit(c)) ? 30 : 0);
        double bits = pool == 0 ? 0 : Math.Max(0, Math.Min(effective, distinct * 1.6)) * Math.Log2(pool);
        return bits switch { < 40 => (0, "zwak"), < 60 => (1, "matig"), < 80 => (2, "sterk"), _ => (3, "heel sterk") };
    }

    public const int MinimumPassword = 10;
    public static string? Problem(LockKind kind, string text) =>
        kind.HasFlag(LockKind.Pin) ? text.Length is < 4 or > 12 || !text.All(char.IsAsciiDigit) ? "Een pin heeft 4 tot 12 cijfers." : null
        : kind.HasFlag(LockKind.Password) ? text.Length < MinimumPassword ? $"Gebruik minstens {MinimumPassword} tekens." : Of(text).Level == 0 ? "Dit wachtwoord is te makkelijk te raden. Neem bijvoorbeeld vier willekeurige woorden." : null : null;
}
