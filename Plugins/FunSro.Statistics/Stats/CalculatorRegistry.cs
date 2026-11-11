using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using FunSro.Core;
using FunSro.Core.Event;
using FunSro.Statistics.Stats.Calculators.Static;

namespace FunSro.Statistics.Stats;

internal static class CalculatorRegistry
{
    private static readonly object Sync = new();
    private static readonly Dictionary<string, object> CachedValues = new(StringComparer.Ordinal);

    private static int _initialized;
    private static volatile bool _active;
    private static bool _hasStarted;

    /// <summary>
    ///     Gets the statistics.
    /// </summary>
    /// <value>
    ///     The statistics.
    /// </value>
    public static List<IStatisticCalculator> Calculators { get; private set; }

    /// <summary>
    ///     Gets a value indicating whether statistics are currently being collected
    ///     (the bot is running).
    /// </summary>
    public static bool IsCollecting => _active;

    /// <summary>
    ///     Initializes this instance.
    /// </summary>
    public static void Initialize()
    {
        if (Interlocked.Exchange(ref _initialized, 1) != 0)
            return;

        Calculators = new List<IStatisticCalculator>(20);
        LoadCalculators();
        DropItemTracker.Initialize();

        EventManager.SubscribeEvent("OnStartBot", OnStartBot);
        EventManager.SubscribeEvent("OnStopBot", OnStopBot);
        EventManager.SubscribeEvent("OnClock", OnClock);
        EventManager.SubscribeEvent("OnLoadCharacter", OnLoadCharacter);

        // The bot may already be running when this plugin is initialized (auto-start).
        if (Kernel.Bot.Running)
            StartSession();
    }

    /// <summary>
    ///     Starts or resumes the statistics session. Called automatically when the bot starts.
    /// </summary>
    public static void StartSession()
    {
        lock (Sync)
        {
            if (_active)
                return;

            if (!_hasStarted)
            {
                // First start of this character: create the baselines and start from zero.
                ResetAllLocked();
                _hasStarted = true;
            }
            else
            {
                // Resume after a stop: keep totals and skip the idle gap.
                RebaseResumableCalculatorsLocked();
            }

            _active = true;
            RefreshValuesLocked();
        }
    }

    /// <summary>
    ///     Pauses the statistics session. Values and elapsed time are kept.
    /// </summary>
    public static void StopSession()
    {
        lock (Sync)
        {
            if (!_active)
                return;

            // Capture the last active second before pausing.
            RefreshValuesLocked();
            _active = false;
        }
    }

    /// <summary>
    ///     Resets the statistics and starts a new session for a character. This is not called
    ///     while the bot is running from the view; the view only allows manual reset while stopped.
    /// </summary>
    public static void ResetSession()
    {
        lock (Sync)
        {
            _active = false;
            _hasStarted = false;
            ResetAllLocked();

            if (Kernel.Bot.Running)
                StartSession();
        }
    }

    /// <summary>
    ///     Resets all calculators. Prefer <see cref="ResetSession" /> for a full session reset.
    /// </summary>
    public static void ResetAll()
    {
        lock (Sync)
        {
            ResetAllLocked();
        }
    }

    /// <summary>
    ///     Resets one calculator and updates its cached display value.
    /// </summary>
    public static void ResetCalculator(IStatisticCalculator calculator)
    {
        if (calculator == null)
            return;

        lock (Sync)
        {
            calculator.Reset();
            RefreshCachedValueLocked(calculator);
        }
    }

    /// <summary>
    ///     Refreshes the cached display values without starting a session.
    /// </summary>
    public static void RefreshCachedValues()
    {
        lock (Sync)
        {
            RefreshValuesLocked();
        }
    }

    /// <summary>
    ///     Gets the cached value of a calculator. The view must not call
    ///     <see cref="IStatisticCalculator.GetValue" /> directly because that mutates
    ///     live samples.
    /// </summary>
    public static object GetCachedValue(IStatisticCalculator calculator)
    {
        if (calculator == null)
            return null;

        lock (Sync)
        {
            return CachedValues.TryGetValue(calculator.Name, out var value) ? value : null;
        }
    }

    private static void OnStartBot()
    {
        StartSession();
    }

    private static void OnStopBot()
    {
        StopSession();
    }

    private static void OnClock()
    {
        lock (Sync)
        {
            if (!_active || !Game.Ready)
                return;

            RefreshValuesLocked();
        }
    }

    private static void OnLoadCharacter()
    {
        // A new character starts with a fresh session.
        lock (Sync)
        {
            _active = false;
            _hasStarted = false;
            ResetAllLocked();

            if (Kernel.Bot.Running)
                StartSession();
        }
    }

    private static void ResetAllLocked()
    {
        if (Calculators == null)
            return;

        foreach (var calculator in Calculators)
            calculator.Reset();

        CachedValues.Clear();
    }

    private static void RebaseResumableCalculatorsLocked()
    {
        if (Calculators == null)
            return;

        foreach (var calculator in Calculators)
        {
            if (calculator is IStatisticResumable resumable)
                resumable.Resume();
        }
    }

    private static void RefreshValuesLocked()
    {
        if (Calculators == null)
            return;

        foreach (var calculator in Calculators)
            RefreshCachedValueLocked(calculator);
    }

    private static void RefreshCachedValueLocked(IStatisticCalculator calculator)
    {
        try
        {
            CachedValues[calculator.Name] = calculator.GetValue();
        }
        catch (Exception ex)
        {
            Log.Debug($"[Statistics] Could not update {calculator.Name}: {ex.Message}");
            CachedValues[calculator.Name] = 0;
        }
    }

    /// <summary>
    ///     Loads the calculators.
    /// </summary>
    private static void LoadCalculators()
    {
        var type = typeof(IStatisticCalculator);
        var types = AppDomain
            .CurrentDomain.GetAssemblies()
            .SelectMany(s => s.GetTypes())
            .Where(p => type.IsAssignableFrom(p) && !p.IsInterface && !p.IsAbstract)
            .ToArray();

        foreach (var handler in types)
        {
            var instance = (IStatisticCalculator)Activator.CreateInstance(handler);
            instance.Initialize();
            Calculators.Add(instance);
        }

        Log.Debug($"Found {Calculators.Count} statistic calulators.");
    }
}
