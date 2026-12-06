using System.Security.Cryptography;
using Org.BouncyCastle.Asn1.Sec;
using Org.BouncyCastle.Asn1.X509;
using Org.BouncyCastle.Crypto;
using Org.BouncyCastle.Crypto.Generators;
using Org.BouncyCastle.Crypto.Operators;
using Org.BouncyCastle.Crypto.Parameters;
using Org.BouncyCastle.Math;
using Org.BouncyCastle.Security;
using Org.BouncyCastle.Tls;
using Org.BouncyCastle.Tls.Crypto;
using Org.BouncyCastle.Tls.Crypto.Impl.BC;
using Org.BouncyCastle.X509;

namespace Rova.Core;

/// <summary>
/// TLS 1.3 written in managed code (BouncyCastle), so RovaLink behaves the same on every Windows version
/// and on the machine used for development. Windows' own TLS 1.3 server needs Windows 11.
/// </summary>
internal static class RovaTls
{
    public static readonly BcTlsCrypto SharedCrypto = new(new SecureRandom());

    public sealed record Identity(AsymmetricKeyParameter PrivateKey, Org.BouncyCastle.Tls.Certificate Chain, byte[] Fingerprint);

    public static Identity CreateIdentity(string commonName = "Rova Link")
    {
        var random = new SecureRandom();
        var generator = new ECKeyPairGenerator();
        generator.Init(new ECKeyGenerationParameters(SecObjectIdentifiers.SecP256r1, random));
        var pair = generator.GenerateKeyPair();
        var certificateGenerator = new X509V3CertificateGenerator();
        certificateGenerator.SetSerialNumber(BigInteger.ProbablePrime(120, random));
        var name = new X509Name("CN=" + commonName);
        certificateGenerator.SetIssuerDN(name);
        certificateGenerator.SetSubjectDN(name);
        certificateGenerator.SetNotBefore(DateTime.UtcNow.AddHours(-1));
        certificateGenerator.SetNotAfter(DateTime.UtcNow.AddDays(1));
        certificateGenerator.SetPublicKey(pair.Public);
        var certificate = certificateGenerator.Generate(new Asn1SignatureFactory("SHA256WITHECDSA", pair.Private, random));
        var der = certificate.GetEncoded();
        var tlsCertificate = new BcTlsCertificate(SharedCrypto, der);
        return new Identity(pair.Private, new Org.BouncyCastle.Tls.Certificate(TlsUtilities.EmptyBytes, new[] { new CertificateEntry(tlsCertificate, null) }),
                            SHA256.HashData(der));
    }

    internal sealed class Server : DefaultTlsServer
    {
        private readonly Identity _identity;
        public Server(Identity identity) : base(SharedCrypto) { _identity = identity; }

        protected override ProtocolVersion[] GetSupportedVersions() => ProtocolVersion.TLSv13.Only();

        public override TlsCredentials GetCredentials() =>
            new BcDefaultTlsCredentialedSigner(new TlsCryptoParameters(m_context), SharedCrypto, _identity.PrivateKey, _identity.Chain,
                SignatureScheme.GetSignatureAndHashAlgorithm(SignatureScheme.ecdsa_secp256r1_sha256));
    }

    internal sealed class Client : DefaultTlsClient
    {
        private readonly byte[] _fingerprint;
        public Client(byte[] fingerprint) : base(SharedCrypto) { _fingerprint = fingerprint; }

        protected override ProtocolVersion[] GetSupportedVersions() => ProtocolVersion.TLSv13.Only();

        public override TlsAuthentication GetAuthentication() => new Pin(_fingerprint);

        private sealed class Pin : TlsAuthentication
        {
            private readonly byte[] _fingerprint;
            public Pin(byte[] fingerprint) { _fingerprint = fingerprint; }

            public void NotifyServerCertificate(TlsServerCertificate serverCertificate)
            {
                var chain = serverCertificate.Certificate;
                if (chain.IsEmpty) throw new TlsFatalAlert(AlertDescription.bad_certificate);
                var digest = SHA256.HashData(chain.GetCertificateAt(0).GetEncoded());
                // Only the pinned certificate is trusted. Host names and issuers are not checked.
                if (!CryptographicOperations.FixedTimeEquals(digest, _fingerprint))
                    throw new TlsFatalAlert(AlertDescription.bad_certificate);
            }

            public TlsCredentials? GetClientCredentials(CertificateRequest certificateRequest) => null;
        }
    }
}
