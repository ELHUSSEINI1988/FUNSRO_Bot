using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.Json;
using FunSro.Core;
using FunSro.Core.Components;
using FunSro.Core.Network.Protocol;
using FunSro.General.Models;

namespace FunSro.General.Components;

internal class Accounts
{
    /// <summary>
    ///     Gets or sets the saved accounts.
    /// </summary>
    /// <value>
    ///     The saved accounts.
    /// </value>
    public static List<Account> SavedAccounts { get; set; }

    /// <summary>
    ///     Gets or sets the joined account.
    /// </summary>
    public static Account Joined { get; set; }

    /// <summary>
    ///     Get the data file path
    /// </summary>
    private static string _filePath =>
        Path.Combine(Kernel.UserPath, ProfileManager.SelectedProfile, "autologin.data");

    /// <summary>
    ///     Check the saving directory
    /// </summary>
    /// <returns></returns>
    private static void EnsureDirectoryExists()
    {
        var directory = Path.GetDirectoryName(_filePath);

        Directory.CreateDirectory(directory);
    }

    /// <summary>
    ///     Loads this instance.
    /// </summary>
    /// <remarks>
    ///     Files written by the previous default-key Blowfish format are still read and are
    ///     re-saved with <see cref="SecretProtector" /> once they parse successfully.
    /// </remarks>
    public static void Load()
    {
        try
        {
            EnsureDirectoryExists();

            SavedAccounts = new List<Account>();

            if (!File.Exists(_filePath))
                return;

            var buffer = File.ReadAllBytes(_filePath);
            if (buffer.Length == 0)
                return;

            var legacy = false;
            byte[] plain;

            if (SecretProtector.IsProtected(buffer))
            {
                if (!SecretProtector.TryUnprotect(buffer, out plain))
                {
                    // DPAPI keys are per Windows account: a copied profile cannot be decrypted.
                    Log.Error($"Cannot decrypt '{_filePath}'. The file belongs to another Windows account or machine.");
                    return;
                }
            }
            else
            {
                // Legacy default-key Blowfish. Decode() returns null when the length is invalid,
                // which also catches already-migrated or truncated files.
                plain = new Blowfish().Decode(buffer);
                if (plain == null)
                {
                    Log.Error($"Unrecognized account store format in '{_filePath}'.");
                    return;
                }

                legacy = true;
            }

            var serialized = Encoding.UTF8.GetString(plain).Trim('\0');

            SavedAccounts = JsonSerializer.Deserialize<List<Account>>(serialized) ?? new List<Account>(4);

            if (legacy)
                Save();
        }
        catch (Exception ex)
        {
            Log.NotifyLang("FileNotFound", _filePath);
            Log.Fatal(ex);
        }
    }

    /// <summary>
    ///     Saves this instance.
    /// </summary>
    public static void Save()
    {
        EnsureDirectoryExists();

        if (SavedAccounts == null)
            return;

        try
        {
            var buffer = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(SavedAccounts));
            buffer = SecretProtector.Protect(buffer);

            // Replace through a temporary file so a failed write cannot truncate the store.
            var temporary = _filePath + ".tmp";
            File.WriteAllBytes(temporary, buffer);
            File.Move(temporary, _filePath, true);
        }
        catch (Exception ex)
        {
            Log.NotifyLang("FileNotFound", _filePath);
            Log.Fatal(ex);
        }
    }
}
