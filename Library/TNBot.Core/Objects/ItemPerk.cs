#nullable enable annotations

using System.ComponentModel.DataAnnotations;
using TNBot.Core.Client.ReferenceObjects;

namespace TNBot.Core.Objects;

public class ItemPerk
{
    #region Properties

    [Required]
    public uint ItemId { get; init; }

    [Required]
    public uint Token { get; init; }

    public uint Value { get; set; }

    public uint RemainingTime { get; set; }

    public RefObjItem? Item => Game.ReferenceManager.GetRefItem(ItemId);

    #endregion Properties
}
