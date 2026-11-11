using FunSro.Core;
using FunSro.Core.Objects.Party;

namespace FunSro.Party.Bundle.PartyMatching.Objects;

internal struct MatchingConfig
{
    /// <summary>
    ///     Gets or sets a value indicating whether [experience automatic share].
    /// </summary>
    /// <value>
    ///     <c>true</c> if [experience automatic share]; otherwise, <c>false</c>.
    /// </value>
    public bool ExperienceAutoShare
    {
        get => PlayerConfig.Get<bool>("FunSro.Party.EXPAutoShare");
        set => PlayerConfig.Set("FunSro.Party.EXPAutoShare", value);
    }

    /// <summary>
    ///     Gets or sets a value indicating whether [item automatic share].
    /// </summary>
    /// <value>
    ///     <c>true</c> if [item automatic share]; otherwise, <c>false</c>.
    /// </value>
    public bool ItemAutoShare
    {
        get => PlayerConfig.Get<bool>("FunSro.Party.ItemAutoShare");
        set => PlayerConfig.Set("FunSro.Party.ItemAutoShare", value);
    }

    /// <summary>
    ///     Gets or sets a value indicating whether [allow invitations].
    /// </summary>
    /// <value>
    ///     <c>true</c> if [allow invitations]; otherwise, <c>false</c>.
    /// </value>
    public bool AllowInvitations
    {
        get => PlayerConfig.Get<bool>("FunSro.Party.AllowInvitations");
        set => PlayerConfig.Set("FunSro.Party.AllowInvitations", value);
    }

    /// <summary>
    ///     Gets or sets the purpose.
    /// </summary>
    /// <value>The purpose.</value>
    public PartyPurpose Purpose
    {
        get => (PartyPurpose)PlayerConfig.Get<byte>("FunSro.Party.Matching.Purpose");
        set => PlayerConfig.Set("FunSro.Party.Matching.Purpose", (byte)value);
    }

    /// <summary>
    ///     Gets or sets the title.
    /// </summary>
    /// <value>The title.</value>
    public string Title
    {
        get => PlayerConfig.Get("FunSro.Party.Matching.Title", "For opening hunting on the silkroad!");
        set => PlayerConfig.Set("FunSro.Party.Matching.Title", value);
    }

    /// <summary>
    ///     Gets or sets a value indicating whether [automatic reform].
    /// </summary>
    /// <value><c>true</c> if [automatic reform]; otherwise, <c>false</c>.</value>
    public bool AutoReform
    {
        get => PlayerConfig.Get("FunSro.Party.Matching.AutoReform", false);
        set => PlayerConfig.Set("FunSro.Party.Matching.AutoReform", value);
    }

    /// <summary>
    ///     Gets or sets a value indicating whether [automatic accept from matching invite].
    /// </summary>
    /// <value><c>true</c> if [automatic accept  from matching invite]; otherwise, <c>false</c>.</value>
    public bool AutoAccept
    {
        get => PlayerConfig.Get("FunSro.Party.Matching.AutoAccept", true);
        set => PlayerConfig.Set("FunSro.Party.Matching.AutoAccept", value);
    }

    /// <summary>
    ///     Gets or sets the level from.
    /// </summary>
    /// <value>The level from.</value>
    public byte LevelFrom
    {
        get => PlayerConfig.Get<byte>("FunSro.Party.Matching.LevelFrom", 1);
        set => PlayerConfig.Set("FunSro.Party.Matching.LevelFrom", value);
    }

    /// <summary>
    ///     Gets or sets the level to.
    /// </summary>
    /// <value>The level to.</value>
    public byte LevelTo
    {
        get => PlayerConfig.Get<byte>("FunSro.Party.Matching.LevelTo", 140);
        set => PlayerConfig.Set("FunSro.Party.Matching.LevelTo", value);
    }
}
