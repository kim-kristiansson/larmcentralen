using Larmcentralen.Client.Core.Models;

namespace Larmcentralen.Client.Core.Tests;

public sealed class SharePointAnswerTests
{
    [Fact]
    public void The_file_the_script_writes_is_read()
        => Assert.Equal(new SharePointAnswer("t", "c", "p", "b!1"), SharePointAnswer.Parse(
            "\uFEFF" + """{ "TenantId": "t", "ClientId": "c", "CertificateThumbprint": "p", "DriveId": "b!1", "Library": "https://x", "WholeSite": false }"""));

    [Theory]
    [InlineData("")]
    [InlineData("hej")]
    [InlineData("[]")]
    [InlineData("null")]
    [InlineData("""{ "TenantId": "t" }""")]
    [InlineData("""{ "TenantId": 1 }""")]
    public void Anything_else_is_not_the_file(string text) => Assert.Null(SharePointAnswer.Parse(text));
}
