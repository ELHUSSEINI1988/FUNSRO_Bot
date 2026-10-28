using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text.Json;
using TNBot.Core;
using TNBot.Core.Components;

namespace InstanceProbe;

// Reads an explicitly supplied account from stdin only. Never accepts secrets in arguments/logs.
internal static class AccountSetup
{
    public static int Run(string[] args)
    {
        if (args.Length != 1) throw new ArgumentException("configure-account <independent-build-directory>");
        var build = Path.GetFullPath(args[0]);
        if (!string.Equals(build, Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "Build")), StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Only this fork's Build directory may receive account configuration.");
        InstanceManager.Resolve(new[] { "--home", build, "--instance", "ExpBase" });
        InstanceManager.Prepare();
        try
        {
            ProfileManager.SetSelectedProfile("ExpBase");
            GlobalConfig.Load();
            var assembly = Assembly.LoadFrom(Path.Combine(build, "Data", "Plugins", "TNBot.General.dll"));
            var type = assembly.GetType("TNBot.General.Models.Account", true);
            var listType = typeof(List<>).MakeGenericType(type);
            object account;
            try { account = JsonSerializer.Deserialize(Console.In.ReadToEnd(), type); }
            catch { throw new InvalidOperationException("Invalid account input (content withheld)."); }
            if (account == null || (string)type.GetProperty("SelectedCharacter").GetValue(account) != "ExpBase")
                throw new InvalidOperationException("Account must target ExpBase explicitly.");
            var username = (string)type.GetProperty("Username").GetValue(account);
            if (string.IsNullOrWhiteSpace(username) || string.IsNullOrEmpty((string)type.GetProperty("Password").GetValue(account)))
                throw new InvalidOperationException("Missing supplied credential.");
            var list = (IList)Activator.CreateInstance(listType);
            list.Add(account);
            var accounts = assembly.GetType("TNBot.General.Components.Accounts", true);
            accounts.GetProperty("SavedAccounts").SetValue(null, list);
            accounts.GetMethod("Save").Invoke(null, null);
            var path = Path.Combine(Kernel.UserPath, "ExpBase", "autologin.data");
            if (!File.Exists(path) || new FileInfo(path).Length == 0)
                throw new IOException("Account store was not created.");
            GlobalConfig.Set("TNBot.General.AutoLoginAccountUsername", username);
            GlobalConfig.Set("TNBot.General.EnableAutomatedLogin", true);
            GlobalConfig.Set("TNBot.General.StartBot", false);
            GlobalConfig.Set("TNBot.General.StayConnected", false);
            GlobalConfig.Set("TNBot.General.CharacterAutoSelectFirst", false);
            GlobalConfig.Set("TNBot.General.CharacterAutoSelectHigher", false);
            GlobalConfig.Save();
            Console.WriteLine("ExpBase isolated account configured; credential values withheld; auto combat disabled.");
            return 0;
        }
        finally { InstanceManager.Release(); }
    }
}
