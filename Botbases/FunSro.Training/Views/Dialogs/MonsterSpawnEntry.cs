using FunSro.Core.Objects;

namespace FunSro.Training.Views.Dialogs;

/// <summary>
///     A single monster spawn cluster from <c>monster-spawns.tsv</c>.
/// </summary>
internal sealed class MonsterSpawnEntry
{
    public string CodeName { get; set; }

    public string DisplayName { get; set; }

    public string Camp { get; set; }

    public Position Position { get; set; }

    public override string ToString()
    {
        return $"{DisplayName}  |  {Camp}  | X:{Position.X:0.0} Y:{Position.Y:0.0}";
    }
}
