using Transom.App.Services;

namespace Transom.App.Tests.Services;

public class ImageUrlPolicyTests
{
    [Theory]
    [InlineData("https://avatars.example/alice.jpg")]
    [InlineData("http://avatars.example/alice.jpg")]
    public void Http_And_Https_AreLoadable(string url) => Assert.True(ImageUrlPolicy.IsHttpUrl(url));

    // The avatar rule: nothing but absolute http(s) ever reaches the image cache or a launcher.
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("/avatars/alice.jpg")]
    [InlineData("avatars/alice.jpg")]
    [InlineData("file:///C:/Users/me/secret.png")]
    [InlineData(@"\\server\share\a.png")]
    [InlineData("//server/share/a.png")]
    [InlineData("data:image/png;base64,AAAA")]
    [InlineData("ftp://host/a.png")]
    [InlineData("ms-appx:///Assets/AppIcon.ico")]
    [InlineData("javascript:alert(1)")]
    public void EverythingElse_IsNotLoadable(string? url) => Assert.False(ImageUrlPolicy.IsHttpUrl(url));
}