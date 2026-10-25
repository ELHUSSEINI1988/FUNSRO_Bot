using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;

namespace TNBot.Update;

/// <summary>
///     Extracts a verified update package into a staging directory. Extraction is restricted to the
///     configured file allow-list and to paths inside the staging directory (zip-slip protection).
/// </summary>
public static class UpdatePackageExtractor
{
    /// <summary>
    ///     Extracts <paramref name="packagePath" /> into <paramref name="stageDirectory" />.
    /// </summary>
    /// <param name="packagePath">The verified package.</param>
    /// <param name="stageDirectory">The empty staging directory.</param>
    /// <param name="allowedFiles">Files the package may contain; every file has to be present.</param>
    /// <exception cref="InvalidDataException">The package violates the allow-list, contains an unsafe path or is incomplete.</exception>
    public static void Extract(string packagePath, string stageDirectory, IEnumerable<string> allowedFiles)
    {
        var allowed = new HashSet<string>(
            allowedFiles.Select(UpdatePackagePaths.NormalizeEntryName),
            StringComparer.OrdinalIgnoreCase
        );
        var extracted = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var root = Path.GetFullPath(stageDirectory).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;

        Directory.CreateDirectory(stageDirectory);

        using var archive = ZipFile.OpenRead(packagePath);

        foreach (var entry in archive.Entries)
        {
            // Directory entries have an empty name and are created implicitly.
            if (string.IsNullOrEmpty(entry.Name))
                continue;

            var name = UpdatePackagePaths.NormalizeEntryName(entry.FullName);

            if (!allowed.Contains(name))
                throw new InvalidDataException($"The update package contains a file that is not allowed: {name}");

            var destination = Path.GetFullPath(
                Path.Combine(stageDirectory, name.Replace('/', Path.DirectorySeparatorChar))
            );

            if (!destination.StartsWith(root, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("The update package contains an unsafe path.");

            Directory.CreateDirectory(Path.GetDirectoryName(destination));
            entry.ExtractToFile(destination, true);
            extracted.Add(name);
        }

        if (!allowed.SetEquals(extracted))
        {
            var missing = string.Join(", ", allowed.Except(extracted, StringComparer.OrdinalIgnoreCase));

            throw new InvalidDataException($"The update package is missing required files: {missing}");
        }
    }
}
