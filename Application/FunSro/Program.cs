using System;
using System.Globalization;
using System.Reflection;
using System.Text;
using System.Windows.Forms;
using CommandLine;
using CommandLine.Text;
using FunSro.Core;
using FunSro.Core.Components;
using FunSro.Update;
using FunSro.Views;

namespace FunSro;

internal static class Program
{
    public static string AssemblyTitle { get; private set; }
    public static string AssemblyVersion { get; private set; }
    public static string AssemblyDescription { get; private set; }

    public class CommandLineOptions
    {
        [Option("offline", Required = false, HelpText = "Load reference data and UI without game connections or client launch.")]
        public bool Offline { get; set; }

        [Option("single-login", Required = false, HelpText = "Allow at most one automated login submission during this process.")]
        public bool SingleLogin { get; set; }

        [Option('c', "character", Required = false, HelpText = "Set the character name to use.")]
        public string Character { get; set; }

        [Option('p', "profile", Required = false, HelpText = "Set the profile name to use.")]
        public string Profile { get; set; }

        [Option("instance", Required = false, HelpText = "Run with an isolated user directory (Instances/<name>) and profile.")]
        public string Instance { get; set; }

        [Option("user-dir", Required = false, HelpText = "Directory that holds profiles, character configuration and logs.")]
        public string UserDir { get; set; }

        [Option("home", Required = false, HelpText = "Home directory of the installation (default: folder of the executable).")]
        public string Home { get; set; }

        [Option("copy-from", Required = false, HelpText = "Copy the configuration of this instance when a new instance is created.")]
        public string CopyFrom { get; set; }

        [Option("launch-client", Required = false, HelpText = "Start with client")]
        public bool LaunchClient { get; set; }

        [Option("launch-clientless", Required = false, HelpText = "Start clientless")]
        public bool LaunchClientless { get; set; }
    }

    private static void InitializeVersionInfo()
    {
        ReleaseInfo.Initialize();

        var asm = Assembly.GetExecutingAssembly();
        AssemblyTitle = asm.GetCustomAttribute<AssemblyProductAttribute>()?.Product ?? ReleaseInfo.ProductName;
        AssemblyVersion = "v" + (ReleaseInfo.Version ?? asm.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "unknown");
        AssemblyDescription = asm.GetCustomAttribute<AssemblyDescriptionAttribute>()?.Description ?? string.Empty;
    }

    private static void DisplayHelp(ParserResult<CommandLineOptions> result)
    {
        var helpText = HelpText.AutoBuild(
            result,
            h =>
            {
                h.AdditionalNewLineAfterOption = false;
                h.AddDashesToOption = true;
                return HelpText.DefaultParsingErrorsHandler(result, h);
            }
        );
        MessageBox.Show(
            helpText,
            AssemblyTitle + " " + AssemblyVersion,
            MessageBoxButtons.OK,
            MessageBoxIcon.Information
        );
    }

    [STAThread]
    private static void Main(string[] args)
    {
        InitializeVersionInfo();

        if (args.Length > 0 && args[0] == "--local-maintenance") { Environment.ExitCode = LocalMaintenance.Run(args); return; }

        try
        {
            InstanceManager.Resolve(args);
            InstanceManager.Prepare();
        }
        catch (Exception ex)
        {
            MessageBox.Show(
                ex.Message,
                AssemblyTitle + " " + AssemblyVersion,
                MessageBoxButtons.OK,
                MessageBoxIcon.Error
            );

            return;
        }

        var parser = new Parser(with => with.HelpWriter = Console.Out);
        var parserResult = parser.ParseArguments<CommandLineOptions>(args);

        parserResult
            .WithParsed(options =>
            {
                RunOptions(options);
            })
            .WithNotParsed(errs =>
            {
                DisplayHelp(parserResult);
                Environment.Exit(1);
            });

        CultureInfo.CurrentCulture = new CultureInfo("en-US");

        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);

        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);

        using Main mainForm = new Main();
        using SplashScreen splashScreen = new(mainForm);

        splashScreen.ShowDialog();

        splashScreen.Dispose();

        if (InstanceManager.WasCreated)
            Log.Notify(FunSro.Core.Components.LanguageManager.Text("Legacy.Program.53ef202690", "[Instance] Created configuration directory: ") + InstanceManager.UserPath);

        Application.Run(mainForm);
    }

    private static void RunOptions(CommandLineOptions options)
    {
        Kernel.OfflineMode = options.Offline;
        Kernel.SingleLoginAttempt = options.SingleLogin;
        if (options.LaunchClient)
        {
            Kernel.LaunchMode = "client";
            Log.Debug("Launching with client dictated by launch paramaters");
        }
        else if (options.LaunchClientless)
        {
            Kernel.LaunchMode = "clientless";
            Log.Debug("Launching client as clientless dictated by launch paramaters");
        }

        var profile = string.IsNullOrEmpty(options.Profile) ? options.Instance : options.Profile;

        if (!string.IsNullOrEmpty(profile))
        {
            if (ProfileManager.ProfileExists(profile))
                ProfileManager.SetSelectedProfile(profile);
            else
                ProfileManager.Add(profile);

            ProfileManager.IsProfileLoadedByArgs = true;
            Log.Debug($"Selected profile by args: {profile}");
        }

        if (!string.IsNullOrEmpty(options.Character))
        {
            var character = options.Character;
            ProfileManager.SelectedCharacter = character;
            Log.Debug($"Selected character by args: {character}");
        }
    }
}