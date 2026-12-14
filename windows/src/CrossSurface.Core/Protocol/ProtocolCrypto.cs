using System.Security.Cryptography;
using System.Text;

namespace CrossSurface.Core.Protocol;

/// <summary>
/// Provides pairing challenge-response authentication (HMAC-SHA256) and
/// per-frame AES-256-GCM authenticated encryption over Wi-Fi.
/// </summary>
public static class ProtocolCrypto
{
    private static readonly byte[] AuthDomain = Encoding.UTF8.GetBytes("CrossSurface-Auth-v1");
    private static readonly byte[] SessionDomain = Encoding.UTF8.GetBytes("CrossSurface-Session-AES256-v1");

    public static byte[] DerivePinKey(string pairingPin)
    {
        return SHA256.HashData(Encoding.UTF8.GetBytes(pairingPin.Trim()));
    }

    public static byte[] ComputeAuthHmac(string pairingPin, ReadOnlySpan<byte> serverNonce, ReadOnlySpan<byte> clientNonce)
    {
        byte[] key = DerivePinKey(pairingPin);
        using var hmac = new HMACSHA256(key);
        byte[] input = new byte[serverNonce.Length + clientNonce.Length + AuthDomain.Length];
        serverNonce.CopyTo(input.AsSpan(0, serverNonce.Length));
        clientNonce.CopyTo(input.AsSpan(serverNonce.Length, clientNonce.Length));
        AuthDomain.CopyTo(input.AsSpan(serverNonce.Length + clientNonce.Length));
        return hmac.ComputeHash(input);
    }

    public static bool VerifyAuthHmac(
        string pairingPin,
        ReadOnlySpan<byte> serverNonce,
        ReadOnlySpan<byte> clientNonce,
        ReadOnlySpan<byte> candidateHmac)
    {
        byte[] expected = ComputeAuthHmac(pairingPin, serverNonce, clientNonce);
        return CryptographicOperations.FixedTimeEquals(expected, candidateHmac);
    }

    public static byte[] DeriveSessionAesKey(string pairingPin, ReadOnlySpan<byte> serverNonce, ReadOnlySpan<byte> clientNonce)
    {
        byte[] pinKey = DerivePinKey(pairingPin);
        using var hmac = new HMACSHA256(pinKey);
        byte[] info = new byte[serverNonce.Length + clientNonce.Length + SessionDomain.Length];
        serverNonce.CopyTo(info.AsSpan(0, serverNonce.Length));
        clientNonce.CopyTo(info.AsSpan(serverNonce.Length, clientNonce.Length));
        SessionDomain.CopyTo(info.AsSpan(serverNonce.Length + clientNonce.Length));
        return hmac.ComputeHash(info); // 32 bytes = AES-256
    }

    /// <summary>
    /// Encrypts plaintext using AES-256-GCM: output format = [12B nonce][ciphertext][16B tag].
    /// </summary>
    public static byte[] EncryptGcm(ReadOnlySpan<byte> aesKey, ReadOnlySpan<byte> plaintext, ReadOnlySpan<byte> associatedData = default)
    {
        byte[] nonce = RandomNumberGenerator.GetBytes(12);
        byte[] output = new byte[12 + plaintext.Length + 16];
        nonce.CopyTo(output, 0);

        using var aes = new AesGcm(aesKey, 16);
        aes.Encrypt(
            nonce,
            plaintext,
            output.AsSpan(12, plaintext.Length),
            output.AsSpan(12 + plaintext.Length, 16),
            associatedData);
        return output;
    }

    public static byte[] DecryptGcm(ReadOnlySpan<byte> aesKey, ReadOnlySpan<byte> sealedPacket, ReadOnlySpan<byte> associatedData = default)
    {
        if (sealedPacket.Length < 28)
        {
            throw new CryptographicException("Encrypted frame too short.");
        }

        ReadOnlySpan<byte> nonce = sealedPacket[..12];
        int cipherLen = sealedPacket.Length - 28;
        ReadOnlySpan<byte> ciphertext = sealedPacket.Slice(12, cipherLen);
        ReadOnlySpan<byte> tag = sealedPacket.Slice(12 + cipherLen, 16);

        byte[] plaintext = new byte[cipherLen];
        using var aes = new AesGcm(aesKey, 16);
        aes.Decrypt(nonce, ciphertext, tag, plaintext, associatedData);
        return plaintext;
    }
}
