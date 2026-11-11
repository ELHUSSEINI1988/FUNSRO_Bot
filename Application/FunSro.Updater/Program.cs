using System;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Threading;

namespace FunSro.Updater;

internal static class Program
{
    private const string DefaultRestartExecutable = "FunSro.exe";

    private static int Main(string[] args)
    {
        var installPath = AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar);
        var restartExecutable = DefaultRestartExecutable;
        var waitForProcessId = 0;

        for (var index = 0; index < args.Length; index++)
        {
            switch (args[index].ToLowerInvariant())
            {
                case "--wait" when index + 1 < args.Length:
                    int.TryParse(args[++index], out waitForProcessId);
                    break;

                case "--restart" when index + 1 < args.Length:
                    restartExecutable = args[++index];
                    break;
            }
        }

        try
        {
            Console.WriteLine("Starting FunSro Updater...");

            // The apply script normally waits for the bot process. When the updater was started
            // without --wait, wait for a moment so file handles are released.
            if (waitForProcessId > 0)
                WaitForExit(waitForProcessId);
            else
                Thread.Sleep(500);

            var tempDirectory = Path.Combine(installPath, "update_temp");
            var zipFilePath = Path.Combine(tempDirectory, "update.zip");

            if (File.Exists(zipFilePath))
            {
                Console.WriteLine("Extracting update...");

                var stageDirectory = Path.Combine(tempDirectory, "stage");

                if (Directory.Exists(stageDirectory))
                    Directory.Delete(stageDirectory, true);

                Directory.CreateDirectory(stageDirectory);
                ZipFile.ExtractToDirectory(zipFilePath, stageDirectory);
                CopyDir(stageDirectory, installPath);
                Directory.Delete(tempDirectory, true);
            }

            Console.WriteLine("Update applied successfully. Starting FunSro...");
            StartApplication(installPath, restartExecutable);

            return 0;
        }
        catch (Exception ex)
        {
            try
            {
                File.WriteAllText(Path.Combine(installPath, "updater_error.log"), ex.ToString());
            }
            catch
            {
                // Nothing else can be reported when the log cannot be written.
            }

            return 1;
        }
    }

    private static void WaitForExit(int processId)
    {
        try
        {
            using var process = Process.GetProcessById(processId);

            if (!process.WaitForExit(60000))
                throw new TimeoutException("FunSro did not exit within 60 seconds.");

            // Give the operating system a moment to release the executable and its assemblies.
            Thread.Sleep(500);
        }
        catch (ArgumentException)
        {
            // The process already exited.
            Thread.Sleep(500);
        }
    }

    private static void StartApplication(string installPath, string restartExecutable)
    {
        var executable = Path.Combine(installPath, restartExecutable);

        if (!File.Exists(executable))
        {
            Console.WriteLine($"Could not find {executable}.");

            return;
        }

        Process.Start(
            new ProcessStartInfo
            {
                FileName = executable,
                WorkingDirectory = installPath,
                UseShellExecute = true,
            }
        );
    }

    /// <summary>
    ///     Copies a directory recursively to the destination directory.
    /// </summary>
    private static void CopyDir(string sourceFolder, string destFolder)
    {
        if (!Directory.Exists(destFolder))
            Directory.CreateDirectory(destFolder);

        foreach (var file in Directory.GetFiles(sourceFolder))
            File.Copy(file, Path.Combine(destFolder, Path.GetFileName(file)), true);

        foreach (var folder in Directory.GetDirectories(sourceFolder))
            CopyDir(folder, Path.Combine(destFolder, Path.GetFileName(folder)));
    }
}
