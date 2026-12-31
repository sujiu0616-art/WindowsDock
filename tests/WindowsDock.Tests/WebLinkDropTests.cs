using System.IO;
using System.Text;
using WindowsDock.Core;

namespace WindowsDock.Tests;

public class WebLinkDropTests
{
    [Theory]
    [InlineData("chrome", "chrome")]
    [InlineData("MsEdge", "edge")]
    [InlineData("firefox", "firefox")]
    [InlineData("brave", "brave")]
    [InlineData("explorer", null)]
    [InlineData(null, null)]
    public void Maps_supported_source_browsers(string? process, string? browser) =>
        Assert.Equal(browser, WebApps.BrowserFromProcessName(process));

    [Fact]
    public void Dropping_again_updates_both_browser_preferences_without_duplicate()
    {
        var config = new DockConfig();
        Assert.True(LaunchpadPins.EnsureDroppedWebApp(config, "https://example.com/", "icon.png", "edge"));
        Assert.Equal("edge", Assert.Single(config.Items).WebBrowser);
        Assert.Equal("edge", Assert.Single(config.LaunchpadItems).WebBrowser);
        Assert.True(LaunchpadPins.EnsureDroppedWebApp(config, "https://example.com/", "other.png", "chrome"));
        Assert.Equal("chrome", Assert.Single(config.Items).WebBrowser);
        Assert.Equal("chrome", Assert.Single(config.LaunchpadItems).WebBrowser);
        Assert.Equal("icon.png", config.Items[0].IconPath);
        Assert.False(LaunchpadPins.EnsureDroppedWebApp(config, "https://example.com/", "other.png", "chrome"));
    }
    [Theory]
    [InlineData("UniformResourceLocatorW")]
    [InlineData("UniformResourceLocator")]
    [InlineData("text/x-moz-url")]
    [InlineData("UnicodeText")]
    [InlineData("Text")]
    public void Recognizes_browser_url_strings(string format)
    {
        Assert.True(WebLinkDrop.TryRead(f => f == format ? "  https://Example.com/path\r\nTitle\0" : null, out var url));
        Assert.Equal("https://example.com/path", url);
    }

    [Fact]
    public void Reads_unicode_stream_and_restores_its_position()
    {
        using var stream = new MemoryStream(Encoding.Unicode.GetBytes("https://example.com/\0"));
        stream.Position = 2;
        Assert.True(WebLinkDrop.TryRead(f => f == "UniformResourceLocatorW" ? stream : null, out var url));
        Assert.Equal("https://example.com/", url);
        Assert.Equal(2, stream.Position);
    }

    [Fact]
    public void Reads_html_anchor_and_decodes_entities()
    {
        const string html = "<link href='https://styles.example/'><a href=\"https://example.com/?a=1&amp;b=2\">Example</a>";
        Assert.True(WebLinkDrop.TryRead(f => f == "HTML Format" ? html : null, out var url));
        Assert.Equal("https://example.com/?a=1&b=2", url);
    }

    [Fact]
    public void Uri_list_skips_comments()
    {
        Assert.True(WebLinkDrop.TryRead(f => f == "text/uri-list" ? "# comment\r\nhttps://example.com/" : null, out _));
    }

    [Theory]
    [InlineData("file:///C:/test.txt")]
    [InlineData("javascript:alert(1)")]
    [InlineData("example.com")]
    [InlineData("C:\\test.txt")]
    public void Rejects_non_http_links(string text) =>
        Assert.False(WebLinkDrop.TryRead(f => f == "UnicodeText" ? text : null, out _));

    [Fact]
    public void Existing_launchpad_entry_is_reused_and_pinned_once()
    {
        var config = new DockConfig();
        config.LaunchpadItems.Add(new DockItemConfig { Name = "My site", Target = "https://example.com/", Url = "https://example.com/", IconPath = "custom.png" });
        Assert.True(LaunchpadPins.EnsureDroppedWebApp(config, "https://example.com/", "default.png"));
        var dock = Assert.Single(config.Items);
        Assert.Equal("My site", dock.Name);
        Assert.Equal("custom.png", dock.IconPath);
        Assert.False(LaunchpadPins.EnsureDroppedWebApp(config, "https://example.com/", "default.png"));
        Assert.Single(config.LaunchpadItems);
        Assert.Single(config.Items);
    }

    [Fact]
    public void New_link_is_added_to_both_locations()
    {
        var config = new DockConfig();
        Assert.True(LaunchpadPins.EnsureDroppedWebApp(config, "https://example.com/", "icon.png"));
        Assert.Equal("https://example.com/", Assert.Single(config.Items).Url);
        Assert.Equal("https://example.com/", Assert.Single(config.LaunchpadItems).Url);
    }
}
