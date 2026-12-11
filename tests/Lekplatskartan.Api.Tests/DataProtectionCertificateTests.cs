using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Xml.Linq;
using Lekplatskartan.Api.Deployment;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.DataProtection.KeyManagement;
using Microsoft.AspNetCore.DataProtection.Repositories;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Lekplatskartan.Api.Tests;

public sealed class DataProtectionCertificateTests
{
    internal static readonly string TestPassword = Convert.ToHexString(RandomNumberGenerator.GetBytes(24));

    [Fact]
    public void Wraps_keys_and_decrypts_pre_rotation_payloads()
    {
        var now = DateTimeOffset.UtcNow;
        var originalPfx = CreatePfx(now.AddDays(-1), now.AddYears(1));
        var nextPfx = CreatePfx(now.AddDays(-1), now.AddYears(2));
        var repository = new MemoryKeyRepository();

        using var original = new DataProtectionCertificates(Configure(originalPfx), required: true);
        using var first = CreateProvider(original, repository);
        var originalPayload = Protector(first).Protect("before rotation");
        AssertWrapped(Assert.Single(repository.GetAllElements()));

        var rotatedConfig = Configure(nextPfx);
        rotatedConfig["DataProtection:PreviousCertificatePfxBase64"] = originalPfx;
        rotatedConfig["DataProtection:PreviousCertificatePassword"] = TestPassword;
        using var rotated = new DataProtectionCertificates(rotatedConfig, required: true);
        using var second = CreateProvider(rotated, repository);
        Assert.Equal("before rotation", Protector(second).Unprotect(originalPayload));

        var freshRepository = new MemoryKeyRepository();
        using var writer = CreateProvider(rotated, freshRepository);
        var rotatedPayload = Protector(writer).Protect("after rotation");
        AssertWrapped(Assert.Single(freshRepository.GetAllElements()));
        using var currentOnly = new DataProtectionCertificates(Configure(nextPfx), required: true);
        using var restarted = CreateProvider(currentOnly, freshRepository);
        Assert.Equal("after rotation", Protector(restarted).Unprotect(rotatedPayload));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Certificate_is_required_only_in_production(bool production)
    {
        using var certificates = new DataProtectionCertificates(new ConfigurationManager(), production);
        Assert.Null(certificates.Current);
        Assert.Equal(production, certificates.Errors.Count > 0);
    }

    [Theory]
    [InlineData("missing-password")]
    [InlineData("bad-base64")]
    [InlineData("wrong-password")]
    [InlineData("missing-private-key")]
    [InlineData("expired")]
    [InlineData("not-yet-valid")]
    public void Rejects_invalid_current_certificate_without_secret_values(string problem)
    {
        var now = DateTimeOffset.UtcNow;
        var start = problem == "expired" ? now.AddDays(-3) : problem == "not-yet-valid" ? now.AddDays(1) : now.AddDays(-1);
        var end = problem == "expired" ? now.AddDays(-1) : now.AddYears(1);
        var pfx = problem == "bad-base64" ? "example-invalid-base64" :
            CreatePfx(start, end, includePrivateKey: problem != "missing-private-key");
        var config = Configure(pfx);
        if (problem is "missing-password" or "wrong-password")
        {
            config["DataProtection:CertificatePassword"] = problem == "missing-password" ? null : "example-invalid-password";
        }
        using var certificates = new DataProtectionCertificates(config, required: true);
        Assert.Null(certificates.Current);
        var error = Assert.Single(certificates.Errors);
        Assert.Contains("DataProtection:CertificatePfxBase64", error);
        Assert.DoesNotContain("example-invalid", error);
    }

    [Fact]
    public void Warns_when_the_current_certificate_will_expire_soon_and_accepts_expired_previous_certificate()
    {
        var now = DateTimeOffset.UtcNow;
        var config = Configure(CreatePfx(now.AddDays(-1), now.AddDays(25)));
        config["DataProtection:PreviousCertificatePfxBase64"] = CreatePfx(now.AddDays(-3), now.AddDays(-1));
        config["DataProtection:PreviousCertificatePassword"] = TestPassword;
        using var certificates = new DataProtectionCertificates(config, required: true);
        Assert.NotNull(certificates.Current);
        Assert.NotNull(certificates.Previous);
        Assert.Empty(certificates.Errors);
        Assert.Contains("expires within 30 days", Assert.Single(certificates.Warnings));
    }

    [Fact]
    public void Previous_certificate_requires_its_password()
    {
        var now = DateTimeOffset.UtcNow;
        var pfx = CreatePfx(now.AddDays(-1), now.AddYears(1));
        var config = Configure(pfx);
        config["DataProtection:PreviousCertificatePfxBase64"] = pfx;
        using var certificates = new DataProtectionCertificates(config, required: true);
        Assert.Contains("DataProtection:PreviousCertificatePassword", Assert.Single(certificates.Errors));
    }

    private static ConfigurationManager Configure(string pfx) => new()
    {
        ["DataProtection:CertificatePfxBase64"] = pfx,
        ["DataProtection:CertificatePassword"] = TestPassword
    };

    internal static string CreatePfx(DateTimeOffset start, DateTimeOffset end, bool includePrivateKey = true)
    {
        using var rsa = RSA.Create(2048);
        var request = new CertificateRequest("CN=Data Protection Test", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        using var cert = request.CreateSelfSigned(start, end);
        if (includePrivateKey)
        {
            return Convert.ToBase64String(cert.Export(X509ContentType.Pfx, TestPassword));
        }
        using var publicOnly = X509CertificateLoader.LoadCertificate(cert.RawData);
        return Convert.ToBase64String(publicOnly.Export(X509ContentType.Pfx, TestPassword));
    }

    private static ServiceProvider CreateProvider(DataProtectionCertificates certificates, IXmlRepository repository)
    {
        Assert.Empty(certificates.Errors);
        var services = new ServiceCollection();
        services.AddLogging();
        certificates.Configure(services.AddDataProtection().SetApplicationName("certificate-test"));
        services.Configure<KeyManagementOptions>(options => options.XmlRepository = repository);
        return services.BuildServiceProvider();
    }

    private static IDataProtector Protector(ServiceProvider services) =>
        services.GetRequiredService<IDataProtectionProvider>().CreateProtector("test-purpose");

    private static void AssertWrapped(XElement key) =>
        Assert.Contains(key.Descendants(), element => element.Name.LocalName == "EncryptedData");

    private sealed class MemoryKeyRepository : IXmlRepository
    {
        private readonly List<XElement> keys = [];
        public IReadOnlyCollection<XElement> GetAllElements() => keys.Select(key => new XElement(key)).ToArray();
        public void StoreElement(XElement element, string friendlyName) => keys.Add(new XElement(element));
    }
}
