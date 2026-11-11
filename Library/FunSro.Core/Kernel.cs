using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using FunSro.Core.Components;
using FunSro.Core.Event;
using FunSro.Core.Network;
using FunSro.Core.Plugins;

namespace FunSro.Core;

public static class Kernel
{
    /// <summary>Offline acceptance mode: never connects, launches a client, or sends game packets.</summary>
    public static bool OfflineMode { get; set; }

    public static bool SingleLoginAttempt { get; set; }
    private static int _loginAttemptStarted;

    public static bool TryBeginLoginAttempt() =>
        !SingleLoginAttempt || Interlocked.CompareExchange(ref _loginAttemptStarted, 1, 0) == 0;

    /// <summary>
    ///     The updater token source
    /// </summary>
    private static CancellationTokenSource _updaterTokenSource;

    /// <summary>
    ///     Gets the proxy.
    /// </summary>
    /// <value>
    ///     The proxy.
    /// </value>
    public static Proxy Proxy { get; set; }

    /// <summary>
    ///     Gets or sets the bot.
    /// </summary>
    /// <value>
    ///     The bot.
    /// </value>
    public static Bot Bot { get; set; }

    /// <summary>
    ///     The application language
    /// </summary>
    public static string Language { get; set; }

    /// <summary>
    ///     Launch mode set by command line arguments (launch-client, launch-clientless)
    /// </summary>
    public static string LaunchMode { get; set; }

    /// <summary>
    ///     Get environment fixed tick count
    /// </summary>
    public static int TickCount => Environment.TickCount & int.MaxValue;

    /// <summary>
    ///     Get environment base directory
    /// </summary>
    public static string BasePath => AppDomain.CurrentDomain.BaseDirectory;

    /// <summary>
    ///     Backing field of <see cref="UserPath" />.
    /// </summary>
    private static string _userPath;

    /// <summary>
    ///     Gets or sets the directory that holds the profiles, the per-character configuration and the
    ///     logs (normally <c>&lt;BasePath&gt;\User</c>).
    /// </summary>
    /// <remarks>
    ///     Several bot instances can run side by side when each of them points to its own directory
    ///     (see <see cref="Components.InstanceManager" />). It must be assigned before the first
    ///     profile is loaded, so <c>Program.Main</c> resolves it from the command line.
    /// </remarks>
    public static string UserPath
    {
        get => _userPath ?? (_userPath = Path.Combine(BasePath, "User"));
        set => _userPath = string.IsNullOrWhiteSpace(value) ? null : Path.GetFullPath(value);
    }

    /// <summary>
    ///     Gets a value indicating whether the user directory was overridden for this process.
    /// </summary>
    public static bool HasCustomUserPath => !string.IsNullOrEmpty(_userPath);

    /// <summary>
    /// Returns a value indicating if the NavMeshApi should be used or not.
    /// </summary>
    public static bool EnableCollisionDetection
    {
        get => GlobalConfig.Get("FunSro.EnableCollisionDetection", false);
        set => GlobalConfig.Set("FunSro.EnableCollisionDetection", value);
    }

    /// <summary>
    /// Returns a value indicating if this is a debug environment.
    /// </summary>
    public static bool Debug
    {
        get
        {
#if DEBUG
            return true;
#else
            return GlobalConfig.Get("FunSro.DebugEnvironment", false);
#endif
        }
        set => GlobalConfig.Set("FunSro.DebugEnvironment", value);
    }

    /// <summary>
    ///     Initializes this instance.
    /// </summary>
    public static void Initialize()
    {
        Bot = new Bot();

        //Network handlers/hooks
        RegisterNetworkHandlers();
        RegisterNetworkHooks();

        _updaterTokenSource = new CancellationTokenSource();

        Task.Factory.StartNew(
            ComponentUpdaterAsync,
            _updaterTokenSource.Token,
            TaskCreationOptions.LongRunning,
            TaskScheduler.Current
        );
    }

    private static async Task ComponentUpdaterAsync()
    {
        var lastTick = TickCount;
        var lastClockTick = TickCount;

        while (!_updaterTokenSource.IsCancellationRequested)
        {
            await Task.Delay(10);

            if (TickCount - lastClockTick >= 1000)
            {
                lastClockTick = TickCount;
                EventManager.FireEvent("OnClock");
            }

            if (!Game.Ready)
            {
                lastTick = TickCount;
                continue;
            }

            try
            {
                var elapsed = TickCount - lastTick;

                Game.Player.Update(elapsed);
                Game.Player.Transport?.Update(elapsed);
                Game.Player.JobTransport?.Update(elapsed);
                Game.Player.AbilityPet?.Update(elapsed);
                Game.Player.Growth?.Update(elapsed);
                Game.Player.Fellow?.Update(elapsed);

                SpawnManager.Update(elapsed);

                EventManager.FireEvent("OnTick");

                lastTick = TickCount;
            }
            catch (Exception e)
            {
                Log.Fatal(e);
            }
        }
    }

    /// <summary>
    ///     Registers the network handler.
    /// </summary>
    private static void RegisterNetworkHandlers()
    {
        var type = typeof(IPacketHandler);
        var types = AppDomain
            .CurrentDomain.GetAssemblies()
            .SelectMany(s => s.GetTypes())
            .Where(p => type.IsAssignableFrom(p) && !p.IsInterface)
            .ToArray();

        foreach (var handler in types)
        {
            var instance = (IPacketHandler)Activator.CreateInstance(handler);

            PacketManager.RegisterHandler(instance);
        }
    }

    /// <summary>
    ///     Registers the network hooks.
    /// </summary>
    private static void RegisterNetworkHooks()
    {
        var type = typeof(IPacketHook);
        var types = AppDomain
            .CurrentDomain.GetAssemblies()
            .SelectMany(s => s.GetTypes())
            .Where(p => type.IsAssignableFrom(p) && !p.IsInterface)
            .ToArray();

        foreach (var hook in types)
        {
            var instance = (IPacketHook)Activator.CreateInstance(hook);

            PacketManager.RegisterHook(instance);
        }
    }
}
