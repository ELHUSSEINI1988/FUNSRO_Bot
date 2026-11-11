using System.Collections.Generic;
using FunSro.Core.Client.ReferenceObjects;
using FunSro.Core.Objects;

namespace FunSro.Alchemy.Bundle.Magic;

internal class MagicBundleConfig
{
    #region Properties

    /// <summary>
    ///     Gets or sets the selected item
    /// </summary>
    public InventoryItem Item { get; set; }

    /// <summary>
    ///     Gets or sets a dictionary of inventory items and the referenced magic option
    /// </summary>
    public Dictionary<InventoryItem, RefMagicOpt> MagicStones { get; set; }

    #endregion Properties
}
