using System.IO.Pipelines;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Microsoft.AspNetCore.Connections;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Org.BouncyCastle.Security;
using Org.BouncyCastle.Tls;
using Org.BouncyCastle.Tls.Crypto;
using Org.BouncyCastle.Tls.Crypto.Impl.BC;

namespace McKuro.Companion;

// Windows Schannel 不能使用纯内存的临时私钥。用托管 TLS 保留同一份扫码证书，避免导入系统密钥库。
internal sealed class PhoneLoginTls(BcTlsCrypto crypto, X509Certificate2 certificate) : DefaultTlsServer(crypto)
{
    protected override ProtocolVersion[] GetSupportedVersions() => [ProtocolVersion.TLSv13, ProtocolVersion.TLSv12];

    protected override int[] GetSupportedCipherSuites() =>
        [CipherSuite.TLS_AES_128_GCM_SHA256, CipherSuite.TLS_ECDHE_ECDSA_WITH_AES_128_GCM_SHA256];

    public override TlsCredentials GetCredentials()
    {
        var leaf = crypto.CreateCertificate(certificate.RawData);
        var chain = TlsUtilities.IsTlsV13(m_context)
            ? new Certificate([], [new CertificateEntry(leaf, null)])
            : new Certificate([leaf]);
        using var key = certificate.GetECDsaPrivateKey()!;
        var bytes = key.ExportPkcs8PrivateKey();
        try
        {
            return new BcDefaultTlsCredentialedSigner(new TlsCryptoParameters(m_context), crypto,
                PrivateKeyFactory.CreateKey(bytes), chain, new SignatureAndHashAlgorithm(Org.BouncyCastle.Tls.HashAlgorithm.sha256, SignatureAlgorithm.ecdsa));
        }
        finally { CryptographicOperations.ZeroMemory(bytes); }
    }

    public static void Configure(ListenOptions endpoint, X509Certificate2 certificate, CancellationToken stop)
    {
        endpoint.Use(next => async connection =>
        {
            var raw = connection.Transport;
            var protocol = new TlsServerProtocol(raw.Input.AsStream(true), raw.Output.AsStream(true));
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(stop, connection.ConnectionClosed);
            timeout.CancelAfter(TimeSpan.FromSeconds(5));
            using var abort = timeout.Token.Register(connection.Abort);
            try
            {
                await Task.Run(() => protocol.Accept(new PhoneLoginTls(new BcTlsCrypto(), certificate)), timeout.Token).ConfigureAwait(false);
                timeout.CancelAfter(Timeout.InfiniteTimeSpan);
                connection.Features.Set<ITlsConnectionFeature>(new TlsConnectionFeature());
                connection.Transport = new SecurePipe(protocol.Stream);
                await next(connection).ConfigureAwait(false);
            }
            finally
            {
                connection.Transport = raw;
                protocol.Close();
            }
        });
    }

    private sealed class SecurePipe(Stream stream) : IDuplexPipe
    {
        public PipeReader Input { get; } = PipeReader.Create(stream, new StreamPipeReaderOptions(leaveOpen: true));
        public PipeWriter Output { get; } = PipeWriter.Create(stream, new StreamPipeWriterOptions(leaveOpen: true));
    }
}
