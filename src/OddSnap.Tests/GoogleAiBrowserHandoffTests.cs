using OddSnap.Services;
using Microsoft.Playwright;
using Xunit;

namespace OddSnap.Tests;

public class GoogleAiBrowserHandoffTests
{
    [Theory]
    [InlineData("https://www.google.com/ai?hl=en", true)]
    [InlineData("https://www.google.com/search?udm=50&hl=en", true)]
    [InlineData("https://www.google.com/search?q=cat", false)]
    [InlineData("https://accounts.google.com/signin", false)]
    [InlineData("https://www.google.com.example.org/ai", false)]
    [InlineData("http://www.google.com/ai", false)]
    public void OnlyGoogleAiModeReceivesImage(string url, bool expected)
        => Assert.Equal(expected, GoogleAiBrowserHandoff.IsGoogleAiPage(url));

    [Theory]
    [InlineData("image/*", false, true)]
    [InlineData("application/pdf,.png", false, true)]
    [InlineData("application/pdf", false, false)]
    [InlineData("image/*", true, false)]
    [InlineData(null, false, true)]
    public void InputAcceptsImage(string? accept, bool camera, bool expected)
        => Assert.Equal(expected, GoogleAiBrowserHandoff.AcceptsImage(accept, camera));

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BrowserAttachesImageBytesToComposerWithoutClipboard(bool dynamicMenu)
    {
        // Chrome is preinstalled on the Windows GitHub Actions runner.
        // Every request is fulfilled by a fixture; no real Google request is made.
        if (!string.Equals(Environment.GetEnvironmentVariable("GITHUB_ACTIONS"), "true", StringComparison.OrdinalIgnoreCase))
            return;

        using var playwright = await Playwright.CreateAsync();
        await using var browser = await playwright.Chromium.LaunchAsync(new() { Channel = "chrome", Headless = true });
        var page = await browser.NewPageAsync();
        var controls = dynamicMenu
            ? """
              <button aria-label="Image menu" onclick="this.hidden=true; document.getElementById('upload').hidden=false;">+</button>
              <button id="upload" hidden onclick="const input=document.createElement('input'); input.type='file'; input.accept='image/*'; input.id='image'; input.hidden=true; document.body.append(input); input.click();">Upload image</button>
              """
            : "<input id='image' type='file' accept='image/*'>";
        await page.RouteAsync("**/*", route => route.FulfillAsync(new()
        {
            Status = 200,
            ContentType = "text/html",
            Body = "<!doctype html><html><body>" + controls + "</body></html>"
        }));
        await page.GotoAsync("https://www.google.com/ai?hl=en");

        byte[] image = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+aLfsAAAAASUVORK5CYII=");
        Assert.True(await GoogleAiBrowserHandoff.TryAttachToComposerAsync(page, image, TimeSpan.FromSeconds(12)));
        var input = page.Locator("#image");
        Assert.Equal("screenshot.png", await input.EvaluateAsync<string>("el => el.files[0].name"));
        Assert.Equal("image/png", await input.EvaluateAsync<string>("el => el.files[0].type"));
        Assert.Equal(image.Length, await input.EvaluateAsync<int>("el => el.files[0].size"));
    }
}
