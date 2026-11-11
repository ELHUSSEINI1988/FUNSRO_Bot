using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using FunSro.Core;
using FunSro.Core.Objects;

namespace FunSro.Training.Views.Dialogs;

/// <summary>
///     Reads the optional monster-spawn catalog used by the training-area picker.
/// </summary>
internal static class MonsterSpawnCatalog
{
    private static readonly string CatalogPath = Path.Combine(
        Kernel.BasePath,
        "Data",
        "AutoRoute",
        "monster-spawns.tsv"
    );

    public static List<MonsterSpawnEntry> Load()
    {
        var entries = new List<MonsterSpawnEntry>();

        if (!File.Exists(CatalogPath))
            return entries;

        try
        {
            foreach (var line in File.ReadAllLines(CatalogPath))
            {
                if (string.IsNullOrWhiteSpace(line) || line.TrimStart().StartsWith('#'))
                    continue;

                var columns = line.Split('\t');

                if (
                    columns.Length < 7
                    || !ushort.TryParse(columns[2], out var region)
                    || !float.TryParse(columns[3], NumberStyles.Float, CultureInfo.InvariantCulture, out var x)
                    || !float.TryParse(columns[4], NumberStyles.Float, CultureInfo.InvariantCulture, out var y)
                    || !float.TryParse(columns[5], NumberStyles.Float, CultureInfo.InvariantCulture, out var z)
                )
                    continue;

                var translation = Game.ReferenceManager.GetTranslation(columns[1]);

                entries.Add(
                    new MonsterSpawnEntry
                    {
                        CodeName = columns[0],
                        DisplayName = string.IsNullOrWhiteSpace(translation) ? columns[0] : translation,
                        Position = new Position(region, x, y, z),
                        Camp = string.IsNullOrWhiteSpace(columns[6]) ? "Spawn" : columns[6],
                    }
                );
            }
        }
        catch (Exception ex)
        {
            Log.Warn(FunSro.Core.Components.LanguageManager.Text("Legacy.MonsterSpawnCatalog.83e05326b8", "[Routing] Cannot read spawn catalog: ") + ex.Message);
        }

        return entries.OrderBy(entry => entry.DisplayName).ThenBy(entry => entry.Camp).ToList();
    }
}
