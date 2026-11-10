using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;

namespace TNBot.Core;

public class Config
{
    /// <summary>
    ///     The object that stores the configuration
    /// </summary>
    private readonly ConcurrentDictionary<string, string> _config;

    /// <summary>
    ///     Gets the path.
    /// </summary>
    private readonly string _path;

    /// <summary>
    ///     Loads the specified file.
    /// </summary>
    /// <param name="file">The file.</param>
    public Config(string file)
    {
        _path = file;

        CheckPath();

        _config = new ConcurrentDictionary<string, string>();

        string[] lines;
        try
        {
            lines = File.ReadAllLines(_path);
        }
        catch (IOException)
        {
            // A file that is being rewritten by another instance (or that cannot be read) must not
            // prevent the application from starting: the values simply stay at their defaults.
            return;
        }
        catch (UnauthorizedAccessException)
        {
            return;
        }

        foreach (var line in lines)
        {
            if (string.IsNullOrWhiteSpace(line))
                continue;

            // Skip malformed lines instead of throwing: a truncated file (power loss, two instances
            // writing at the same time) used to crash the application on start-up.
            var open = line.IndexOf('{');
            var close = line.LastIndexOf('}');

            if (open <= 0 || close <= open)
                continue;

            var key = line.Substring(0, open);
            var value = line.Substring(open + 1, close - open - 1);

            if (!_config.ContainsKey(key))
                _config.TryAdd(key, value);
        }
    }

    /// <summary>
    ///     gets is loaded
    /// </summary>
    private bool _isLoaded => _config != null;

    /// <summary>
    ///     Existses the specified key.
    /// </summary>
    /// <param name="key">The key.</param>
    /// <returns></returns>
    public bool Exists(string key)
    {
        if (!_isLoaded)
            return false;

        return _config.TryGetValue(key, out var value) && !string.IsNullOrWhiteSpace(value);
    }

    /// <summary>
    ///     Gets the specified key.
    /// </summary>
    /// <param name="key">The key.</param>
    /// <param name="defaultValue">The default value.</param>
    public T Get<T>(string key, T defaultValue = default)
    {
        if (!_isLoaded)
            return defaultValue;

        if (!_config.ContainsKey(key))
        {
            Set(key, defaultValue);

            return defaultValue;
        }

        var value = _config[key];
        if (string.IsNullOrEmpty(value))
            return defaultValue;

        try { return (T)Convert.ChangeType(value, typeof(T)); }
        catch (Exception error) when (error is FormatException || error is OverflowException || error is InvalidCastException)
        {
            Log.Warn("[FunSRO Config] Invalid typed value; using default. Key=" + key);
            return defaultValue;
        }
    }

    /// <summary>
    ///     Gets the specified key.
    /// </summary>
    /// <param name="key">The key.</param>
    /// <param name="defaultValue">The default value.</param>
    public TEnum GetEnum<TEnum>(string key, TEnum defaultValue)
        where TEnum : struct
    {
        if (!_isLoaded)
            return default;

        if (!_config.TryGetValue(key, out var value))
        {
            Set(key, defaultValue);
            value = defaultValue.ToString();
        }

        TEnum result;
        if (!Enum.TryParse(value, out result))
            return default;

        return result;
    }

    /// <summary>
    ///     Sets the specified key inside the config.
    /// </summary>
    /// <param name="key">The key.</param>
    /// <param name="value">The value.</param>
    public void Set<T>(string key, T value)
    {
        var setValue = value == null ? string.Empty : value.ToString();
        _config.AddOrUpdate(key, setValue, (k, v) => setValue);
    }

    /// <summary>
    ///     Check directories
    /// </summary>
    private void CheckPath()
    {
        try
        {
            var directory = Path.GetDirectoryName(_path);
            if (!string.IsNullOrEmpty(directory) && !Directory.Exists(directory))
                Directory.CreateDirectory(directory);

            if (!File.Exists(_path))
                File.Create(_path).Dispose();
        }
        catch (IOException)
        {
            // Another instance creating the same file at the same time is not an error.
        }
        catch (UnauthorizedAccessException)
        {
            // Reported by the caller when the file cannot be written at all.
        }
    }

    /// <summary>
    ///     Saves the specified file.
    /// </summary>
    /// <param name="file">The file.</param>
    public void Save()
    {
        if (!_isLoaded || string.IsNullOrWhiteSpace(_path))
            return;

        CheckPath();

        var serializedConfig = new string[_config.Count];
        var index = 0;

        foreach (var element in _config.OrderBy(c => c.Key))
        {
            serializedConfig[index] = element.Key + "{" + element.Value + "}";
            index++;
        }

        // Write to a per-process temporary file and move it over the target. A reader (another bot
        // instance, or this one after a crash) therefore never sees a half written configuration.
        var temporaryPath = _path + "." + Environment.ProcessId + ".tmp";

        for (var attempt = 0; attempt < 5; attempt++)
        {
            try
            {
                File.WriteAllLines(temporaryPath, serializedConfig);
                File.Move(temporaryPath, _path, true);
                return;
            }
            catch (IOException)
            {
                if (attempt == 4)
                    throw;

                Thread.Sleep(50);
            }
            catch (UnauthorizedAccessException)
            {
                if (attempt == 4)
                    throw;

                Thread.Sleep(50);
            }
        }
    }

    /// <summary>
    ///     Sets the array.
    /// </summary>
    /// <param name="key">The key.</param>
    /// <param name="values">The values.</param>
    /// <param name="delimiter">The delimiter.</param>
    public void SetArray<T>(string key, IEnumerable<T> values, string delimiter = ",")
    {
        if (values == null)
            return;

        Set(key, string.Join(delimiter, values));
    }

    /// <summary>
    ///     Gets the array.
    /// </summary>
    /// <param name="key">The key.</param>
    /// <param name="delimiter">The delimiter.</param>
    /// <returns></returns>
    public T[] GetArray<T>(
        string key,
        char delimiter = ',',
        StringSplitOptions options = StringSplitOptions.RemoveEmptyEntries
    )
    {
        if (!_isLoaded)
            return new T[] { };

        var data = Get<string>(key)?.Split(new[] { delimiter }, options);
        if (data == null || data.Length == 0)
            return new T[] { };

        try { return data.Select(p => (T)Convert.ChangeType(p, typeof(T))).ToArray(); }
        catch (Exception error) when (error is FormatException || error is OverflowException || error is InvalidCastException)
        {
            Log.Warn("[FunSRO Config] Invalid array; using empty list. Key=" + key);
            return Array.Empty<T>();
        }
    }

    /// <summary>
    ///     Get array the specified key.
    /// </summary>
    /// <param name="key">The key.</param>
    /// <param name="defaultValue">The default value.</param>
    public TEnum[] GetEnums<TEnum>(string key, char delimiter = ',')
        where TEnum : struct
    {
        if (!_isLoaded)
            return new TEnum[] { };

        var data = Get<string>(key)?.Split(new[] { delimiter }, StringSplitOptions.RemoveEmptyEntries);
        if (data == null || data.Length == 0)
            return new TEnum[] { };

        return data?.Select(p => Enum.Parse<TEnum>(p)).ToArray();
    }
}
