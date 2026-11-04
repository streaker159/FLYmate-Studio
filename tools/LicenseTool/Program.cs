using FlightStudio.Core.Licensing;

// FLYmate Studio beta-code generator — DEVELOPER ONLY, never shipped.
//
//   dotnet run --project tools\LicenseTool -- gen --count 10 --start 276
//   dotnet run --project tools\LicenseTool -- hash --code FM-0251-8TKN
//
// "gen" prints new codes (give one per tester, keep your own list) and the
// hash lines to add to src\Core\Licensing\BetaAccess.cs ValidCodeHashes.
// To revoke a code, delete its hash line and ship an update.

string? Arg(string name)
{
    int i = Array.IndexOf(args, "--" + name);
    return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
}

switch (args.FirstOrDefault())
{
    case "gen":
    {
        int count = int.TryParse(Arg("count"), out var c) ? c : 10;
        int start = int.TryParse(Arg("start"), out var s) ? s : 276;
        const string alphabet = "ABCDEFGHJKMNPQRSTUVWXYZ23456789";
        using var random = System.Security.Cryptography.RandomNumberGenerator.Create();

        var codes = new List<string>();
        for (int i = 0; i < count; i++)
        {
            var suffix = new char[4];
            var buffer = new byte[4];
            random.GetBytes(buffer);
            for (int j = 0; j < 4; j++)
            {
                suffix[j] = alphabet[buffer[j] % alphabet.Length];
            }

            codes.Add($"FM-{start + i:D4}-{new string(suffix)}");
        }

        Console.WriteLine("New beta codes (give ONE per tester, keep this list private):");
        foreach (var code in codes)
        {
            Console.WriteLine($"  {code}");
        }

        Console.WriteLine();
        Console.WriteLine("Hash lines to add to BetaAccess.ValidCodeHashes:");
        foreach (var code in codes)
        {
            Console.WriteLine($"        \"{BetaAccess.HashCode(code)}\",");
        }

        break;
    }

    case "hash":
    {
        var code = Arg("code");
        if (code is null)
        {
            Console.Error.WriteLine("Usage: hash --code FM-XXXX-XXXX");
            Environment.Exit(1);
        }

        Console.WriteLine($"\"{BetaAccess.HashCode(code)}\",");
        Console.WriteLine($"Currently valid in app: {BetaAccess.IsValidCode(code)}");
        break;
    }

    default:
        Console.WriteLine("Commands: gen [--count 10] [--start 276] | hash --code FM-XXXX-XXXX");
        break;
}
