using WindowsDock.Core;
using WindowsDock.UI;

namespace WindowsDock.Tests;

public class AuthenticodeTrustTests
{
    [Fact]
    public void Package_signed_with_running_certificate_is_trusted()
    {
        Assert.True(Authenticode.IsTrustedThumbprint("AB12CD34", "ab12cd34", null));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Missing_package_certificate_is_rejected(string? actual)
    {
        Assert.False(Authenticode.IsTrustedThumbprint(actual, "AB12CD34", new[] { "FF00" }));
    }

    [Fact]
    public void Rotation_certificate_from_whitelist_is_accepted()
    {
        Assert.True(Authenticode.IsTrustedThumbprint("FF00AA", "AB12CD34", new[] { " bb11 ", "ff00aa" }));
    }

    [Fact]
    public void Unknown_certificate_or_missing_running_certificate_is_rejected()
    {
        Assert.False(Authenticode.IsTrustedThumbprint("DEAD00", "AB12CD34", new[] { "FF00AA" }));
        Assert.False(Authenticode.IsTrustedThumbprint("DEAD00", null, null));
    }

    [Theory]
    [InlineData(true, true, true)]
    [InlineData(false, true, false)]
    [InlineData(true, false, false)]
    [InlineData(false, false, false)]
    public void Keylog_only_records_keys_in_debug_builds(bool requested, bool debugBuild, bool expected)
    {
        Assert.Equal(expected, KeyLauncher.ResolveKeyLog(requested, debugBuild));
    }
}
