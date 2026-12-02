using NUnit.Framework;

namespace UnityKits.MasterSheet.GoogleSync.Tests;

public class GoogleAuthOptionsTests
{
    [Test]
    public void FromOAuthUser_SetsModeAndPaths()
    {
        var options = GoogleAuthOptions.FromOAuthUser("secret.json", "./tokens");

        Assert.That(options.Mode, Is.EqualTo(GoogleAuthMode.OAuthUser));
        Assert.That(options.OAuthClientSecretPath, Is.EqualTo("secret.json"));
        Assert.That(options.TokenStoreDirectory, Is.EqualTo("./tokens"));
        Assert.That(options.ServiceAccountJsonPath, Is.Null);
        Assert.That(options.CacheKey, Does.StartWith("oauth|"));
    }

    [Test]
    public void FromServiceAccount_SetsModeAndPath()
    {
        var options = GoogleAuthOptions.FromServiceAccount("sa.json", applicationName: "CI");

        Assert.That(options.Mode, Is.EqualTo(GoogleAuthMode.ServiceAccount));
        Assert.That(options.ServiceAccountJsonPath, Is.EqualTo("sa.json"));
        Assert.That(options.OAuthClientSecretPath, Is.Null);
        Assert.That(options.ApplicationName, Is.EqualTo("CI"));
        Assert.That(options.CacheKey, Does.StartWith("sa|"));
    }

    [Test]
    public void LegacyConstructor_IsOAuthUser()
    {
        var options = new GoogleAuthOptions("c.json", "t");
        Assert.That(options.Mode, Is.EqualTo(GoogleAuthMode.OAuthUser));
    }
}
