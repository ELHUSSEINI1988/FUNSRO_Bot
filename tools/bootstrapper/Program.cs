using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;

namespace FunSro.Bootstrapper
{
    /// <summary>
    ///     Starts FunSro from a single file.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///         When the executable carries the embedded <c>payload.zip</c> it extracts the application to
    ///         <c>&lt;home&gt;\App\&lt;payload-id&gt;</c> (once per payload) and starts it. Without an
    ///         embedded payload it only starts an already extracted application, which is the layout of
    ///         the folder distribution.
    ///     </para>
    ///     <para>
    ///         Everything that belongs to the user (profiles, character configuration, logs) stays
    ///         outside of the extracted folder, below <c>&lt;home&gt;\Instances\&lt;name&gt;</c>, so an
    ///         application update never touches it.
    ///     </para>
    /// </remarks>
    internal static class Program
    {
        private const string PayloadResourceName = "payload.zip";
        private const string MarkerFileName = ".payload";
        private const string ApplicationDirectoryName = "App";
        private const string ApplicationExecutableName = "FunSro.exe";
        private const string HomeVariable = "FUNSRO_HOME";
        private const string ModeVariable = "FUNSRO_MODE";
        private const string LauncherVariable = "FUNSRO_LAUNCHER";

        private const uint MessageBoxIconError = 0x00000010;
        private const uint MessageBoxIconInformation = 0x00000040;

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern int MessageBoxW(IntPtr hWnd, string text, string caption, uint type);

        [STAThread]
        private static int Main(string[] args)
        {
            try
            {
                var executablePath = Assembly.GetExecutingAssembly().Location;
                var home = Path.GetFullPath(
                    GetOption(args, "--home") ?? Path.GetDirectoryName(executablePath) ?? "."
                );

                var applicationDirectory = ResolveApplicationDirectory(home, args);
                var forward = FilterArguments(args);

                if (HasFlag(args, "--extract-only"))
                    return 0;

                var executable = Path.Combine(applicationDirectory, ApplicationExecutableName);
                if (!File.Exists(executable))
                    throw new FileNotFoundException(
                        "Không tìm thấy " + ApplicationExecutableName + " trong:\n" + applicationDirectory,
                        executable
                    );

                StartApplication(home, applicationDirectory, executable, forward);
                return 0;
            }
            catch (Exception exception)
            {
                ReportFailure(exception);
                return 1;
            }
        }

        /// <summary>
        ///     Returns the folder that contains the application, extracting the payload when needed.
        /// </summary>
        private static string ResolveApplicationDirectory(string home, string[] args)
        {
            var explicitDirectory = GetOption(args, "--app-dir");
            if (!string.IsNullOrEmpty(explicitDirectory))
                return Path.GetFullPath(explicitDirectory);

            var payloadId = GetAssemblyMetadata("PayloadId");

            if (HasEmbeddedPayload())
            {
                if (string.IsNullOrEmpty(payloadId))
                    payloadId = ComputePayloadId();

                var payloadDirectory = Path.Combine(home, ApplicationDirectoryName, payloadId);

                if (HasFlag(args, "--force") && Directory.Exists(payloadDirectory))
                    TryDeleteDirectory(payloadDirectory);

                if (!IsExtracted(payloadDirectory, payloadId))
                    ExtractPayload(home, payloadDirectory, payloadId);
                else
                    CleanupOldVersions(home, payloadId);

                return payloadDirectory;
            }

            // Folder distribution: the payload was extracted by the build script.
            var existing = FindExtractedApplication(home);
            if (existing == null)
                throw new DirectoryNotFoundException(
                    "Không tìm thấy thư mục ứng dụng.\n\n" +
                    "Hãy dùng bản FunSro.exe một tệp (có payload), hoặc giữ đúng cấu trúc:\n" +
                    "  FunSro.exe\n" +
                    "  App\\<id>\\FunSro.exe\n\n" +
                    "Đã tìm trong: " + Path.Combine(home, ApplicationDirectoryName)
                );

            CleanupOldVersions(home, Path.GetFileName(existing));

            return existing;
        }

        /// <summary>
        ///     Extracts the embedded payload into a staging directory and moves it into place.
        /// </summary>
        private static void ExtractPayload(string home, string payloadDirectory, string payloadId)
        {
            var applicationRoot = Path.Combine(home, ApplicationDirectoryName);
            Directory.CreateDirectory(applicationRoot);

            var staging = payloadDirectory + ".staging-" + Process.GetCurrentProcess().Id;
            TryDeleteDirectory(staging);
            Directory.CreateDirectory(staging);

            using (var payload = Assembly.GetExecutingAssembly().GetManifestResourceStream(PayloadResourceName))
            {
                if (payload == null)
                    throw new InvalidOperationException("Payload nội bộ bị thiếu: " + PayloadResourceName);

                using (var archive = new ZipArchive(payload, ZipArchiveMode.Read))
                {
                    var stagingRoot = Path.GetFullPath(staging);

                    foreach (var entry in archive.Entries)
                    {
                        if (string.IsNullOrEmpty(entry.Name))
                            continue;

                        var destination = Path.GetFullPath(
                            Path.Combine(stagingRoot, entry.FullName.Replace('/', '\\'))
                        );

                        if (!destination.StartsWith(stagingRoot + "\\", StringComparison.OrdinalIgnoreCase))
                            throw new InvalidDataException("Đường dẫn không hợp lệ trong payload: " + entry.FullName);

                        var directory = Path.GetDirectoryName(destination);
                        if (!string.IsNullOrEmpty(directory))
                            Directory.CreateDirectory(directory);

                        entry.ExtractToFile(destination, true);
                    }
                }
            }

            File.WriteAllText(Path.Combine(staging, MarkerFileName), payloadId, new UTF8Encoding(false));

            // Two launchers may race: whoever moves first wins, the other one reuses the result.
            if (Directory.Exists(payloadDirectory))
                TryDeleteDirectory(payloadDirectory);

            try
            {
                Directory.Move(staging, payloadDirectory);
            }
            catch (IOException)
            {
                if (!IsExtracted(payloadDirectory, payloadId))
                    throw;

                TryDeleteDirectory(staging);
            }

            CleanupOldVersions(home, payloadId);
        }

        /// <summary>
        ///     Starts the extracted application and forwards the arguments that are not ours.
        /// </summary>
        private static void StartApplication(string home, string applicationDirectory, string executable, List<string> arguments)
        {
            // The application derives its user directory from FUNSRO_HOME, so a bot started from the
            // extracted folder never writes into the folder that an update replaces.
            Environment.SetEnvironmentVariable(HomeVariable, home, EnvironmentVariableTarget.Process);

            // The updater needs to know how this installation is laid out and which file it has to
            // replace: the launcher itself for the single file distribution, App\<id> for the folder one.
            Environment.SetEnvironmentVariable(
                ModeVariable,
                HasEmbeddedPayload() ? "single" : "portable",
                EnvironmentVariableTarget.Process
            );
            Environment.SetEnvironmentVariable(
                LauncherVariable,
                Assembly.GetExecutingAssembly().Location,
                EnvironmentVariableTarget.Process
            );

            var startInfo = new ProcessStartInfo(executable)
            {
                WorkingDirectory = applicationDirectory,
                UseShellExecute = true
            };

            if (arguments.Count > 0)
                startInfo.Arguments = string.Join(" ", arguments.Select(QuoteArgument).ToArray());

            Process.Start(startInfo);
        }

        /// <summary>
        ///     Removes application folders of earlier payloads. Best effort: a folder that a running bot
        ///     still uses stays until the next start.
        /// </summary>
        private static void CleanupOldVersions(string home, string currentId)
        {
            var applicationRoot = Path.Combine(home, ApplicationDirectoryName);
            if (!Directory.Exists(applicationRoot))
                return;

            foreach (var directory in Directory.GetDirectories(applicationRoot))
            {
                var name = Path.GetFileName(directory);

                if (string.Equals(name, currentId, StringComparison.OrdinalIgnoreCase))
                    continue;

                var marker = Path.Combine(directory, MarkerFileName);
                var isExtractedVersion = File.Exists(marker) ||
                                         name.IndexOf(".staging-", StringComparison.OrdinalIgnoreCase) >= 0;

                if (!isExtractedVersion)
                    continue;

                TryDeleteDirectory(directory);
            }
        }

        /// <summary>
        ///     Finds an already extracted application (folder distribution).
        /// </summary>
        private static string FindExtractedApplication(string home)
        {
            var applicationRoot = Path.Combine(home, ApplicationDirectoryName);
            if (!Directory.Exists(applicationRoot))
                return null;

            string best = null;
            var bestTime = DateTime.MinValue;

            foreach (var directory in Directory.GetDirectories(applicationRoot))
            {
                if (!File.Exists(Path.Combine(directory, ApplicationExecutableName)))
                    continue;

                var lastWrite = Directory.GetLastWriteTimeUtc(directory);
                if (lastWrite <= bestTime)
                    continue;

                best = directory;
                bestTime = lastWrite;
            }

            return best;
        }

        /// <summary>
        ///     Checks that the folder contains a complete extraction of the given payload.
        /// </summary>
        private static bool IsExtracted(string directory, string payloadId)
        {
            if (!Directory.Exists(directory))
                return false;

            if (!File.Exists(Path.Combine(directory, ApplicationExecutableName)))
                return false;

            var marker = Path.Combine(directory, MarkerFileName);

            return string.IsNullOrEmpty(payloadId) ||
                   (File.Exists(marker) && File.ReadAllText(marker).Trim() == payloadId);
        }

        /// <summary>
        ///     Gets a value indicating whether this executable carries the application payload.
        /// </summary>
        private static bool HasEmbeddedPayload()
            => Assembly.GetExecutingAssembly().GetManifestResourceStream(PayloadResourceName) != null;

        /// <summary>
        ///     Computes the payload identifier when the build did not store one in the assembly.
        /// </summary>
        private static string ComputePayloadId()
        {
            using (var payload = Assembly.GetExecutingAssembly().GetManifestResourceStream(PayloadResourceName))
            {
                if (payload == null)
                    return "payload";

                using (var hash = SHA256.Create())
                    return ToHex(hash.ComputeHash(payload)).Substring(0, 8);
            }
        }

        /// <summary>
        ///     Reads an <see cref="AssemblyMetadataAttribute" /> value written by the build.
        /// </summary>
        private static string GetAssemblyMetadata(string key)
        {
            foreach (var attribute in Assembly.GetExecutingAssembly().GetCustomAttributes(typeof(AssemblyMetadataAttribute), false))
            {
                var metadata = attribute as AssemblyMetadataAttribute;
                if (metadata != null && metadata.Key == key)
                    return metadata.Value;
            }

            return null;
        }

        private static string ToHex(byte[] bytes)
        {
            var builder = new StringBuilder(bytes.Length * 2);
            foreach (var value in bytes)
                builder.Append(value.ToString("x2"));

            return builder.ToString();
        }

        /// <summary>
        ///     Drops the bootstrapper specific options from the argument list.
        /// </summary>
        private static List<string> FilterArguments(string[] args)
        {
            var result = new List<string>();
            var ours = new[] { "--home", "--app-dir", "--extract-only", "--force" };

            for (var index = 0; index < args.Length; index++)
            {
                var argument = args[index];

                if (ours.Contains(argument, StringComparer.OrdinalIgnoreCase))
                {
                    // --home/--app-dir take a value, the flags do not.
                    if (!argument.Equals("--extract-only", StringComparison.OrdinalIgnoreCase) &&
                        !argument.Equals("--force", StringComparison.OrdinalIgnoreCase))
                        index++;

                    continue;
                }

                if (ours.Any(option => argument.StartsWith(option + "=", StringComparison.OrdinalIgnoreCase)))
                    continue;

                result.Add(argument);
            }

            return result;
        }

        /// <summary>
        ///     Reads a <c>--name value</c> or <c>--name=value</c> option.
        /// </summary>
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

        private static bool HasFlag(string[] args, string name)
            => args.Any(argument => string.Equals(argument, name, StringComparison.OrdinalIgnoreCase));

        /// <summary>
        ///     Quotes one argument for the command line of the started process.
        /// </summary>
        private static string QuoteArgument(string argument)
        {
            if (argument.Length > 0 && argument.IndexOfAny(new[] { ' ', '\t', '\n', '\v', '"' }) < 0)
                return argument;

            var builder = new StringBuilder();
            builder.Append('"');

            for (var index = 0; index < argument.Length; index++)
            {
                var backslashes = 0;
                while (index < argument.Length && argument[index] == '\\')
                {
                    backslashes++;
                    index++;
                }

                if (index == argument.Length)
                {
                    builder.Append('\\', backslashes * 2);
                }
                else if (argument[index] == '"')
                {
                    builder.Append('\\', backslashes * 2 + 1);
                    builder.Append('"');
                }
                else
                {
                    builder.Append('\\', backslashes);
                    builder.Append(argument[index]);
                }
            }

            builder.Append('"');
            return builder.ToString();
        }

        private static void TryDeleteDirectory(string directory)
        {
            try
            {
                if (Directory.Exists(directory))
                    Directory.Delete(directory, true);
            }
            catch
            {
                // In use by a running bot, or protected by antivirus: leave it for the next start.
            }
        }

        /// <summary>
        ///     Shows the failure and writes it next to the bootstrapper, where it survives the message box.
        /// </summary>
        private static void ReportFailure(Exception exception)
        {
            var message = exception.Message;

            try
            {
                var home = Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location) ?? ".";
                File.AppendAllText(
                    Path.Combine(home, "FunSro-bootstrap-error.log"),
                    DateTime.Now.ToString("s") + Environment.NewLine + exception + Environment.NewLine,
                    new UTF8Encoding(false)
                );
            }
            catch
            {
                // No place to write the details: the message box below is the last resort.
            }

            MessageBoxW(
                IntPtr.Zero,
                message + "\n\nChi tiết: FunSro-bootstrap-error.log",
                "FunSro - không khởi động được",
                MessageBoxIconError
            );
        }
    }
}
