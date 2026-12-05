using System;
using System.Security.Cryptography;

/// <summary>
/// Verifies that a live-patch Assembly-CSharp.dll was signed by the developer's private key
/// (kept outside the project in ~/.pigroyale/). Without a valid signature, a host or URL can never push code to players.
/// </summary>
public static class PigPatchSignature
{
    // RSA-2048 public key (big-endian base64). The matching private key lives only on the developer machine.
    private const string PUBLIC_MODULUS = "rKJgtreG2m6j/F3zUiuke32vasZzbYStYwtsjLK2wteN6W8aTlE95zspwkpY4PQHncEDY0s+kWVFGjj/HCZgwvmnX87o0P4KOQKY9Wk3wy5+Ma4MHf09hGuxa0t79jnUDEjTjwLSGevOqX80vAn7gviL7MRYANkx7XE88onLsmq7orv7cLRFxzbVFP0eZ5w80dOYNh7zRh8u1BFobmj3qP1ay5Ira8HMrii33zsc708a0uuoC+Ar6HVHPmGDekuKQP5LmEVl4wYv20mKQHUbUhQdklOmjfUTTe8KGAgFFpEFXGatlN29Zeh7+GrYkRjHGkaL78nRvX7lEygkJHXrrQ==";
    private const string PUBLIC_EXPONENT = "AQAB";

    public static bool Verify(byte[] data, string signatureBase64)
    {
        if (data == null || data.Length == 0 || string.IsNullOrEmpty(signatureBase64)) return false;
        try
        {
            byte[] sig = Convert.FromBase64String(signatureBase64);
            using (RSA rsa = RSA.Create())
            {
                rsa.ImportParameters(new RSAParameters
                {
                    Modulus = Convert.FromBase64String(PUBLIC_MODULUS),
                    Exponent = Convert.FromBase64String(PUBLIC_EXPONENT)
                });
                return rsa.VerifyData(data, sig, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
            }
        }
        catch
        {
            return false;
        }
    }
}
