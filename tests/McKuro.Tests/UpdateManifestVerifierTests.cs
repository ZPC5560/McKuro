using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using McKuro.Core.Services.Update;
using Xunit;

namespace McKuro.Tests;

public sealed class UpdateManifestVerifierTests
{
    private static (ECDsa privateKey, string publicKeyBase64) GenerateKey()
    {
        var ecdsa = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var pubKey = ecdsa.ExportSubjectPublicKeyInfo();
        return (ecdsa, Convert.ToBase64String(pubKey));
    }

    [Fact]
    public void Verify_ValidSignature_ReturnsTrue()
    {
        var (key, pubKey) = GenerateKey();
        var verifier = new UpdateManifestVerifier(new[] { pubKey });
        var manifest = new UpdateManifest { Version = "1.0.0", Assets = new() };
        var manifestBytes = JsonSerializer.SerializeToUtf8Bytes(manifest);
        var signature = key.SignData(manifestBytes, HashAlgorithmName.SHA256, DSASignatureFormat.Rfc3279DerSequence);
        
        Assert.True(verifier.Verify(manifestBytes, signature));
    }

    [Fact]
    public void Verify_TamperedManifest_ReturnsFalse()
    {
        var (key, pubKey) = GenerateKey();
        var verifier = new UpdateManifestVerifier(new[] { pubKey });
        var manifest = new UpdateManifest { Version = "1.0.0", Assets = new() };
        var manifestBytes = JsonSerializer.SerializeToUtf8Bytes(manifest);
        var signature = key.SignData(manifestBytes, HashAlgorithmName.SHA256, DSASignatureFormat.Rfc3279DerSequence);
        
        var tampered = manifestBytes.ToArray();
        tampered[0] ^= 0x01;
        
        Assert.False(verifier.Verify(tampered, signature));
    }

    [Fact]
    public void Verify_MultiKeyRotation_ReturnsTrue()
    {
        var (key1, pubKey1) = GenerateKey();
        var (key2, pubKey2) = GenerateKey();
        var verifier = new UpdateManifestVerifier(new[] { pubKey1, pubKey2 });
        var manifest = new UpdateManifest { Version = "1.0.0", Assets = new() };
        var manifestBytes = JsonSerializer.SerializeToUtf8Bytes(manifest);
        
        var sig1 = key1.SignData(manifestBytes, HashAlgorithmName.SHA256, DSASignatureFormat.Rfc3279DerSequence);
        var sig2 = key2.SignData(manifestBytes, HashAlgorithmName.SHA256, DSASignatureFormat.Rfc3279DerSequence);
        
        Assert.True(verifier.Verify(manifestBytes, sig1));
        Assert.True(verifier.Verify(manifestBytes, sig2));
    }
}
