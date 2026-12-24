using System.Buffers.Binary;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;

namespace TransparentBrowser;

/// <summary>scrypt (RFC 7914). Vraagt bewust veel tijd én geheugen, zodat raden met een videokaart duur wordt.</summary>
public static class Scrypt
{
    public static byte[] Derive(byte[] secret, byte[] salt, int n, int r, int p, int length)
    {
        if (n < 2 || !BitOperations.IsPow2(n) || r < 1 || p < 1 || (long)n * r * 128 > 1L << 30) throw new ArgumentException("Ongeldige scrypt-waarden.");
        var blocks = Rfc2898DeriveBytes.Pbkdf2(secret, salt, 1, HashAlgorithmName.SHA256, p * 128 * r);
        var words = MemoryMarshal.Cast<byte, uint>(blocks.AsSpan());
        if (!BitConverter.IsLittleEndian) for (int i = 0; i < words.Length; i++) words[i] = BinaryPrimitives.ReverseEndianness(words[i]);
        int size = 32 * r;
        for (int i = 0; i < p; i++) Mix(words.Slice(i * size, size), n, r);
        if (!BitConverter.IsLittleEndian) for (int i = 0; i < words.Length; i++) words[i] = BinaryPrimitives.ReverseEndianness(words[i]);
        var key = Rfc2898DeriveBytes.Pbkdf2(secret, blocks, 1, HashAlgorithmName.SHA256, length);
        CryptographicOperations.ZeroMemory(blocks);
        return key;
    }

    private static void Mix(Span<uint> b, int n, int r)
    {
        int size = 32 * r;
        var v = new uint[(long)n * size];
        var x = b.ToArray();
        var y = new uint[size];
        for (int i = 0; i < n; i++)
        {
            x.AsSpan().CopyTo(v.AsSpan(i * size));
            Block(x, y, r);
            (x, y) = (y, x);
        }
        for (int i = 0; i < n; i++)
        {
            int j = (int)(x[(2 * r - 1) * 16] & (uint)(n - 1));
            Xor(x, v.AsSpan(j * size, size));
            Block(x, y, r);
            (x, y) = (y, x);
        }
        x.CopyTo(b);
        Array.Clear(v);
        Array.Clear(x);
        Array.Clear(y);
    }

    private static void Xor(Span<uint> to, ReadOnlySpan<uint> from)
    {
        var a = MemoryMarshal.Cast<uint, Vector<uint>>(to);
        var b = MemoryMarshal.Cast<uint, Vector<uint>>(from);
        for (int i = 0; i < a.Length; i++) a[i] ^= b[i];
        for (int i = a.Length * Vector<uint>.Count; i < to.Length; i++) to[i] ^= from[i];
    }

    private static void Block(ReadOnlySpan<uint> input, Span<uint> output, int r)
    {
        Span<uint> x = stackalloc uint[16];
        input.Slice((2 * r - 1) * 16, 16).CopyTo(x);
        for (int i = 0; i < 2 * r; i++)
        {
            Salsa(x, input.Slice(i * 16, 16));
            x.CopyTo(output.Slice((i / 2 + (i & 1) * r) * 16, 16));
        }
    }

    private static void Salsa(Span<uint> x, ReadOnlySpan<uint> add)
    {
        for (int i = 0; i < 16; i++) x[i] ^= add[i];
        uint a0 = x[0], a1 = x[1], a2 = x[2], a3 = x[3], a4 = x[4], a5 = x[5], a6 = x[6], a7 = x[7], a8 = x[8], a9 = x[9], b0 = x[10], b1 = x[11], b2 = x[12], b3 = x[13], b4 = x[14], b5 = x[15];
        for (int i = 0; i < 4; i++)
        {
            a4 ^= Rot(a0 + b2, 7); a8 ^= Rot(a4 + a0, 9); b2 ^= Rot(a8 + a4, 13); a0 ^= Rot(b2 + a8, 18);
            a9 ^= Rot(a5 + a1, 7); b3 ^= Rot(a9 + a5, 9); a1 ^= Rot(b3 + a9, 13); a5 ^= Rot(a1 + b3, 18);
            b4 ^= Rot(b0 + a6, 7); a2 ^= Rot(b4 + b0, 9); a6 ^= Rot(a2 + b4, 13); b0 ^= Rot(a6 + a2, 18);
            a3 ^= Rot(b5 + b1, 7); a7 ^= Rot(a3 + b5, 9); b1 ^= Rot(a7 + a3, 13); b5 ^= Rot(b1 + a7, 18);
            a1 ^= Rot(a0 + a3, 7); a2 ^= Rot(a1 + a0, 9); a3 ^= Rot(a2 + a1, 13); a0 ^= Rot(a3 + a2, 18);
            a6 ^= Rot(a5 + a4, 7); a7 ^= Rot(a6 + a5, 9); a4 ^= Rot(a7 + a6, 13); a5 ^= Rot(a4 + a7, 18);
            b1 ^= Rot(b0 + a9, 7); a8 ^= Rot(b1 + b0, 9); a9 ^= Rot(a8 + b1, 13); b0 ^= Rot(a9 + a8, 18);
            b2 ^= Rot(b5 + b4, 7); b3 ^= Rot(b2 + b5, 9); b4 ^= Rot(b3 + b2, 13); b5 ^= Rot(b4 + b3, 18);
        }
        x[0] += a0; x[1] += a1; x[2] += a2; x[3] += a3; x[4] += a4; x[5] += a5; x[6] += a6; x[7] += a7; x[8] += a8; x[9] += a9; x[10] += b0; x[11] += b1; x[12] += b2; x[13] += b3; x[14] += b4; x[15] += b5;
    }

    private static uint Rot(uint value, int bits) => BitOperations.RotateLeft(value, bits);
}
