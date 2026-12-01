using OddSnap.Services;
using Xunit;

namespace OddSnap.Tests;

public class GoogleLensBrowserHandoffTests
{
    [Fact]
    public void PagePostsSelectedImageToGoogleWithoutPublicHost()
    {
        var page = GoogleLensBrowserHandoff.BuildPage("YWJj");
        Assert.Contains("https://www.google.com/searchbyimage/upload", page);
        Assert.Contains("name=\"encoded_image\"", page);
        Assert.Contains("atob('YWJj')", page);
        Assert.Contains("new DataTransfer()", page);
        Assert.DoesNotContain("imgur", page);
    }
}
