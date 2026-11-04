using System.Security.Cryptography;
using System.Text;

namespace FlightStudio.Core.Licensing;

/// <summary>
/// Stable, privacy-friendly machine identity used to lock activations to one PC.
/// Derived from the Windows machine GUID — never sent anywhere; the user reads
/// it from the activation screen and sends it to the developer manually.
/// </summary>
public static class MachineFingerprint
{
    // No I/O/0/1 to avoid read-aloud mistakes.
    private const string Alphabet = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";

    public static string GetMachineCode()
    {
        string seed = string.Empty;

        try
        {
            if (OperatingSystem.IsWindows())
            {
                using var key = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(
                    @"SOFTWARE\Microsoft\Cryptography");
                seed = key?.GetValue("MachineGuid") as string ?? string.Empty;
            }
        }
        catch (Exception)
        {
            // fall through to fallback
        }

        if (seed.Length == 0)
        {
            seed = Environment.MachineName + "|" + Environment.UserName;
        }

        var hash = SHA256.HashData(Encoding.UTF8.GetBytes("FLYmateStudio:" + seed));

        var sb = new StringBuilder(10);
        for (int i = 0; i < 10; i++)
        {
            sb.Append(Alphabet[hash[i] % Alphabet.Length]);
        }

        var s = sb.ToString();
        return $"FM-{s[..5]}-{s[5..]}";
    }
}
