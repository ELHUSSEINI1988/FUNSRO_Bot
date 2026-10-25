using System;
using System.Threading;
using TNBot.Core;
using TNBot.Core.Components;

namespace InstanceProbe
{
    /// <summary>
    ///     Console harness for <see cref="InstanceManager" />. It runs the same resolution and
    ///     preparation code as the application, without starting WinForms or the game client.
    /// </summary>
    internal static class Program
    {
        private static int Main(string[] args)
        {
            if (args == null || args.Length == 0)
            {
                Console.Error.WriteLine("usage: InstanceProbe <paths|prepare|hold|config|kernel> [options]");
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
