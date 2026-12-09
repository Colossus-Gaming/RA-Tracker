using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Text;

namespace RATracker.WPF.Services;

/// <summary>
/// Protects secrets (API key, password) at rest.
///
/// <para>The Windows build uses DPAPI, which ties the ciphertext to the current user account. DPAPI
/// does not exist on macOS or Linux, so this sits behind an interface: the shared core can be
/// consumed by a non-Windows shell without the settings layer throwing, and callers can ask
/// <see cref="ICredentialProtector.IsEncrypted"/> whether the secret is genuinely protected.</para>
/// </summary>
public interface ICredentialProtector
{
    /// <summary>Whether this implementation actually encrypts, as opposed to merely encoding.</summary>
    bool IsEncrypted { get; }

    /// <summary>Short description of the mechanism, for diagnostics and UI warnings.</summary>
    string Description { get; }

    /// <summary>Protects a secret, returning a Base64 string safe to write to settings.</summary>
    string Protect(string plainText);

    /// <summary>Reverses <see cref="Protect"/>. Returns empty when the input cannot be read.</summary>
    string Unprotect(string protectedText);
}

/// <summary>
/// Windows implementation, backed by DPAPI scoped to the current user.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class DpapiCredentialProtector : ICredentialProtector
{
    // Unchanged from the original implementation. Altering this would make every already-saved
    // API key unreadable, so it is deliberately frozen.
    private static readonly byte[] EntropyBytes = "RATracker_v1"u8.ToArray();

    public bool IsEncrypted => true;

    public string Description => "Windows DPAPI (current user)";

    public string Protect(string plainText)
    {
        var plainBytes = Encoding.UTF8.GetBytes(plainText);
        var encrypted = ProtectedData.Protect(plainBytes, EntropyBytes, DataProtectionScope.CurrentUser);
        return Convert.ToBase64String(encrypted);
    }

    public string Unprotect(string protectedText)
    {
        var encryptedBytes = Convert.FromBase64String(protectedText);
        var plainBytes = ProtectedData.Unprotect(encryptedBytes, EntropyBytes, DataProtectionScope.CurrentUser);
        return Encoding.UTF8.GetString(plainBytes);
    }
}

/// <summary>
/// macOS and Linux implementation. Each secret is encrypted with AES-256-GCM under one random key
/// per user, and only that key goes to the system keystore: the macOS Keychain (through the
/// <c>security</c> tool) or the Linux Secret Service, i.e. GNOME Keyring or KWallet (through
/// <c>secret-tool</c>). Chromium protects its saved passwords the same way.
///
/// <para>Where no keystore can be reached (a Linux desktop without a keyring daemon, or the user
/// declines the unlock prompt), the key goes to a file beside settings.json that only the user can
/// read. <see cref="IsEncrypted"/> is then false: a copy of settings.json alone is still
/// unreadable, but anything running as the user can read both files.</para>
///
/// <para>Like DPAPI with CurrentUser scope, this protects against other accounts and against a
/// settings file that leaves the machine, not against other programs run by the same user.</para>
/// </summary>
public sealed class KeystoreCredentialProtector : ICredentialProtector
{
    private const string Service = "RATracker";
    private const string Account = "settings-key";

    // First byte of every blob, so a value this class did not write (a legacy Base64 key, or
    // random data) fails fast with a CryptographicException, which SettingsService.DecryptApiKey
    // already treats as "maybe an older format".
    private const byte FormatVersion = 1;
    private const int NonceSize = 12; // AesGcm accepts only 96-bit nonces
    private const int TagSize = 16;   // and macOS accepts only 128-bit tags

    // Long enough for a person to answer a keyring unlock prompt. ponytail: fixed timeout; make it
    // a setting if users with slow unlock flows (smart cards, remote desktops) hit it.
    private static readonly TimeSpan ToolTimeout = TimeSpan.FromSeconds(60);

    private readonly byte[] _key;

    public KeystoreCredentialProtector(byte[] key, bool isEncrypted, string description)
    {
        if (key.Length != 32) throw new ArgumentException("The key must be 256 bits.", nameof(key));
        _key = key;
        IsEncrypted = isEncrypted;
        Description = description;
    }

    public bool IsEncrypted { get; }

    public string Description { get; }

    public string Protect(string plainText)
    {
        byte[] plain = Encoding.UTF8.GetBytes(plainText);
        byte[] blob = new byte[1 + NonceSize + TagSize + plain.Length];
        blob[0] = FormatVersion;
        Span<byte> nonce = blob.AsSpan(1, NonceSize);
        RandomNumberGenerator.Fill(nonce);
        using var aes = new AesGcm(_key, TagSize);
        aes.Encrypt(nonce, plain, blob.AsSpan(1 + NonceSize + TagSize), blob.AsSpan(1 + NonceSize, TagSize));
        return Convert.ToBase64String(blob);
    }

    public string Unprotect(string protectedText)
    {
        byte[] blob = Convert.FromBase64String(protectedText);
        if (blob.Length < 1 + NonceSize + TagSize || blob[0] != FormatVersion)
        {
            throw new CryptographicException("Not a value this protector wrote.");
        }
        byte[] plain = new byte[blob.Length - 1 - NonceSize - TagSize];
        using var aes = new AesGcm(_key, TagSize);
        // Throws AuthenticationTagMismatchException (a CryptographicException) for a wrong key or
        // tampered data.
        aes.Decrypt(blob.AsSpan(1, NonceSize), blob.AsSpan(1 + NonceSize + TagSize), blob.AsSpan(1 + NonceSize, TagSize), plain);
        return Encoding.UTF8.GetString(plain);
    }

    /// <summary>Loads this user's key from the system keystore, creating it on first use.</summary>
    [UnsupportedOSPlatform("windows")]
    public static KeystoreCredentialProtector ForCurrentUser(string dataDirectory)
    {
        string store = OperatingSystem.IsMacOS() ? "macOS Keychain" : "Secret Service keyring";
        var (key, inKeystore) = LoadOrCreateKey(ReadKeystore, WriteKeystore, Path.Combine(dataDirectory, "settings.key"));
        return inKeystore
            ? new KeystoreCredentialProtector(key, true, $"AES-256-GCM, key in the {store}")
            : new KeystoreCredentialProtector(key, false, $"AES-256-GCM, key in a file only you can read ({store} unavailable)");
    }

    /// <summary>
    /// The key-bootstrap rules, apart from the OS tools so they can be tested.
    /// <paramref name="read"/> returns (false, _) when the keystore can't be reached, and (true, null)
    /// only when it was reached and holds no key: only then is a new key written, so a locked or
    /// absent keyring never overwrites a key that already protects saved secrets.
    /// </summary>
    [UnsupportedOSPlatform("windows")]
    internal static (byte[] Key, bool InKeystore) LoadOrCreateKey(
        Func<(bool Reachable, string? Value)> read, Func<string, bool> write, string keyFile)
    {
        var (reachable, value) = read();
        if (reachable && value == null && write(NewKeyHex()))
        {
            (reachable, value) = read(); // trust only what reads back
        }
        if (reachable && TryParseKey(value, out byte[] key))
        {
            return (key, true);
        }

        // ponytail: secrets saved under the file key need re-entering if a keyring shows up later;
        // try both keys in Unprotect if that turns out to happen to real users.
        if (File.Exists(keyFile) && TryParseKey(File.ReadAllText(keyFile), out key))
        {
            return (key, false);
        }
        string created = NewKeyHex();
        Directory.CreateDirectory(Path.GetDirectoryName(keyFile)!);
        using (var file = new StreamWriter(keyFile, new FileStreamOptions
        {
            Mode = FileMode.Create,
            Access = FileAccess.Write,
            UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite,
        }))
        {
            file.Write(created);
        }
        return (Convert.FromHexString(created), false);
    }

    private static string NewKeyHex() => Convert.ToHexString(RandomNumberGenerator.GetBytes(32));

    private static bool TryParseKey(string? hex, out byte[] key)
    {
        hex = hex?.Trim();
        key = hex is { Length: 64 } && hex.All(Uri.IsHexDigit) ? Convert.FromHexString(hex) : [];
        return key.Length == 32;
    }

    // macOS: `security` exits 44 for "not in the keychain". Linux: `secret-tool lookup` exits 1 with
    // nothing on stderr for "no such secret", and prints a D-Bus error when there is no keyring.
    [UnsupportedOSPlatform("windows")]
    private static (bool, string?) ReadKeystore() => OperatingSystem.IsMacOS()
        ? Run("security", null, "find-generic-password", "-s", Service, "-a", Account, "-w") switch
        {
            { Exit: 0 } r => (true, r.Out),
            { Exit: 44 } => (true, null),
            _ => (false, null),
        }
        : Run("secret-tool", null, "lookup", "service", Service, "account", Account) switch
        {
            { Exit: 0 } r => (true, r.Out),
            { Exit: 1, Err: "" } => (true, null),
            _ => (false, null),
        };

    // The key goes over stdin, never the command line, where other processes could see it.
    // `security -i` reads its commands from stdin; `secret-tool store` reads the secret from it.
    [UnsupportedOSPlatform("windows")]
    private static bool WriteKeystore(string keyHex) => OperatingSystem.IsMacOS()
        ? Run("security", $"add-generic-password -U -s {Service} -a {Account} -w {keyHex}\n", "-i") != null
        : Run("secret-tool", keyHex, "store", "--label=" + Service, "service", Service, "account", Account) is { Exit: 0 };

    private sealed record ToolResult(int Exit, string Out, string Err);

    /// <summary>Runs a tool; null when it isn't installed or doesn't finish in time.</summary>
    private static ToolResult? Run(string tool, string? stdin, params string[] args)
    {
        var start = new System.Diagnostics.ProcessStartInfo(tool)
        {
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        foreach (string arg in args) start.ArgumentList.Add(arg);
        try
        {
            using var process = System.Diagnostics.Process.Start(start)!;
            Task<string> output = process.StandardOutput.ReadToEndAsync();
            Task<string> error = process.StandardError.ReadToEndAsync();
            if (stdin != null) process.StandardInput.Write(stdin);
            process.StandardInput.Close();
            if (!process.WaitForExit(ToolTimeout))
            {
                process.Kill();
                return null;
            }
            return new ToolResult(process.ExitCode, output.Result.Trim(), error.Result.Trim());
        }
        catch (System.ComponentModel.Win32Exception)
        {
            return null; // not installed
        }
    }
}

/// <summary>
/// Selects the protector appropriate to the running OS.
/// </summary>
public static class CredentialProtection
{
    private static readonly object Gate = new();
    private static ICredentialProtector? _current;

    /// <summary>
    /// The protector for this platform: DPAPI on Windows, the system keystore elsewhere. Created
    /// once under a lock, so two first callers can't each create (and store) a different key.
    /// </summary>
    public static ICredentialProtector Current
    {
        get
        {
            lock (Gate)
            {
                return _current ??= OperatingSystem.IsWindows()
                    ? new DpapiCredentialProtector()
                    : KeystoreCredentialProtector.ForCurrentUser(SettingsService.DataDirectory);
            }
        }
        // Settable so a host can supply a different implementation (or a test double).
        set
        {
            lock (Gate) _current = value;
        }
    }
}
