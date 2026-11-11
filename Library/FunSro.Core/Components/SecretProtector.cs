using System;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;

namespace FunSro.Core.Components;

/// <summary>
///     Protects small on-disk secrets with the Windows Data Protection API (DPAPI).
/// </summary>
/// <remarks>
///     DPAPI derives the encryption key from the current Windows account, so an
///     <c>autologin.data</c> file copied to another Windows account or machine cannot be
///     read. Payloads written here start with <c>FSP1</c>; files without that marker are
///     legacy default-key Blowfish data and must be migrated by the caller.
/// </remarks>
public static class SecretProtector
{
    // Marks a DPAPI payload. Kept short so legacy readers fail fast instead of parsing it.
    internal static readonly byte[] Magic = Encoding.ASCII.GetBytes("FSP1");

    // Application entropy: DPAPI blobs from another application are rejected even when the
    // Windows account matches.
    private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("FunSRO.Bot/AccountStore/v1");

    private const int CRYPTPROTECT_UI_FORBIDDEN = 0x1;
    private const int ERROR_INVALID_DATA = 13;

    /// <summary>
    ///     Returns <see langword="true" /> when <paramref name="data" /> carries the DPAPI marker.
    /// </summary>
    public static bool IsProtected(byte[] data)
    {
        if (data == null || data.Length <= Magic.Length)
            return false;

        for (var i = 0; i < Magic.Length; i++)
            if (data[i] != Magic[i])
                return false;

        return true;
    }

    /// <summary>
    ///     Encrypts <paramref name="plain" /> for the current Windows account.
    /// </summary>
    /// <exception cref="CryptographicException">DPAPI rejected the payload.</exception>
    public static byte[] Protect(byte[] plain)
    {
        if (plain == null)
            throw new ArgumentNullException(nameof(plain));
        if (plain.Length == 0)
            throw new ArgumentException("Cannot protect an empty payload.", nameof(plain));

        var protectedPayload = Convert(plain, protect: true);
        var result = new byte[Magic.Length + protectedPayload.Length];
        Buffer.BlockCopy(Magic, 0, result, 0, Magic.Length);
        Buffer.BlockCopy(protectedPayload, 0, result, Magic.Length, protectedPayload.Length);
        return result;
    }

    /// <summary>
    ///     Decrypts a payload produced by <see cref="Protect" />.
    /// </summary>
    /// <returns>
    ///     <see langword="false" /> when the payload is not DPAPI-protected, belongs to another
    ///     Windows account/machine, or was corrupted. <paramref name="plain" /> is then
    ///     <see langword="null" />.
    /// </returns>
    public static bool TryUnprotect(byte[] data, out byte[] plain)
    {
        plain = null;
        if (!IsProtected(data))
            return false;

        var protectedPayload = new byte[data.Length - Magic.Length];
        Buffer.BlockCopy(data, Magic.Length, protectedPayload, 0, protectedPayload.Length);

        try
        {
            plain = Convert(protectedPayload, protect: false);
            return true;
        }
        catch (CryptographicException)
        {
            plain = null;
            return false;
        }
    }

    private static byte[] Convert(byte[] input, bool protect)
    {
        var inputHandle = GCHandle.Alloc(input, GCHandleType.Pinned);
        var entropyHandle = GCHandle.Alloc(Entropy, GCHandleType.Pinned);
        var output = default(DataBlob);
        var description = IntPtr.Zero;

        try
        {
            var inputBlob = new DataBlob { Size = input.Length, Data = inputHandle.AddrOfPinnedObject() };
            var entropyBlob = new DataBlob { Size = Entropy.Length, Data = entropyHandle.AddrOfPinnedObject() };

            var succeeded = protect
                ? CryptProtectData(ref inputBlob, null, ref entropyBlob, IntPtr.Zero, IntPtr.Zero,
                    CRYPTPROTECT_UI_FORBIDDEN, out output)
                : CryptUnprotectData(ref inputBlob, out description, ref entropyBlob, IntPtr.Zero,
                    IntPtr.Zero, CRYPTPROTECT_UI_FORBIDDEN, out output);

            if (!succeeded)
            {
                var error = Marshal.GetLastWin32Error();
                throw new CryptographicException(
                    error == ERROR_INVALID_DATA
                        ? "The protected data does not belong to this Windows account."
                        : new Win32Exception(error).Message);
            }

            var result = new byte[output.Size];
            Marshal.Copy(output.Data, result, 0, result.Length);
            return result;
        }
        finally
        {
            if (output.Data != IntPtr.Zero)
                LocalFree(output.Data);
            if (description != IntPtr.Zero)
                LocalFree(description);
            if (inputHandle.IsAllocated)
                inputHandle.Free();
            if (entropyHandle.IsAllocated)
                entropyHandle.Free();
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DataBlob
    {
        public int Size;
        public IntPtr Data;
    }

    [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CryptProtectData(
        ref DataBlob dataIn,
        string description,
        ref DataBlob optionalEntropy,
        IntPtr reserved,
        IntPtr prompt,
        int flags,
        out DataBlob dataOut);

    [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CryptUnprotectData(
        ref DataBlob dataIn,
        out IntPtr description,
        ref DataBlob optionalEntropy,
        IntPtr reserved,
        IntPtr prompt,
        int flags,
        out DataBlob dataOut);

    [DllImport("kernel32.dll")]
    private static extern IntPtr LocalFree(IntPtr handle);
}
