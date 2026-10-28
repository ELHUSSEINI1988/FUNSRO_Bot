using System;
using System.IO;
using System.Threading;
using TNBot.Core;
using TNBot.Core.Components;
using TNBot.Core.Update;

namespace InstanceProbe
{
    /// <summary>
    ///     Console harness for <see cref="InstanceManager" /> and <see cref="UpdateService" />. It runs
    ///     the same code as the application, without starting WinForms or the game client.
    /// </summary>
    internal static class Program
    {
        private static int Main(string[] args)
        {
            if (args == null || args.Length == 0)
            {
                Console.Error.WriteLine("usage: InstanceProbe <paths|prepare|hold|config|kernel|update> [options]");
                return 2;
            }

            var command = args[0];
            var options = new string[Math.Max(0, args.Length - 1)];
            if (options.Length > 0)
                Array.Copy(args, 1, options, 0, options.Length);

            try
            {
                switch (command)
                {
                    case "funsro":
                        return FunSroProbe.Run(options);

                    case "audit":
                        return BinaryAudit.Run(options);

                    case "configure-account":
                        return AccountSetup.Run(options);

                    case "paths":
                        InstanceManager.Resolve(options);
                        PrintPaths();
                        return 0;

                    case "prepare":
                        InstanceManager.Resolve(options);
                        InstanceManager.Prepare();
                        PrintPaths();
                        return 0;

                    case "hold":
                        InstanceManager.Resolve(options);
                        InstanceManager.Prepare();
                        PrintPaths();
                        Console.WriteLine("READY");
                        Console.Out.Flush();
                        Thread.Sleep(GetIntOption(options, "--hold", 3) * 1000);
                        InstanceManager.Release();
                        return 0;

                    case "config":
                        if (options.Length == 0)
                        {
                            Console.Error.WriteLine("usage: InstanceProbe config <file>");
                            return 2;
                        }

                        var config = new Config(options[0]);
                        Console.WriteLine("PROBE=" + config.Get("TNBot.Probe", "missing"));
                        return 0;

                    case "kernel":
                        Console.WriteLine("BASEPATH=" + Kernel.BasePath);
                        return 0;

                    case "update":
                        return RunUpdate(options);

                    default:
                        Console.Error.WriteLine("unknown command: " + command);
                        return 2;
                }
            }
            catch (Exception exception)
            {
                Console.Error.WriteLine(exception.GetType().Name + ": " + exception.Message);
                return 1;
            }
        }

        private static void PrintPaths()
        {
            Console.WriteLine("HOME=" + InstanceManager.Home);
            Console.WriteLine("USER=" + Kernel.UserPath);
            Console.WriteLine("INSTANCE=" + (InstanceManager.InstanceName ?? string.Empty));
            Console.WriteLine("BASEPATH=" + Kernel.BasePath);
        }

        /// <summary>
        ///     Exercises <see cref="UpdateService" />: manifest check, optional download and apply.
        /// </summary>
        private static int RunUpdate(string[] options)
        {
            var home = GetOption(options, "--home");
            if (string.IsNullOrWhiteSpace(home))
            {
                Console.Error.WriteLine("usage: InstanceProbe update --home <dir> --feed <url> [--edition full|lite] [--mode single|portable] [--launcher <path>] [--current <version>] [--apply]");
                return 2;
            }

            var feed = GetOption(options, "--feed") ?? string.Empty;
            var edition = GetOption(options, "--edition") ?? "full";
            var mode = GetOption(options, "--mode") ?? "single";
            var launcher = GetOption(options, "--launcher") ?? Path.Combine(home, "TNBot.exe");
            var current = GetOption(options, "--current") ?? "0.0.0";
            var apply = HasFlag(options, "--apply");

            using var service = new UpdateService(home, edition, mode, launcher, current, feed);
            var manifest = service.FindUpdateAsync().GetAwaiter().GetResult();

            if (manifest is null)
            {
                Console.WriteLine("UPDATE=none");
                return 0;
            }

            Console.WriteLine("UPDATE=available");
            Console.WriteLine("VERSION=" + manifest.Version);
            Console.WriteLine("EDITION=" + manifest.Edition);

            var asset = manifest.GetAsset(mode);
            if (asset is not null)
            {
                Console.WriteLine("ASSET=" + asset.AbsoluteUrl);
                Console.WriteLine("SHA256=" + asset.Sha256);
                Console.WriteLine("SIZE=" + asset.Size);
            }

            if (!apply)
                return 0;

            var result = service.InstallAsync(manifest).GetAwaiter().GetResult();

            Console.WriteLine("APPLIED=" + result.Version);
            Console.WriteLine("MODE=" + result.Mode);
            Console.WriteLine("LAUNCHER=" + result.LauncherPath);

            return 0;
        }

        private static string GetOption(string[] args, string name)
        {
            for (var index = 0; index < args.Length; index++)
            {
                if (string.Equals(args[index], name, StringComparison.OrdinalIgnoreCase))
                    return index + 1 < args.Length ? args[index + 1] : null;

                if (args[index].StartsWith(name + "=", StringComparison.OrdinalIgnoreCase))
                    return args[index].Substring(name.Length + 1);
            }

            return null;
        }

        private static bool HasFlag(string[] args, string name) =>
            Array.Exists(args, argument => string.Equals(argument, name, StringComparison.OrdinalIgnoreCase));

        private static int GetIntOption(string[] args, string name, int defaultValue)
        {
            for (var index = 0; index < args.Length; index++)
            {
                if (!string.Equals(args[index], name, StringComparison.OrdinalIgnoreCase))
                    continue;

                if (index + 1 < args.Length && int.TryParse(args[index + 1], out var value))
                    return value;
            }

            return defaultValue;
        }
    }
}
