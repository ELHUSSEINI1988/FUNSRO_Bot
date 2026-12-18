using System;
using System.IO;
using System.Threading;
using FunSro.Core;
using FunSro.Core.Components;
using FunSro.Core.Update;

namespace InstanceProbe
{
    /// <summary>
    ///     Console harness for <see cref="InstanceManager" /> and <see cref="UpdateService" />. It runs
    ///     the same code as the application, without starting WinForms or the game client.
    /// </summary>
    internal static class Program
    {
        [STAThread]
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
                    case "training-cancellation":
                        return MaintenanceWireProbe.TrainingCancellation();
                    case "buff-wire":
                        return MaintenanceWireProbe.Buff();
                    case "storage-skip":
                        return MaintenanceWireProbe.StorageSkip();
                    case "town-resume-checkpoint":
                        try { return MaintenanceWireProbe.TownResume(); } catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
                    case "client-visibility":
                        return ClientVisibilityProbe.Run();
                    case "compatibility-field-boundary":
                        return WalkProbe.FieldBoundary();
                    case "movement-compatibility":
                        return WalkProbe.Compatibility();
                    case "daily-unified-recovery":
                        return WalkProbe.DailyUnifiedRecovery(options[0]);
                    case "pet-pickup-receipts":
                        try { return WalkProbe.PetPickupReceipts(); } catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
                    case "training-item-stall":
                        return TrainingItemStallProbe.Run(options[0]);
                    case "training-single-button-fellow":
                        return TrainingItemStallProbe.Run(options[0], singleButtonFellow: true);
                    case "pet-revival-pending":
                        return TrainingItemStallProbe.Run(null, petRevivalPending: true);
                    case "player-cure-pending":
                        return TrainingItemStallProbe.Run(null, playerCurePending: true);
                    case "startup-selection":
                        return SplashPreviewProbe.StartupSelection(options);
                    case "pet-autonomous":
                        return PetAutonomousProbe.Run(options);
                    case "pet-summon-diagnosis":
                        return PetSummonDiagnosisProbe.Run(options);
                    case "pet-recovery":
                        return PetRecoveryProbe.Run(options);
                    case "navigation-diagnosis":
                        return NavigationDiagnosisProbe.Run(options);
                    case "reverse-fallback":
                        return ReverseFallbackProbe.Run(options);
                    case "global-autonomous":
                        return GlobalNavigationProbe.Run(options);
                    case "navigation-link":
                        return NavigationLinkProbe.Run(options);
                    case "oasis-navigation":
                        return OasisNavigationProbe.Run(options);
                    case "prepare-native-live":
                        return RouteCoverageProbe.PrepareLive(options);
                    case "route-coverage":
                        return RouteCoverageProbe.Run(options);
                    case "route-to":
                        try { return RouteCoverageProbe.RouteTo(options); } catch(Exception ex) { Console.Error.WriteLine(ex); return 1; }
                    case "profile-area":
                        return RouteStabilityProbe.ProfileView(options);
                    case "route-recovery":
                        return RouteStabilityProbe.Recovery();
                    case "npc-close":
                        return NpcCloseProbe.Run();
                    case "target-panel":
                        try { return TargetPanelProbe.Run(options); } catch(Exception ex) { Console.Error.WriteLine(ex); return 1; }
                    case "recorded-walk":
                        try { return RecordedWalkProbe.Run(options); } catch(Exception ex) { Console.Error.WriteLine(ex); return 1; }
                    case "walk":
                        try { return WalkProbe.Run(options); } catch(Exception ex) { Console.Error.WriteLine(ex); return 1; }
                    case "native-sequence":
                        return WalkProbe.NativeSequence();
                    case "movement-protocol":
                        try { return WalkProbe.Protocol(); } catch(Exception ex) { Console.Error.WriteLine(ex); return 1; }
                    case "manual-movement":
                        try { return ManualMovementSafetyProbe.Run(options); } catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
                    case "adaptive-recovery":
                        try { return WalkProbe.Recovery(); } catch(Exception ex) { Console.Error.WriteLine(ex); return 1; }
                    case "trusted-route":
                        try { return TrustedRouteProbe.Run(options); } catch(Exception ex) { Console.Error.WriteLine(ex); return 1; }
                    case "shopping-profiles":
                        try { return ShoppingProfilesProbe.Run(options); } catch(Exception ex) { Console.Error.WriteLine(ex); return 1; }
                    case "shop-reference":
                        return ShopReferenceProbe.Run(options);
                    case "shopping":
                        return ShoppingProbe.Run();
                    case "loop-stop":
                        return LoginRecoveryProbe.LoopOnly(options);
                    case "sidebar":
                        try { return SidebarProbe.Run(options); } catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
                    case "owned-shutdown":
                        return OwnedShutdownProbe.Run();
                    case "shutdown-fixture":
                        return OwnedShutdownProbe.Fixture(options);
                    case "splash-preview":
                        return SplashPreviewProbe.Run(options);
                    case "scroll-reference":
                        return ScrollReferenceProbe.Run(options);
                    case "suspended-identity":
                        return SuspendedIdentityProbe.Run(options);
                    case "map-list-state":
                        return MapListStateProbe.Run(options);
                    case "overflow-ui":
                        return OverflowProbe.Run(options);
                    case "login-selectors":
                        return LoginRecoveryProbe.Selectors(options);
                    case "login-recovery":
                        return LoginRecoveryProbe.Run(options);
                    case "recovery-settings":
                        return LoginRecoveryProbe.RecoverySettings(options);
                    case "product-baseline":
                        return ProductBaselineProbe.Run(options);
                    case "inventory-sort":
                        return InventorySortProbe.Run();
                    case "inventory-preflight":
                        return InventoryPreflightProbe.Run(options);
                    case "stable-release":
                        return StableReleaseProbe.Run(options);
                    case "localization-ui":
                        return LocalizationUiProbe.Run(options);
                    case "product-ui":
                        return ProductUiProbe.Run(options);
                    case "funsro":
                        return FunSroProbe.Run(options);

                    case "audit":
                        return BinaryAudit.Run(options);

                    case "configure-account":
                        return AccountSetup.Run(options);
                    case "assign-test-server":
                        return AccountSetup.AssignTestServer(options);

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
                        Console.WriteLine("PROBE=" + config.Get("FunSro.Probe", "missing"));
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
                Console.Error.WriteLine((command == "product-ui" || command == "localization-ui" || command == "stable-release") ? exception.ToString() : exception.GetType().Name + ": " + exception.Message);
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
            var launcher = GetOption(options, "--launcher") ?? Path.Combine(home, "FunSro.exe");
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
