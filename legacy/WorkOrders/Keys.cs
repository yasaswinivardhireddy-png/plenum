using System;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;

namespace Plenum.WorkOrders;

public static class Keys
{
    /// <summary>The signature of the platform's proxy: Base64(HMACSHA256(key, message)).</summary>
    public static string Sign(string key, string message)
    {
        using var hmac = new HMACSHA256(Encoding.UTF8.GetBytes(key));
        return Convert.ToBase64String(hmac.ComputeHash(Encoding.UTF8.GetBytes(message)));
    }

    /// <summary>
    /// Compares two secrets in a time that says nothing about them: the hashes have one length and are always read to
    /// the end. .NET Framework has no CryptographicOperations.FixedTimeEquals.
    /// </summary>
    [MethodImpl(MethodImplOptions.NoInlining | MethodImplOptions.NoOptimization)]
    public static bool AreEqual(string given, string expected)
    {
        using var sha = SHA256.Create();
        var a = sha.ComputeHash(Encoding.UTF8.GetBytes(given));
        var b = sha.ComputeHash(Encoding.UTF8.GetBytes(expected));
        var difference = 0;
        for (var i = 0; i < a.Length; i++) difference |= a[i] ^ b[i];
        return difference == 0;
    }
}
