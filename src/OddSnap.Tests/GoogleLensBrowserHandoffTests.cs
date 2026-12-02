using OddSnap.Services;
using Xunit;

namespace OddSnap.Tests;

public class GoogleLensBrowserHandoffTests
{
    [Fact]
    public void PagePostsSelectedImageToGoogleWithoutPublicHost()
    {
        var page = GoogleLensBrowserHandoff.BuildPage("YWJj", 640, 480);
        Assert.Contains("https://lens.google.com/v3/upload", page);
        Assert.Contains("name=\"encoded_image\"", page);
        Assert.Contains("atob('YWJj')", page);
        Assert.Contains("new DataTransfer()", page);
        Assert.Contains("'vpw', '640'", page);
        Assert.Contains("'vph', '480'", page);
        Assert.DoesNotContain("clipboard", page, System.StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("imgur", page);
    }
}
