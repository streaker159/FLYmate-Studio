using FlightStudio.Core.Licensing;
using Xunit;

namespace FlightStudio.Tests.Unit;

public class BetaAccessTests
{
    [Theory]
    [InlineData("fm-0251-8tkn", "FM02518TKN")]
    [InlineData("FM 0251 8TKN", "FM02518TKN")]
    [InlineData("  FM-0251-8TKN  ", "FM02518TKN")]
    public void NormalizesCodesForTyposAndCase(string input, string expected)
    {
        Assert.Equal(expected, BetaAccess.Normalize(input));
    }

    [Fact]
    public void HashIsDeterministicAndFormatInsensitive()
    {
        Assert.Equal(BetaAccess.HashCode("FM-0251-8TKN"), BetaAccess.HashCode("fm 0251 8tkn"));
        Assert.NotEqual(BetaAccess.HashCode("FM-0251-8TKN"), BetaAccess.HashCode("FM-0251-8TKM"));
    }

    [Fact]
    public void RejectsUnknownAndEmptyCodes()
    {
        Assert.False(BetaAccess.IsValidCode("FM-9999-ZZZZ"));
        Assert.False(BetaAccess.IsValidCode(""));
        Assert.False(BetaAccess.IsValidCode("   "));
    }

    [Fact]
    public void ActivateRejectsBadEmailAndBadCode()
    {
        Assert.NotNull(BetaAccess.Activate("not-an-email", "FM-9999-ZZZZ"));
        Assert.NotNull(BetaAccess.Activate("a@b.co", "FM-9999-ZZZZ"));
    }

    [Fact]
    public void MachineCodeIsStableAndFormatted()
    {
        var a = MachineFingerprint.GetMachineCode();
        var b = MachineFingerprint.GetMachineCode();
        Assert.Equal(a, b);
        Assert.Matches(@"^FM-[A-Z2-9]{5}-[A-Z2-9]{5}$", a);
    }
}
