using System.Security.Cryptography;
using System.Text;

namespace Mediarium.Services;

/// <summary>
/// Keeps a PIN as a salted PBKDF2 hash ("pbkdf2$iterations$salt$hash"): the PIN itself is never stored,
/// and it cannot be read back from what is stored.
/// </summary>
public static class PinHash
{
    private const int Iterations = 200_000, SaltSize = 16, HashSize = 32;

    public static string Make(string pin)
    {
        var salt = RandomNumberGenerator.GetBytes(SaltSize);
        var hash = Rfc2898DeriveBytes.Pbkdf2(Encoding.UTF8.GetBytes(pin), salt, Iterations, HashAlgorithmName.SHA256, HashSize);
        return $"pbkdf2${Iterations}${Convert.ToBase64String(salt)}${Convert.ToBase64String(hash)}";
    }

    public static bool Check(string pin, string? stored)
    {
        if (string.IsNullOrEmpty(stored)) return false;
        var parts = stored.Split('$');
        if (parts.Length != 4 || parts[0] != "pbkdf2" || !int.TryParse(parts[1], out var iterations)) return false;
        try
        {
            var salt = Convert.FromBase64String(parts[2]);
            var want = Convert.FromBase64String(parts[3]);
            var got = Rfc2898DeriveBytes.Pbkdf2(Encoding.UTF8.GetBytes(pin), salt, iterations, HashAlgorithmName.SHA256, want.Length);
            return CryptographicOperations.FixedTimeEquals(got, want);
        }
        catch (FormatException) { return false; }
    }

    /// <summary>4 to 12 digits.</summary>
    public static bool IsValid(string pin) => pin.Length is >= 4 and <= 12 && pin.All(char.IsAsciiDigit);
}
