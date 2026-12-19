using SerbianJobFinder.Services;
using Xunit;

namespace WebApplication1.Tests;

public sealed class SourceHostTests
{
    [Theory]
    [InlineData("https://helloworld.rs/posao/1", true)]
    [InlineData("https://www.helloworld.rs/posao/1", true)]
    [InlineData("http://HELLOWORLD.RS/posao/1", true)]
    [InlineData("https://helloworld.rs./posao/1", true)]
    [InlineData("https://evilhelloworld.rs/posao/1", false)]
    [InlineData("https://helloworld.rs.evil.example/posao/1", false)]
    [InlineData("https://helloworld.rs@evil.example/posao/1", false)]
    [InlineData("ftp://helloworld.rs/posao/1", false)]
    [InlineData("//helloworld.rs/posao/1", false)]
    [InlineData("/posao/1", false)]
    public void IsAllowed_RestrictsToHttpHostAndSubdomains(string input, bool expected)
    {
        var uri = new Uri(input, UriKind.RelativeOrAbsolute);

        Assert.Equal(expected, SourceHost.IsAllowed(uri, "helloworld.rs"));
    }
}
