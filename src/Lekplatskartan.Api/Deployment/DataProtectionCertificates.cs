using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Microsoft.AspNetCore.DataProtection;

namespace Lekplatskartan.Api.Deployment;

internal sealed class DataProtectionCertificates : IDisposable
{
    private readonly List<string> errors = [];
    private readonly List<string> warnings = [];

    public DataProtectionCertificates(IConfiguration config, bool required)
    {
        var now = DateTime.UtcNow;
        Current = Load(config, "Certificate", required, now, checkLifetime: true);
        Previous = Load(config, "PreviousCertificate", required: false, now, checkLifetime: false);
        if (!required && Previous is not null && Current is null && errors.Count == 0)
        {
            errors.Add("DataProtection:CertificatePfxBase64 and DataProtection:CertificatePassword are required when a previous certificate is configured.");
        }
    }

    public X509Certificate2? Current { get; }
    public X509Certificate2? Previous { get; }
    public IReadOnlyList<string> Errors => errors;
    public IReadOnlyList<string> Warnings => warnings;

    public void Configure(IDataProtectionBuilder protection)
    {
        if (Current is { } current)
        {
            protection.ProtectKeysWithCertificate(current);
            if (Previous is { } previous)
            {
                protection.UnprotectKeysWithAnyCertificate(current, previous);
            }
        }
    }

    public void Dispose()
    {
        Current?.Dispose();
        Previous?.Dispose();
    }

    private X509Certificate2? Load(IConfiguration config, string prefix, bool required, DateTime now, bool checkLifetime)
    {
        var pfxKey = $"DataProtection:{prefix}PfxBase64";
        var passwordKey = $"DataProtection:{prefix}Password";
        var pfx = config[pfxKey];
        var password = config[passwordKey];
        if (!required && pfx is null && password is null)
        {
            return null;
        }

        if (!ProductionOptions.Present(pfx) || !ProductionOptions.Present(password))
        {
            errors.Add($"{pfxKey} and {passwordKey} are required together.");
            return null;
        }

        X509Certificate2? certificate = null;
        try
        {
            var pfxBytes = Convert.FromBase64String(pfx!);
            try
            {
                certificate = X509CertificateLoader.LoadPkcs12(pfxBytes, password, X509KeyStorageFlags.EphemeralKeySet);
            }
            finally
            {
                CryptographicOperations.ZeroMemory(pfxBytes);
            }

            using var privateKey = certificate.GetRSAPrivateKey();
            if (privateKey is null)
            {
                errors.Add($"{pfxKey} must contain an RSA certificate with its private key.");
            }
            else if (checkLifetime && (certificate.NotBefore.ToUniversalTime() > now || certificate.NotAfter.ToUniversalTime() <= now))
            {
                errors.Add($"{pfxKey} must contain a currently valid certificate.");
            }
            else
            {
                if (checkLifetime && certificate.NotAfter.ToUniversalTime() <= now.AddDays(30))
                {
                    warnings.Add($"{pfxKey} expires within 30 days.");
                }
                var loaded = certificate;
                certificate = null;
                return loaded;
            }
        }
        catch (Exception error) when (error is FormatException or CryptographicException)
        {
            errors.Add($"{pfxKey} could not be loaded with {passwordKey}.");
        }
        finally
        {
            certificate?.Dispose();
        }

        return null;
    }
}
