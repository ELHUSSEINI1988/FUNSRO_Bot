using FunSro.Core.Objects;

namespace FunSro.Tests;

/// <summary>
///     Builds packet-shaped <see cref="Position" /> values without a game client.
/// </summary>
internal static class TestPositions
{
    // Any id with the dungeon bit set makes Position.X/Y equal the sector offsets divided by ten,
    // which keeps test coordinates readable.
    public const ushort DungeonRegion = 0x8000 | 1;
    public const ushort WorldRegion = 25000; // 0x61A8, not a dungeon

    public static Position At(double x, double y, ushort region = DungeonRegion) =>
        new(new Region(region), (float)(x * 10), (float)(y * 10), 0);

    public static Position WithZ(float z, ushort region = DungeonRegion) =>
        new(new Region(region), 0, 0, z);
}
