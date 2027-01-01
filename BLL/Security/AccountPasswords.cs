using System.Security.Cryptography;
using Microsoft.AspNetCore.Identity;

namespace JobPortal.BLL;

public sealed class AccountPasswords : IAccountPasswords
{
    private const string ManagedPrefix = "b1:";
    private readonly PasswordHasher<object> legacy = new();
    private readonly object marker = new();
    private readonly string dummy;

    public AccountPasswords() => dummy = Hash(Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)));

    public string Hash(string password)
    {
        if (!CanHash(password)) throw new ArgumentException("Invalid password encoding or length.", nameof(password));
        return ManagedPrefix + BCrypt.Net.BCrypt.HashPassword(password, workFactor: 11);
    }

    public bool Verify(string? hash, string password, out bool needsRehash)
    {
        needsRehash = false;
        if (hash?.StartsWith("AQAAAA", StringComparison.Ordinal) == true)
        {
            PasswordVerificationResult result;
            try { result = legacy.VerifyHashedPassword(marker, hash, password); }
            catch (FormatException) { return false; }
            needsRehash = result != PasswordVerificationResult.Failed && CanHash(password);
            return result != PasswordVerificationResult.Failed;
        }

        // Unprefixed seed hashes are shared fixtures and intentionally not usable.
        var supported = hash?.StartsWith(ManagedPrefix, StringComparison.Ordinal) == true && CanHash(password);
        var encoded = (supported ? hash! : dummy)[ManagedPrefix.Length..];
        try { return BCrypt.Net.BCrypt.Verify(CanHash(password) ? password : "unsupported-length", encoded) && supported; }
        catch (BCrypt.Net.SaltParseException) { return false; }
    }

    private static bool CanHash(string password) =>
        !password.Contains('\0') && System.Text.Encoding.UTF8.GetByteCount(password) <= 72;
}
