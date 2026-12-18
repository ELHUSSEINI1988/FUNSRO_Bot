using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text.Json;
using FunSro.Core;
using FunSro.Core.Components;

namespace InstanceProbe;

// Reads an explicitly supplied account from stdin only. Never accepts secrets in arguments/logs.
internal static class AccountSetup
{
    // Use the application's account-store API without exposing or accepting credentials.
    // Only an idle, private ExpBase validation profile can be changed by this harness.
    public static int AssignTestServer(string[] args)
    {
        if (args.Length != 3 || string.IsNullOrWhiteSpace(args[2])) throw new ArgumentException("assign-test-server <candidate> <private-user> <observed-server-name>");
        var home = Path.GetFullPath(args[0]);
        var user = Path.GetFullPath(args[1]);
        var allowed = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "FunSRO Bot", "Validation") + Path.DirectorySeparatorChar;
        if (!user.StartsWith(allowed, StringComparison.OrdinalIgnoreCase)) throw new InvalidOperationException("Only private validation data may change.");
        InstanceManager.Resolve(new[] { "--home", home, "--user-dir", user, "--profile", "ExpBase" });
        InstanceManager.Prepare();
        try
        {
            ProfileManager.SetSelectedProfile("ExpBase");
            GlobalConfig.Load();
            var assembly = Assembly.LoadFrom(Path.Combine(home, "Data", "Plugins", "FunSro.General.dll"));
            var accounts = assembly.GetType("FunSro.General.Components.Accounts", true);
            accounts.GetMethod("Load").Invoke(null, null);
            var list = (IList)accounts.GetProperty("SavedAccounts").GetValue(null);
            if (list == null || list.Count != 1) throw new InvalidOperationException("Exactly one test account required.");
            var account = list[0]; var type = account.GetType();
            if ((string)type.GetProperty("SelectedCharacter").GetValue(account) != "ExpBase"
                || (string)type.GetProperty("Username").GetValue(account) != GlobalConfig.Get<string>("FunSro.General.AutoLoginAccountUsername"))
                throw new InvalidOperationException("Selected account/character mismatch.");
            var path = Path.Combine(user, "ExpBase", "autologin.data");
            File.Copy(path, path + ".before-server-binding", false);
            type.GetProperty("Servername").SetValue(account, args[2]);
            accounts.GetMethod("Save").Invoke(null, null);
            accounts.GetMethod("Load").Invoke(null, null);
            var reloaded = (IList)accounts.GetProperty("SavedAccounts").GetValue(null);
            if ((string)type.GetProperty("Servername").GetValue(reloaded[0]) != args[2]) throw new IOException("Server binding did not persist.");
            Console.WriteLine("PASS ExpBase private server binding saved and reloaded; credentials withheld.");
            return 0;
        }
        finally { InstanceManager.Release(); }
    }

    public static int Run(string[] args)
    {
        if (args.Length < 1 || args.Length > 3)
            throw new ArgumentException("configure-account <independent-build-directory> [instance] [character]");
        var build = Path.GetFullPath(args[0]);
        if (!string.Equals(build, Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "Build")), StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Only this fork's Build directory may receive account configuration.");
        var instance = args.Length > 1 && !string.IsNullOrWhiteSpace(args[1]) ? args[1] : "ExpBase";
        var character = args.Length > 2 && !string.IsNullOrWhiteSpace(args[2]) ? args[2] : "ExpBase";
        InstanceManager.Resolve(new[] { "--home", build, "--instance", instance });
        InstanceManager.Prepare();
        try
        {
            ProfileManager.SetSelectedProfile(instance);
            GlobalConfig.Load();
            var assembly = Assembly.LoadFrom(Path.Combine(build, "Data", "Plugins", "FunSro.General.dll"));
            var type = assembly.GetType("FunSro.General.Models.Account", true);
            var listType = typeof(List<>).MakeGenericType(type);
            object account;
            try { account = JsonSerializer.Deserialize(Console.In.ReadToEnd(), type); }
            catch { throw new InvalidOperationException("Invalid account input (content withheld)."); }
            if (account == null || (string)type.GetProperty("SelectedCharacter").GetValue(account) != character)
                throw new InvalidOperationException("Account must target the requested character explicitly.");
            var username = (string)type.GetProperty("Username").GetValue(account);
            if (string.IsNullOrWhiteSpace(username) || string.IsNullOrEmpty((string)type.GetProperty("Password").GetValue(account)))
                throw new InvalidOperationException("Missing supplied credential.");
            var list = (IList)Activator.CreateInstance(listType);
            list.Add(account);
            var accounts = assembly.GetType("FunSro.General.Components.Accounts", true);
            accounts.GetProperty("SavedAccounts").SetValue(null, list);
            accounts.GetMethod("Save").Invoke(null, null);
            var path = Path.Combine(Kernel.UserPath, instance, "autologin.data");
            if (!File.Exists(path) || new FileInfo(path).Length == 0)
                throw new IOException("Account store was not created.");
            GlobalConfig.Set("FunSro.General.AutoLoginAccountUsername", username);
            GlobalConfig.Set("FunSro.General.EnableAutomatedLogin", true);
            GlobalConfig.Set("FunSro.General.StartBot", false);
            GlobalConfig.Set("FunSro.General.StayConnected", false);
            GlobalConfig.Set("FunSro.General.CharacterAutoSelectFirst", false);
            GlobalConfig.Set("FunSro.General.CharacterAutoSelectHigher", false);
            GlobalConfig.Save();
            Console.WriteLine(instance + " isolated account configured; credential values withheld; auto combat disabled.");
            return 0;
        }
        finally { InstanceManager.Release(); }
    }
}
