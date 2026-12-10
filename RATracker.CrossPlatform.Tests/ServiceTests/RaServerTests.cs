using RATracker.WPF.Http;

namespace RATracker.Tests.ServiceTests;

/// <summary>
/// <see cref="RaServer"/>: RATRACKER_RA_SERVER is taken only for a server on this machine, since the key and the password
/// go there. It changes the process environment, so the fixture runs alone and puts the variable back.
/// </summary>
[TestFixture]
[NonParallelizable]
public class RaServerTests
{
    private const string Variable = "RATRACKER_RA_SERVER";
    private string? _saved;

    [SetUp]
    public void Save() => _saved = Environment.GetEnvironmentVariable(Variable);

    [TearDown]
    public void Restore() => Environment.SetEnvironmentVariable(Variable, _saved);

    [TestCase("http://127.0.0.1:5000/", "http://127.0.0.1:5000")]
    [TestCase("http://localhost:8080", "http://localhost:8080")]
    [TestCase("https://[::1]:443/", "https://[::1]:443")]
    public void AServerOnThisMachine_IsTaken(string value, string site)
    {
        Environment.SetEnvironmentVariable(Variable, value);
        Assert.That((RaServer.Override, RaServer.Site), Is.EqualTo((site, site)));
    }

    [TestCase("https://retroachievements.example")]
    [TestCase("http://192.168.1.20:5000")]
    [TestCase("http://127.0.0.1.example.com")]
    [TestCase("file:///C:/fake")]
    [TestCase("not a url")]
    [TestCase("")]
    public void AnyOtherValue_IsIgnored_AndTheRealSiteIsUsed(string value)
    {
        Environment.SetEnvironmentVariable(Variable, value);
        Assert.That((RaServer.Override, RaServer.Site), Is.EqualTo(((string?)null, "https://retroachievements.org")));
    }
}
