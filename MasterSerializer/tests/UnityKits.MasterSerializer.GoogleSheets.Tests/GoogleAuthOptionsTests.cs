using System;
using NUnit.Framework;

namespace UnityKits.MasterSerializer.GoogleSheets.Tests;

public class GoogleAuthOptionsTests
{
    [Test]
    public void OAuthConstructor_SetsDefaultsAndCacheKey()
    {
        var options = new GoogleAuthOptions("secret.json", "tokens");

        Assert.That(options.Mode, Is.EqualTo(GoogleAuthMode.OAuthUser));
        Assert.That(options.ClientSecretPath, Is.EqualTo("secret.json"));
        Assert.That(options.TokenStorePath, Is.EqualTo("tokens"));
        Assert.That(options.ApplicationName, Is.EqualTo("MasterSerializer"));
        Assert.That(options.UserId, Is.EqualTo("masterserializer-user"));
        Assert.That(options.CacheKey, Does.StartWith("oauth|"));
    }

    [Test]
    public void FromServiceAccount_SetsServiceAccountMode()
    {
        var options = GoogleAuthOptions.FromServiceAccount("sa.json", "MyApp");

        Assert.That(options.Mode, Is.EqualTo(GoogleAuthMode.ServiceAccount));
        Assert.That(options.ServiceAccountJsonPath, Is.EqualTo("sa.json"));
        Assert.That(options.ApplicationName, Is.EqualTo("MyApp"));
        Assert.That(options.CacheKey, Does.StartWith("sa|"));
    }

    [Test]
    public void FromServiceAccount_EmptyPath_Throws()
    {
        Assert.Throws<ArgumentException>(() => GoogleAuthOptions.FromServiceAccount(""));
    }
}
