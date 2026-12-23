using GitRepoSync.Core.Repos;

namespace GitRepoSync.Tests.Repos;

public sealed class ConfigLocationTests
{
    private static readonly string FromEnvironment = Path.Join(Path.GetTempPath(), "env", "repos.json");
    private static readonly string Explicit = Path.Join(Path.GetTempPath(), "explicit", "repos.json");

    [Fact]
    public void Resolve_ShouldUseExplicitPath_WhenGivenEvenIfEnvironmentVariableIsSet()
    {
        var path = ConfigLocation.Resolve(Explicit, Environment(ConfigLocation.EnvironmentVariable, FromEnvironment));

        Assert.Equal(Explicit, path);
    }

    [Fact]
    public void Resolve_ShouldUseEnvironmentVariable_WhenNoExplicitPathIsGiven()
    {
        var path = ConfigLocation.Resolve(null, Environment(ConfigLocation.EnvironmentVariable, FromEnvironment));

        Assert.Equal(FromEnvironment, path);
    }

    [Fact]
    public void Resolve_ShouldUseUserConfigFolder_WhenNothingIsConfigured()
    {
        var path = ConfigLocation.Resolve(null, Environment());

        Assert.EndsWith(Path.Join("grsync", "repos.json"), path);
        Assert.True(Path.IsPathFullyQualified(path));
    }

    [Fact]
    public void Resolve_ShouldUseXdgConfigHome_WhenSetOnUnix()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "XDG_CONFIG_HOME applies to Unix only.");
        var xdg = Path.Join(Path.GetTempPath(), "xdg");

        var path = ConfigLocation.Resolve(null, Environment("XDG_CONFIG_HOME", xdg));

        Assert.Equal(Path.Join(xdg, "grsync", "repos.json"), path);
    }

    private static Func<string, string?> Environment(params string[] nameValuePairs)
    {
        var values = nameValuePairs.Chunk(2).ToDictionary(pair => pair[0], pair => pair[1]);
        return name => values.GetValueOrDefault(name);
    }
}
