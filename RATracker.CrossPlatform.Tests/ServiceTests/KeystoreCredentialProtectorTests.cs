using System.Runtime.Versioning;
using System.Security.Cryptography;
using RATracker.WPF.Services;

namespace RATracker.Tests.ServiceTests;

/// <summary>The macOS/Linux protector's encryption: pure .NET, so it runs on every OS.</summary>
[TestFixture]
public class KeystoreCredentialProtectorTests
{
    private static KeystoreCredentialProtector NewProtector() => new(RandomNumberGenerator.GetBytes(32), true, "test");

    [Test]
    public void RoundTrip_ReturnsOriginal()
    {
        var protector = NewProtector();
        const string secret = "API_Key!@#$%^&*()_+-={}[]|\\:\";<>?,./~`  éüñ";

        Assert.That(protector.Unprotect(protector.Protect(secret)), Is.EqualTo(secret));
    }

    [Test]
    public void Protect_SameSecretTwice_GivesDifferentBlobs()
    {
        var protector = NewProtector();

        Assert.That(protector.Protect("same"), Is.Not.EqualTo(protector.Protect("same")));
    }

    /// <summary>settings.json copied to another account or machine must not decrypt there.</summary>
    [Test]
    public void Unprotect_WithAnotherKey_ThrowsCryptographicException()
    {
        string blob = NewProtector().Protect("secret");

        Assert.That(() => NewProtector().Unprotect(blob), Throws.InstanceOf<CryptographicException>());
    }

    /// <summary>
    /// A key saved Base64-only by the earlier macOS/Linux preview must throw, not decode to garbage:
    /// SettingsService.DecryptApiKey answers a CryptographicException by reading the legacy format.
    /// </summary>
    [Test]
    public void Unprotect_LegacyBase64Value_ThrowsCryptographicException()
    {
        string legacy = Convert.ToBase64String("AbCdEf1234567890"u8.ToArray());

        Assert.That(() => NewProtector().Unprotect(legacy), Throws.InstanceOf<CryptographicException>());
    }

    /// <summary>
    /// The format byte isn't covered by the tag, so only the check stops a value written in another
    /// format (a later version) from being read as this one.
    /// </summary>
    [Test]
    public void Unprotect_AnotherFormatVersion_IsRefused()
    {
        KeystoreCredentialProtector protector = NewProtector();
        byte[] blob = Convert.FromBase64String(protector.Protect("secret-api-key"));
        blob[0] = 2;

        Assert.That(() => protector.Unprotect(Convert.ToBase64String(blob)), Throws.InstanceOf<CryptographicException>());
    }

    /// <summary>
    /// Where CI provides a keychain (macOS) or an unlocked keyring (Linux), the app must actually
    /// use it rather than quietly falling back to the key file.
    /// </summary>
    [Test]
    [Platform(Exclude = "Win")]
    [UnsupportedOSPlatform("windows")]
    public void SystemKeystore_IsUsed_WhereOneIsAvailable()
    {
        if (Environment.GetEnvironmentVariable("RATRACKER_EXPECT_KEYSTORE") != "1")
        {
            Assert.Ignore("Set RATRACKER_EXPECT_KEYSTORE=1 where a keychain or unlocked keyring is available, as CI does.");
        }

        var current = CredentialProtection.Current;
        TestContext.Progress.WriteLine($"Credential protection: {current.Description}");

        Assert.That(current.IsEncrypted, Is.True, current.Description);
    }
}

/// <summary>Where the key comes from. Unix only: the fallback key file is created owner-only.</summary>
[TestFixture]
[Platform(Exclude = "Win")]
[UnsupportedOSPlatform("windows")]
public class KeystoreKeyBootstrapTests
{
    private string _dir = null!;

    private string KeyFile => Path.Combine(_dir, "settings.key");

    private static string NewKeyHex() => Convert.ToHexString(RandomNumberGenerator.GetBytes(32));

    private static Func<string, bool> MustNotWrite(string why) => _ => throw new AssertionException(why);

    [SetUp]
    public void SetUp() => _dir = Path.Combine(Path.GetTempPath(), "ratracker-key-" + Guid.NewGuid().ToString("N"));

    [TearDown]
    public void TearDown()
    {
        if (Directory.Exists(_dir)) Directory.Delete(_dir, recursive: true);
    }

    [Test]
    public void EmptyKeystore_GetsANewKey_AndUsesWhatReadsBack()
    {
        string? stored = null;

        var (key, inKeystore) = KeystoreCredentialProtector.LoadOrCreateKey(
            () => (true, stored), value => { stored = value; return true; }, KeyFile);

        Assert.Multiple(() =>
        {
            Assert.That(inKeystore, Is.True);
            Assert.That(Convert.ToHexString(key), Is.EqualTo(stored));
            Assert.That(File.Exists(KeyFile), Is.False);
        });
    }

    [Test]
    public void KeyAlreadyInKeystore_IsReused_NotReplaced()
    {
        string existing = NewKeyHex();

        var (key, inKeystore) = KeystoreCredentialProtector.LoadOrCreateKey(
            () => (true, existing), MustNotWrite("replacing the key would lose every saved secret"), KeyFile);

        Assert.Multiple(() =>
        {
            Assert.That(inKeystore, Is.True);
            Assert.That(Convert.ToHexString(key), Is.EqualTo(existing));
        });
    }

    /// <summary>A locked or missing keyring must never get a new key over one it may already hold.</summary>
    [Test]
    public void UnreachableKeystore_FallsBackToOneOwnerOnlyKeyFile()
    {
        var first = KeystoreCredentialProtector.LoadOrCreateKey(
            () => (false, null), MustNotWrite("the keystore was unreachable"), KeyFile);
        var second = KeystoreCredentialProtector.LoadOrCreateKey(
            () => (false, null), MustNotWrite("the keystore was unreachable"), KeyFile);

        Assert.Multiple(() =>
        {
            Assert.That(first.InKeystore, Is.False);
            Assert.That(second.InKeystore, Is.False, "a reused key file is still only a file");
            Assert.That(second.Key, Is.EqualTo(first.Key), "the key file must be reused, or saved secrets are lost");
            Assert.That(File.GetUnixFileMode(KeyFile), Is.EqualTo(UnixFileMode.UserRead | UnixFileMode.UserWrite));
        });
    }

    [Test]
    public void KeyThatDoesNotReadBack_FallsBackToKeyFile()
    {
        var (_, inKeystore) = KeystoreCredentialProtector.LoadOrCreateKey(() => (true, null), _ => true, KeyFile);

        Assert.Multiple(() =>
        {
            Assert.That(inKeystore, Is.False);
            Assert.That(File.Exists(KeyFile), Is.True);
        });
    }

    [Test]
    public void UnreadableValueInKeystore_IsLeftAlone()
    {
        var (_, inKeystore) = KeystoreCredentialProtector.LoadOrCreateKey(
            () => (true, "not a key"), MustNotWrite("an entry we can't read may belong to another build"), KeyFile);

        Assert.That(inKeystore, Is.False);
    }
}
