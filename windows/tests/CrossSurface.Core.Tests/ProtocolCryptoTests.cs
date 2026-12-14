using CrossSurface.Core.Protocol;

namespace CrossSurface.Core.Tests;

public sealed class ProtocolCryptoTests
{
    [Fact]
    public void AuthChallengeHmac_AcceptsMatchingPin_RejectsWrongPin()
    {
        byte[] serverNonce = [1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16];
        byte[] clientNonce = [16, 15, 14, 13, 12, 11, 10, 9, 8, 7, 6, 5, 4, 3, 2, 1];

        byte[] hmac = ProtocolCrypto.ComputeAuthHmac("482910", serverNonce, clientNonce);

        Assert.True(ProtocolCrypto.VerifyAuthHmac("482910", serverNonce, clientNonce, hmac));
        Assert.False(ProtocolCrypto.VerifyAuthHmac("000000", serverNonce, clientNonce, hmac));
    }

    [Fact]
    public void Aes256Gcm_RoundTripAndTamperDetection()
    {
        byte[] serverNonce = new byte[16];
        byte[] clientNonce = new byte[16];
        byte[] key = ProtocolCrypto.DeriveSessionAesKey("482910", serverNonce, clientNonce);
        byte[] payload = ProtocolCodec.EncodeMouseMoveRel(12, 45, -30, 999);

        byte[] encrypted = ProtocolCrypto.EncryptGcm(key, payload);
        byte[] decrypted = ProtocolCrypto.DecryptGcm(key, encrypted);

        Assert.Equal(payload, decrypted);

        encrypted[^1] ^= 0xFF; // Corrupt tag
        Assert.ThrowsAny<System.Security.Cryptography.CryptographicException>(
            () => ProtocolCrypto.DecryptGcm(key, encrypted));
    }
}
