using OddSnap.Services;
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
}
