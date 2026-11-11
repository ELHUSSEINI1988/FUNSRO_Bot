using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using FunSro.Core.Components;
using FunSro.Core.Event;

namespace FunSro.Core;

public static class GlobalConfig
{
    private const int AutoSaveDelay = 2000;

    private static readonly object _lock = new();
    private static readonly Timer _autoSaveTimer = new(_ => SavePending(), null, Timeout.Infinite, Timeout.Infinite);

    /// <summary>
    ///     The config
    /// </summary>
    private static Config _config;

    /// <summary>
    ///     Load config from file
    /// </summary>
    public static void Load()
    {
        var path = Path.Combine(Kernel.UserPath, ProfileManager.SelectedProfile + ".rs");

        lock (_lock)
        {
            CancelPendingSave();
            _config?.Save();
            _config = new Config(path);
        }

        // Migration: PR #934 "FunSro.Default" was moved to "FunSro.Training"
        if (_config.Exists("FunSro.BotName") && _config.Get<string>("FunSro.BotName") == "FunSro.Default")
        {
            _config.Set("FunSro.BotName", "FunSro.Training");
            _config.Save();
        }

        Log.Notify("[Global] settings have been loaded!");
    }

    /// <summary>
    ///     Returns a value indicating if the given config key exists.
    /// </summary>
    public static bool Exists(string key)
        => _config != null && _config.Exists(key);

    /// <summary>
    ///     Gets the specified key.
    /// </summary>
    public static T Get<T>(string key, T defaultValue = default)
        => _config == null ? defaultValue : _config.Get(key, defaultValue);

    /// <summary>
    ///     Gets the enum value with specified key.
    /// </summary>
    public static TEnum GetEnum<TEnum>(string key, TEnum defaultValue = default)
        where TEnum : struct
        => _config == null ? defaultValue : _config.GetEnum(key, defaultValue);

    /// <summary>
    ///     Sets the specified key inside the config.
    /// </summary>
    public static void Set<T>(string key, T value)
    {
        lock (_lock)
        {
            if (_config == null)
                return;

            _config.Set(key, value);
            ScheduleSave();
        }
    }

    /// <summary>
    ///     Gets the array.
    /// </summary>
    public static T[] GetArray<T>(string key, char delimiter = ',', StringSplitOptions options = StringSplitOptions.RemoveEmptyEntries)
        => _config == null ? Array.Empty<T>() : _config.GetArray<T>(key, delimiter, options);

    /// <summary>
    ///     Sets the array.
    /// </summary>
    public static void SetArray<T>(string key, IEnumerable<T> values, string delimiter = ",")
    {
        lock (_lock)
        {
            if (_config == null)
                return;

            _config.SetArray(key, values, delimiter);
            ScheduleSave();
        }
    }

    /// <summary>
    ///     Saves the config to disk immediately.
    /// </summary>
    public static void Save()
    {
        lock (_lock)
        {
            CancelPendingSave();
            _config?.Save();
        }

        Log.Notify("[Global] have been saved!");
        EventManager.FireEvent("OnSaveGlobalConfig");
    }

    private static void ScheduleSave()
    {
        lock (_lock)
            _autoSaveTimer.Change(AutoSaveDelay, Timeout.Infinite);
    }

    private static void CancelPendingSave()
        => _autoSaveTimer.Change(Timeout.Infinite, Timeout.Infinite);

    private static void SavePending()
    {
        try
        {
            lock (_lock)
            {
                if (_config == null)
                    return;

                _config.Save();
            }

            EventManager.FireEvent("OnSaveGlobalConfig");
        }
        catch (Exception ex)
        {
            Log.Warn(FunSro.Core.Components.LanguageManager.Text("Legacy.GlobalConfig.022700770a", "Cannot save global configuration automatically: ") + ex.Message);
        }
    }
}
