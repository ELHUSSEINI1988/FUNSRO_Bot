using System;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace TNBot.Update;

/// <summary>
///     Verifies the ECDSA P-256 signature of an update manifest.
/// </summary>
public static class UpdateSignatureVerifier
{
    /// <summary>
    ///     Verifies <see cref="UpdateManifest.Signature" /> over <see cref="UpdateManifest.BuildSigningPayload" />.
    /// </summary>
    /// <param name="manifest">The signed manifest.</param>
    /// <param name="publicKeyBase64">The Base64 SubjectPublicKeyInfo of the signing key.</param>
    /// <param name="error">The failure reason when the signature is invalid.</param>
    public static bool TryVerify(UpdateManifest manifest, string publicKeyBase64, out string error)
    {
        error = null;

        if (string.IsNullOrWhiteSpace(manifest.Signature))
        {
            error = "The update manifest is not signed.";

            return false;
        }

        try
        {
            var toVerify = Encoding.UTF8.GetBytes(manifest.BuildSigningPayload());
            var signature = Convert.FromBase64String(manifest.Signature);
            var publicKey = Convert.FromBase64String(publicKeyBase64);

            using var ecdsa = ECDsa.Create();
            ecdsa.ImportSubjectPublicKeyInfo(publicKey, out _);

            var valid = ecdsa.VerifyData(
                toVerify,
                signature,
                HashAlgorithmName.SHA256,
                DSASignatureFormat.IeeeP1363FixedFieldConcatenation
            );

            if (!valid)
                error = "The update manifest signature is invalid.";

            return valid;
        }
        catch (Exception ex)
        {
            error = $"The update manifest signature could not be verified: {ex.Message}";

            return false;
        }
    }
}
