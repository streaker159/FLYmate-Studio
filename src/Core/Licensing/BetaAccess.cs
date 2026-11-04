using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace FlightStudio.Core.Licensing;

/// <summary>A stored activation: who unlocked the app, with which code, on which PC.</summary>
public sealed record ActivationRecord(string Email, string Code, string Machine, DateTimeOffset Activated);

/// <summary>
/// Simple beta access control (spec SS17, beta scope):
/// the developer hands each tester ONE short code (e.g. FM-0251-8TKN).
/// The app embeds only salted SHA-256 hashes of valid codes - the codes
/// themselves cannot be read out of the executable. On activation the record
/// is bound to this PC's fingerprint and stored DPAPI-protected, so copying
/// the licence file to another computer does not unlock it.
/// Full account login / server-verified licensing arrives for the commercial release.
/// </summary>
public static class BetaAccess
{
    private const string Salt = "FLYmateStudio-beta-2026";

    /// <summary>Salted hashes of valid beta codes. Remove a line to revoke that code.</summary>
    private static readonly string[] ValidCodeHashes =
    [
        "x8zRxe6txIlSOKuVeByHau+1taByZKGPQBziM+fdTRk=",
        "6JMmZ8Bn4zbYDJoa1S4e7GEFL39JtgRbeG4yQgoaI9o=",
        "x6zvQzk5o4DWrJjUrfdWLDidkgUyROBM6a/k2+mWuDk=",
        "SYnL8fJuB/7TKWSi3z08kDTvS1LJNpOCVIOfuUxwW9s=",
        "rqiqLgdKwGj3bdLZWskSg+ehrd/iT46USEzn6dv0YRs=",
        "YC8JtYPY3PcUvn99s7/zb00O+RNkTOBgxOXIkUoiKqc=",
        "HGOBPIkpiQkD5O7Gg6O6g/NlJ7i19Nm8Pd+Deiwsppo=",
        "SH12BRtclXNViIqPM2qm4e2kJGP19Ea9FsAS90X+exY=",
        "mWtLI188DrqiT2/Cijm3QWzLeee2Lk/QRx3s9pK/3Ks=",
        "xgdeaqOONk90nQEEtJ7W+SinJi5GPhDpWzncpnTK5bg=",
        "6WDGUO2SsnFug+qhGswaD9KP7IeKObV9OXPqJtss4sw=",
        "1XRij2u7wUXX049uxQHPL1jyv/ZlCkENU17/ypLkPl4=",
        "KFRfnqncmVqy4B0S1bKRN0FGmU3/9WvIuZcxMzYoZ90=",
        "Da6CuwwS+BU29dA1kiLWXv0vAJfmWooZx2Y1XZhXEgo=",
        "5GFHREd8S2Inp5tf9GZGzsd2I0W0P5hnYHnfTExmBTE=",
        "fGTMhTPU9sbMC3GNdjnGU9oDIXF8KYrbH21V1jj3MOw=",
        "QccqXfVp8Bnh2dGghjML9D2yupDy//bb7/yo+Jie0fo=",
        "86CcHME178GmZr/qgQOQZDKaUaotok/ILQMaT5xLjcs=",
        "3rg5kQLZA4ydgGexvqRRG6FjkwcoDUEC1SqZXICWK9s=",
        "0lukv45t17+/XVkeLGT8azCRzg7RMW40UODHokybarU=",
        "bP+cDC55vwC3EOfynzKpxXw0wcwqr0nE/TPwaSNQo0c=",
        "MBnNEr+N5MjHWb7Yr/1ymNHD0JRMp1r2t+I0XOKPf3I=",
        "QpCuL5IgwVAuVd/QqcHHL3bsVZu1ZLEAInmwWaxg0wQ=",
        "HdK6DXQW/V7xM/vlVlFY4+s/+KI7KV3UIXo0hrA8JCk=",
        "v38B0/mzHprER3mUwnTjUMYZHoX9zpQIrzapovgm1KY=",
    ];

    private static string ActivationFilePath => Path.Combine(AppPaths.DataDirectory, "license.dat");

    public static string Normalize(string code) =>
        code.Replace("-", string.Empty).Replace(" ", string.Empty).Trim().ToUpperInvariant();

    public static string HashCode(string code)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(Salt + ":" + Normalize(code)));
        return Convert.ToBase64String(bytes);
    }

    public static bool IsValidCode(string code) =>
        code.Trim().Length > 0 && ValidCodeHashes.Contains(HashCode(code));

    /// <summary>Validates and stores the activation for this machine. Returns null on success, or an error message.</summary>
    public static string? Activate(string email, string code)
    {
        email = email.Trim();

        if (email.Length < 5 || !email.Contains('@') || !email.Contains('.'))
        {
            return "Please enter a valid email address.";
        }

        if (!IsValidCode(code))
        {
            return "That access code is not valid. Check it and try again, or ask for a new one.";
        }

        var record = new ActivationRecord(
            email, Normalize(code), MachineFingerprint.GetMachineCode(), DateTimeOffset.UtcNow);

        Directory.CreateDirectory(AppPaths.DataDirectory);
        var json = JsonSerializer.SerializeToUtf8Bytes(record);
        File.WriteAllBytes(ActivationFilePath,
            ProtectedData.Protect(json, null, DataProtectionScope.CurrentUser));

        return null;
    }

    /// <summary>True when a valid activation exists for THIS machine.</summary>
    public static bool TryGetActivation(out ActivationRecord? record)
    {
        record = null;

        try
        {
            if (!File.Exists(ActivationFilePath))
            {
                return false;
            }

            var json = ProtectedData.Unprotect(
                File.ReadAllBytes(ActivationFilePath), null, DataProtectionScope.CurrentUser);
            record = JsonSerializer.Deserialize<ActivationRecord>(json);

            return record is not null
                && record.Machine == MachineFingerprint.GetMachineCode()
                && ValidCodeHashes.Contains(HashCode(record.Code));
        }
        catch (Exception)
        {
            return false;
        }
    }

    public static void Deactivate()
    {
        try
        {
            if (File.Exists(ActivationFilePath))
            {
                File.Delete(ActivationFilePath);
            }
        }
        catch (Exception)
        {
        }
    }
}
