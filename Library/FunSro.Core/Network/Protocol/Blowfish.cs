namespace FunSro.Core.Network.Protocol;

/// <summary>
///     Blowfish as used by the game protocol.
/// </summary>
/// <remarks>
///     This type used to be a byte-for-byte copy of
///     <see cref="FunSro.FileSystem.PackFile.Cryptography.Blowfish" />. It now derives from that
///     implementation so the protocol and the pack-file reader share one audited cipher. The type
///     name and namespace are kept because plugins create it directly.
/// </remarks>
public class Blowfish : FunSro.FileSystem.PackFile.Cryptography.Blowfish
{
    public Blowfish()
    {
    }

    public Blowfish(byte[] key)
        : base(key)
    {
    }
}
