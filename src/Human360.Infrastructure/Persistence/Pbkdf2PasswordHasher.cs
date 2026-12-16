using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Human360.Application.Abstractions;

namespace Human360.Infrastructure.Persistence;

/// <summary>
/// PBKDF2-HMAC-SHA256, 16-byte random salt, 32-byte hash. Stored as "pbkdf2-sha256$iterations$salt-b64$hash-b64"; the iteration count is read
/// from the stored string, so raising <see cref="DefaultIterations"/> later does not break existing hashes.
/// </summary>
public sealed class Pbkdf2PasswordHasher(int iterations = Pbkdf2PasswordHasher.DefaultIterations) : IPasswordHasher
{
    public const int DefaultIterations = 600_000;
    public const string Prefix = "pbkdf2-sha256";
    private const int SaltBytes = 16, HashBytes = 32, MaxAcceptedIterations = 10_000_000;

    // Used when there is no (valid) stored hash, so the work done is the same.
    private readonly string _dummy = CreateHash("dummy-password-for-uniform-timing", iterations);

    public string Hash(string password) => CreateHash(password, iterations);

    public bool Verify(string password, string? storedHash)
    {
        var parsed = Parse(storedHash);
        var valid = parsed is not null;
        parsed ??= Parse(_dummy)!;
        var (iter, salt, expected) = parsed.Value;
        var actual = Derive(password, salt, iter, expected.Length);
        return CryptographicOperations.FixedTimeEquals(actual, expected) && valid;
    }

    private static string CreateHash(string password, int iterations)
    {
        var salt = RandomNumberGenerator.GetBytes(SaltBytes);
        var hash = Derive(password, salt, iterations, HashBytes);
        return string.Create(CultureInfo.InvariantCulture, $"{Prefix}${iterations}${Convert.ToBase64String(salt)}${Convert.ToBase64String(hash)}");
    }

    private static byte[] Derive(string password, byte[] salt, int iterations, int length) =>
        Rfc2898DeriveBytes.Pbkdf2(Encoding.UTF8.GetBytes(password), salt, iterations, HashAlgorithmName.SHA256, length);

    private static (int Iterations, byte[] Salt, byte[] Hash)? Parse(string? stored)
    {
        if (string.IsNullOrEmpty(stored) || stored.Length > 200) return null;
        var parts = stored.Split('$');
        if (parts.Length != 4 || parts[0] != Prefix) return null;
        if (!int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out var iter) || iter < 1 || iter > MaxAcceptedIterations) return null;
        try
        {
            var salt = Convert.FromBase64String(parts[2]);
            var hash = Convert.FromBase64String(parts[3]);
            return salt.Length == 0 || hash.Length == 0 ? null : (iter, salt, hash);
        }
        catch (FormatException) { return null; }
    }
}
