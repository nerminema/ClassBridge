using System.Security.Cryptography;

namespace ClassBridge.Services;

// The password a new staff account signs in with first.
public static class TemporaryPassword
{
    // Meets the password rules; read out loud or typed once.
    public static string New()
    {
        const string letters = "abcdefghjkmnpqrstuvwxyz23456789";
        var random = new string(Enumerable.Range(0, 8)
            .Select(_ => letters[RandomNumberGenerator.GetInt32(letters.Length)]).ToArray());
        return $"Cb-{random}{RandomNumberGenerator.GetInt32(10)}";
    }
}
