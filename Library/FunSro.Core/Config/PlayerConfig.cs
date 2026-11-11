using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using FunSro.Core.Components;
using FunSro.Core.Event;

namespace FunSro.Core;

public static class PlayerConfig
{
    public const string DefaultConfiguration = "mặc định";

    private const int AutoSaveDelay = 2000;

    private static readonly object _lock = new();
    private static readonly Timer _autoSaveTimer = new(_ => SavePending(), null, Timeout.Infinite, Timeout.Infinite);

    /// <summary>
    ///     The config
    /// </summary>
    private static Config _config;

    private static string _characterName;

    /// <summary>
    ///     Gets the currently selected character configuration name.
    /// </summary>
    public static string SelectedConfiguration { get; private set; } = DefaultConfiguration;

    /// <summary>
    ///     The config directory
    /// </summary>
    private static string _configDirectory => Path.Combine(Kernel.UserPath, ProfileManager.SelectedProfile);

    /// <summary>
    ///     Load config from file
    /// </summary>
    /// <param name="charName">The character name.</param>
    public static void Load(string charName)
    {
        if (string.IsNullOrWhiteSpace(charName) || charName.Length > 64 || charName == "." || charName == ".." || charName.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
            throw new ArgumentException("Invalid character configuration identifier.", nameof(charName));
        lock (_lock)
        {
            CancelPendingSave();
            _config?.Save();

            _characterName = charName;
            SelectedConfiguration = DefaultConfiguration;

            try
            {
                var selectedPath = Path.Combine(GetConfigurationsDirectory(), "selected.config");
                if (File.Exists(selectedPath))
                {
                    var selected = new Config(selectedPath).Get<string>("Selected", string.Empty);
                    var decoded = Encoding.UTF8.GetString(Convert.FromBase64String(selected));
                    SelectedConfiguration = GetConfigurations().FirstOrDefault(c => c.Equals(decoded, StringComparison.OrdinalIgnoreCase)) ?? DefaultConfiguration;
                }
            }
            catch
            {
                Log.Warn(FunSro.Core.Components.LanguageManager.Text("Legacy.PlayerConfig.9948213eb7", "Cannot read selected configuration; using default."));
            }

            _config = new Config(GetConfigFilePath(SelectedConfiguration));
        }

        Log.Notify("[Player] settings have been loaded!");
    }

    /// <summary>
    ///     Returns all available configuration names for the current character.
    /// </summary>
    public static string[] GetConfigurations()
    {
        if (string.IsNullOrWhiteSpace(_characterName))
            return new[] { DefaultConfiguration };

        var configurations = new List<string> { DefaultConfiguration };
        var directory = GetConfigurationsDirectory();

        try
        {
            if (Directory.Exists(directory))
                configurations.AddRange(
                    Directory.GetFiles(directory, "*.rs")
                        .Select(Path.GetFileNameWithoutExtension)
                        .Where(n => !string.IsNullOrWhiteSpace(n) && !n.Equals(DefaultConfiguration, StringComparison.OrdinalIgnoreCase))
                        .OrderBy(n => n, StringComparer.CurrentCultureIgnoreCase));
        }
        catch (Exception ex)
        {
            Log.Warn(FunSro.Core.Components.LanguageManager.Text("Legacy.PlayerConfig.9eeca763bc", "Cannot read character configuration list: ") + ex.Message);
        }

        return configurations.Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
    }

    /// <summary>
    ///     Creates a new configuration by copying the currently selected one.
    /// </summary>
    public static bool CreateConfiguration(string name)
    {
        name = name?.Trim();

        if (!IsValidName(name) || GetConfigurations().Contains(name, StringComparer.OrdinalIgnoreCase))
            return false;

        try
        {
            Save();
            Directory.CreateDirectory(GetConfigurationsDirectory());
            File.Copy(GetConfigFilePath(SelectedConfiguration), GetConfigFilePath(name), false);

            return true;
        }
        catch (Exception ex)
        {
            Log.Warn(FunSro.Core.Components.LanguageManager.Text("Legacy.PlayerConfig.0b13b764ab", "Cannot create character configuration [") + name + "]: " + ex.Message);

            return false;
        }
    }

    /// <summary>
    ///     Selects the given configuration.
    /// </summary>
    public static bool SelectConfiguration(string name)
    {
        name = name?.Trim();

        if (string.IsNullOrWhiteSpace(_characterName) || !GetConfigurations().Contains(name, StringComparer.OrdinalIgnoreCase))
            return false;

        var resolved = GetConfigurations().First(c => c.Equals(name, StringComparison.OrdinalIgnoreCase));
        if (resolved.Equals(SelectedConfiguration, StringComparison.OrdinalIgnoreCase))
            return true;

        try
        {
            lock (_lock)
            {
                CancelPendingSave();
                _config?.Save();

                _config = new Config(GetConfigFilePath(resolved));

                var selected = new Config(Path.Combine(GetConfigurationsDirectory(), "selected.config"));
                selected.Set("Selected", Convert.ToBase64String(Encoding.UTF8.GetBytes(resolved)));
                selected.Save();

                SelectedConfiguration = resolved;
            }

            Log.Notify(FunSro.Core.Components.LanguageManager.Text("Legacy.PlayerConfig.8eba1bacf4", "Loaded character configuration [") + resolved + "].");

            return true;
        }
        catch (Exception ex)
        {
            Log.Warn(FunSro.Core.Components.LanguageManager.Text("Legacy.PlayerConfig.bda8523a6f", "Cannot load character configuration [") + resolved + "]: " + ex.Message);

            return false;
        }
    }

    /// <summary>
    ///     Deletes the given configuration.
    /// </summary>
    public static bool DeleteConfiguration(string name)
    {
        name = name?.Trim();

        if (string.IsNullOrWhiteSpace(_characterName) || string.IsNullOrWhiteSpace(name) || name.Equals(DefaultConfiguration, StringComparison.OrdinalIgnoreCase))
            return false;

        var resolved = GetConfigurations().FirstOrDefault(c => c.Equals(name, StringComparison.OrdinalIgnoreCase));
        if (resolved == null)
            return false;

        if (resolved.Equals(SelectedConfiguration, StringComparison.OrdinalIgnoreCase) && !SelectConfiguration(DefaultConfiguration))
            return false;

        File.Delete(GetConfigFilePath(resolved));

        return true;
    }

    public static bool Exists(string key)
        => _config != null && _config.Exists(key);

    public static T Get<T>(string key, T defaultValue = default)
        => _config == null ? defaultValue : _config.Get(key, defaultValue);

    public static TEnum GetEnum<TEnum>(string key, TEnum defaultValue = default)
        where TEnum : struct
        => _config == null ? defaultValue : _config.GetEnum(key, defaultValue);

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

    public static T[] GetArray<T>(string key, char delimiter = ',')
        => _config == null ? Array.Empty<T>() : _config.GetArray<T>(key, delimiter, StringSplitOptions.RemoveEmptyEntries);

    public static TEnum[] GetEnums<TEnum>(string key, char delimiter = ',')
        where TEnum : struct
        => _config == null ? Array.Empty<TEnum>() : _config.GetEnums<TEnum>(key, delimiter);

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

        Log.Notify("[Player] have been saved!");
        EventManager.FireEvent("OnSavePlayerConfig");
    }

    private static string GetConfigurationsDirectory()
        => Path.Combine(_configDirectory, "Configurations", _characterName);

    private static string GetConfigFilePath(string name)
        => name.Equals(DefaultConfiguration, StringComparison.OrdinalIgnoreCase)
            ? Path.Combine(_configDirectory, _characterName + ".rs")
            : Path.Combine(GetConfigurationsDirectory(), name + ".rs");

    private static bool IsValidName(string name)
        => !string.IsNullOrWhiteSpace(name)
            && name.Length <= 50
            && !name.Equals(DefaultConfiguration, StringComparison.OrdinalIgnoreCase)
            && name.IndexOfAny(Path.GetInvalidFileNameChars()) < 0
            && name != "."
            && name != "..";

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

            EventManager.FireEvent("OnSavePlayerConfig");
        }
        catch (Exception ex)
        {
            Log.Warn(FunSro.Core.Components.LanguageManager.Text("Legacy.PlayerConfig.5d49789d35", "Cannot save character configuration automatically: ") + ex.Message);
        }
    }
}
