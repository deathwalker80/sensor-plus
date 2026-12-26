using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;

namespace SensorPlus.Core;

/// <summary>
/// The list of SHA-256 of a release is signed with a key that is not on GitHub: who gets into the account cannot make a release that this
/// program takes. The signature is the one of OpenSSH (ssh-keygen -Y sign), the public keys are in the file allowed_signers of the project.
/// </summary>
public static class ReleaseKey
{
    public const string Namespace = "sensor-plus-release";
    private const string Kind = "ecdsa-sha2-nistp256";

    /// <summary>The public keys this program was built with.</summary>
    public static IReadOnlyList<byte[]> Own { get; } = Keys(Text());

    private static string Text()
    {
        using Stream s = typeof(ReleaseKey).Assembly.GetManifestResourceStream("allowed_signers")!;
        using var r = new StreamReader(s);
        return r.ReadToEnd();
    }

    public static IReadOnlyList<byte[]> Keys(string allowedSigners) => allowedSigners.Split('\n')
        .Where(l => !l.StartsWith('#')).Select(l => l.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        .Select(w => (Words: w, At: Array.IndexOf(w, Kind))).Where(w => w.At >= 0 && w.At + 1 < w.Words.Length)
        .Select(w => Convert.FromBase64String(w.Words[w.At + 1])).ToList();

    public static bool Signed(byte[] file, string signature, IReadOnlyList<byte[]> keys)
    {
        try
        {
            string[] lines = signature.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
            if (lines.Length < 3 || lines[0] != "-----BEGIN SSH SIGNATURE-----" || lines[^1] != "-----END SSH SIGNATURE-----")
            {
                return false;
            }
            byte[] all = Convert.FromBase64String(string.Concat(lines[1..^1]));
            if (!all.AsSpan().StartsWith("SSHSIG"u8) || BinaryPrimitives.ReadUInt32BigEndian(all.AsSpan(6)) != 1)
            {
                return false;
            }
            int at = 10;
            byte[] key = Next(all, ref at);
            byte[] space = Next(all, ref at);
            byte[] reserved = Next(all, ref at);
            byte[] hash = Next(all, ref at);
            byte[] sealedBy = Next(all, ref at);
            if (at != all.Length)
            {
                return false;
            }
            byte[]? digest = Encoding.ASCII.GetString(hash) switch
            {
                "sha512" => SHA512.HashData(file),
                "sha256" => SHA256.HashData(file),
                _ => null,
            };
            if (digest == null || Encoding.ASCII.GetString(space) != Namespace || !keys.Any(k => k.AsSpan().SequenceEqual(key)))
            {
                return false;
            }
            byte[] signed = [.. "SSHSIG"u8, .. Piece(space), .. Piece(reserved), .. Piece(hash), .. Piece(digest)];

            at = 0;
            if (Encoding.ASCII.GetString(Next(key, ref at)) != Kind || Encoding.ASCII.GetString(Next(key, ref at)) != "nistp256")
            {
                return false;
            }
            byte[] point = Next(key, ref at);
            if (point.Length != 65 || point[0] != 4)
            {
                return false;
            }
            at = 0;
            if (Encoding.ASCII.GetString(Next(sealedBy, ref at)) != Kind)
            {
                return false;
            }
            byte[] pair = Next(sealedBy, ref at);
            at = 0;
            byte[] rs = [.. Number(Next(pair, ref at)), .. Number(Next(pair, ref at))];
            using ECDsa dsa = ECDsa.Create(new ECParameters { Curve = ECCurve.NamedCurves.nistP256, Q = new ECPoint { X = point[1..33], Y = point[33..] } });
            return dsa.VerifyData(signed, rs, HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation);
        }
        catch (Exception e) when (e is FormatException or ArgumentException or CryptographicException or OverflowException)
        {
            return false;
        }
    }

    private static byte[] Next(byte[] from, ref int at)
    {
        int n = checked((int)BinaryPrimitives.ReadUInt32BigEndian(from.AsSpan(at)));
        byte[] piece = from.AsSpan(at + 4, n).ToArray();
        at += 4 + n;
        return piece;
    }

    private static byte[] Piece(byte[] b)
    {
        byte[] all = new byte[4 + b.Length];
        BinaryPrimitives.WriteInt32BigEndian(all, b.Length);
        b.CopyTo(all, 4);
        return all;
    }

    /// <summary>To 32 bytes: OpenSSH leaves out zeros in front, or puts one more.</summary>
    private static byte[] Number(byte[] b)
    {
        ReadOnlySpan<byte> n = b.AsSpan().TrimStart((byte)0);
        if (n.Length > 32)
        {
            throw new FormatException();
        }
        byte[] all = new byte[32];
        n.CopyTo(all.AsSpan(32 - n.Length));
        return all;
    }
}
