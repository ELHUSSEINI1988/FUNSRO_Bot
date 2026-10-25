using System;
using System.IO;

namespace TNBot.Update;

/// <summary>
///     Path helpers for update package entries.
/// </summary>
public static class UpdatePackagePaths
{
    /// <summary>
    ///     Normalizes a package entry name to forward slashes and rejects unsafe segments.
    ///     Absolute paths, drive letters, empty segments and <c>.</c>/<c>..</c> are rejected.
    /// </summary>
    /// <exception cref="InvalidDataException">The entry name is unsafe.</exception>
    public static string NormalizeEntryName(string value)
    {
        var name = (value ?? string.Empty).Replace('\\', '/').TrimStart('/');

        if (name.Length == 0)
            throw new InvalidDataException("The update package contains an entry without a name.");

        foreach (var segment in name.Split('/', StringSplitOptions.None))
        {
            if (segment.Length == 0 || segment == "." || segment == ".." || segment.IndexOf(':') >= 0)
                throw new InvalidDataException("The update package contains an unsafe path.");
        }

        return name;
    }
}
