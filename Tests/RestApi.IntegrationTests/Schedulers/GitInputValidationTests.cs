using HEAppE.HpcConnectionFramework.SystemCommands;
using Xunit;
using FluentAssertions;

namespace HEAppE.RestApi.IntegrationTests.Schedulers;

[Trait("Category", "Unit")]
public class GitInputValidationTests
{
    [Theory]
    [InlineData("https://github.com/It4innovations/HEAppE-scripts.git")]
    [InlineData("http://git.internal/heappe/scripts.git")]
    [InlineData("ssh://git@git.internal:2222/heappe/scripts.git")]
    [InlineData("git://git.internal/heappe/scripts.git")]
    [InlineData("file:///srv/git/heappe-scripts.git")]
    [InlineData("/srv/git/heappe-scripts.git")]
    [InlineData("git@github.com:It4innovations/HEAppE-scripts.git")]
    public void IsSafeGitRepositoryUrl_AcceptsSupportedTransports(string url)
    {
        LinuxCommands.IsSafeGitRepositoryUrl(url).Should().BeTrue();
    }

    [Theory]
    [InlineData("")]
    [InlineData("--upload-pack=touch /tmp/pwned")]
    [InlineData("-uevil")]
    [InlineData("ext::sh -c touch% /tmp/pwned")]
    [InlineData("https://github.com/x/y.git; rm -rf ~")]
    [InlineData("https://github.com/x/y.git\nid")]
    [InlineData("/srv/git/$(id).git")]
    [InlineData("relative/path.git")]
    public void IsSafeGitRepositoryUrl_RejectsUnsafeValues(string url)
    {
        LinuxCommands.IsSafeGitRepositoryUrl(url).Should().BeFalse();
    }

    [Theory]
    [InlineData("master", true)]
    [InlineData("release/v6.7.7", true)]
    [InlineData("-b", false)]
    [InlineData("master;id", false)]
    [InlineData("a b", false)]
    public void IsSafeGitBranch_ValidatesBranchNames(string branch, bool expected)
    {
        LinuxCommands.IsSafeGitBranch(branch).Should().Be(expected);
    }
}
