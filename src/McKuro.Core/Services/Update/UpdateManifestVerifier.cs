using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace McKuro.Core.Services.Update;

public sealed class UpdateManifestVerifier
{
    private readonly List<ECDsa> _keys = new();

    public UpdateManifestVerifier(IEnumerable<string> publicKeys)
    {
        foreach (var key in publicKeys)
        {
            var ecdsa = ECDsa.Create();
            var cleanedKey = key.Replace("-----BEGIN PUBLIC KEY-----", "")
                                .Replace("-----END PUBLIC KEY-----", "")
                                .Replace("\n", "")
                                .Replace("\r", "")
                                .Trim();
            
            try
            {
                var bytes = Convert.FromBase64String(cleanedKey);
                ecdsa.ImportSubjectPublicKeyInfo(bytes, out _);
                _keys.Add(ecdsa);
            }
            catch
            {
                throw new ArgumentException("Invalid public key format", nameof(publicKeys));
            }
        }
    }

    public bool Verify(ReadOnlySpan<byte> manifestBytes, ReadOnlySpan<byte> signatureBytes)
    {
        byte[]? sig = null;
        if (signatureBytes.Length > 0 && signatureBytes[0] != 0x30)
        {
            try
            {
                var base64 = Encoding.UTF8.GetString(signatureBytes);
                sig = Convert.FromBase64String(base64);
            }
            catch { }
        }
        
        var signatureToVerify = sig ?? signatureBytes.ToArray();

        foreach (var ecdsa in _keys)
        {
            if (ecdsa.VerifyData(manifestBytes, signatureToVerify, HashAlgorithmName.SHA256, DSASignatureFormat.Rfc3279DerSequence))
            {
                return true;
            }
        }
        return false;
    }

    public bool TryVerifyAndParse(ReadOnlySpan<byte> manifestBytes, ReadOnlySpan<byte> signatureBytes, out UpdateManifest? manifest)
    {
        if (!Verify(manifestBytes, signatureBytes))
        {
            manifest = null;
            return false;
        }

        try
        {
            manifest = JsonSerializer.Deserialize(manifestBytes, UpdateManifestJsonContext.Default.UpdateManifest);
            return manifest != null;
        }
        catch
        {
            manifest = null;
            return false;
        }
    }
}
