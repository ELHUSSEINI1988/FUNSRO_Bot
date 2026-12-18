using FunSro.Core.Client.ReferenceObjects;
using FunSro.Core.Components;
using FunSro.Core.Network;

namespace FunSro.Core.Objects.Cos;

public class Fellow : Cos
{
    public Fellow() => Level = 0; // The spawn packet supplies the Fellow's level.

    private long _nativeHealthIncrease;
    internal long NativeHealthIncrease => System.Threading.Interlocked.Read(ref _nativeHealthIncrease);
    private long _nativeSatietyIncrease;
    internal long NativeSatietyIncrease => System.Threading.Interlocked.Read(ref _nativeSatietyIncrease);

    internal void ObserveNativeHealth(int health)
    {
        var increased = health > Health;
        Health = health;
        if (increased)
        {
            System.Threading.Interlocked.Increment(ref _nativeHealthIncrease);
            ItemUseEvidence.ObserveFellowState(this, health: true);
        }
    }

    internal void ObserveNativeSatiety(int satiety)
    {
        var increased = satiety > Satiety;
        Satiety = satiety;
        if (increased)
        {
            System.Threading.Interlocked.Increment(ref _nativeSatietyIncrease);
            ItemUseEvidence.ObserveFellowState(this, health: false);
        }
    }

    /// <summary>
    ///     Gets or sets the strength.
    /// </summary>
    /// <value>
    ///     The strength.
    /// </value>
    public ushort Strength { get; set; }

    /// <summary>
    ///     Gets or sets the intelligence.
    /// </summary>
    /// <value>
    ///     The intelligence.
    /// </value>
    public ushort Intelligence { get; set; }

    /// <summary>
    ///     Gets or sets the physical attack minimum.
    /// </summary>
    /// <value>
    ///     The physical attack minimum.
    /// </value>
    public uint PhysicalAttackMin { get; set; }

    /// <summary>
    ///     Gets or sets the physical attack maximum.
    /// </summary>
    /// <value>
    ///     The physical attack maximum.
    /// </value>
    public uint PhysicalAttackMax { get; set; }

    /// <summary>
    ///     Gets or sets the magical attack minimum.
    /// </summary>
    /// <value>
    ///     The magical attack minimum.
    /// </value>
    public uint MagicalAttackMin { get; set; }

    /// <summary>
    ///     Gets or sets the magical attack maximum.
    /// </summary>
    /// <value>
    ///     The magical attack maximum.
    /// </value>
    public uint MagicalAttackMax { get; set; }

    /// <summary>
    ///     Gets or sets the physical defence.
    /// </summary>
    /// <value>
    ///     The physical defence.
    /// </value>
    public ushort PhysicalDefence { get; set; }

    /// <summary>
    ///     Gets or sets the magical defence.
    /// </summary>
    /// <value>
    ///     The magical defence.
    /// </value>
    public ushort MagicalDefence { get; set; }

    /// <summary>
    ///     Gets or sets the hit rate.
    /// </summary>
    /// <value>
    ///     The hit rate.
    /// </value>
    public ushort HitRate { get; set; }

    /// <summary>
    ///     Gets or sets the satiety.
    /// </summary>
    /// <value>
    ///     The satiety.
    /// </value>
    public int Satiety { get; set; }

    /// <summary>
    ///     Gets or sets the stored sp.
    /// </summary>
    /// <value>
    ///     The stored sp.
    /// </value>
    public int StoredSp { get; set; }

    /// <summary>
    ///     Gets or sets a value indicating whether this cos is offensive
    /// </summary>
    /// <value>
    ///     <c>true</c> if this cos is offensive; otherwise, <c>false</c>.
    /// </value>
    public bool IsCounterAttackOn => (Settings & 0x10) == 0x10;

    /// <summary>
    ///     Gets the maximum experience.
    /// </summary>
    /// <value>
    ///     The maximum experience.
    /// </value>
    public override long MaxExperience => Game.ReferenceManager.GetRefLevel(Level).Exp_C_Pet2;

    /// <summary>
    ///     Gets the maximum stored sp.
    /// </summary>
    /// <value>
    ///     The maximum stored sp.
    /// </value>
    public int MaxStoredSp => Game.ReferenceManager.GetRefLevel(Level).StoredSp_Pet2;

    private bool _missingHealthPotionLogged;
    private bool _unknownHealthPotionLevelLogged;

    internal InventoryItem FindHealthPotion(CharacterInventory inventory)
        => inventory.GetItem(item => item.Amount > 0 && item.Record?.IsFellowHpPotionForLevel(Level) == true);

    public override bool UseHealthPotion()
    {
        var player = Game.Player;
        if (player?.Inventory == null || UniqueId == 0 || Health <= 0)
            return false;
        if (Level == 0)
        {
            if (!_unknownHealthPotionLevelLogged)
                Log.Notify($"[FellowPotion] HP potion skipped for Fellow {UniqueId}; native level is unknown.");
            _unknownHealthPotionLevelLogged = true;
            return false;
        }
        _unknownHealthPotionLevelLogged = false;
        var potion = FindHealthPotion(player.Inventory);
        if (potion == null)
        {
            if (!_missingHealthPotionLogged)
                Log.Notify($"[FellowPotion] No compatible HP potion available for Fellow {UniqueId} at level {Level}.");
            _missingHealthPotionLogged = true;
            return false;
        }
        _missingHealthPotionLogged = false;

        var owner = Kernel.Proxy?.Server;
        return potion.TryUseFor(UniqueId, () => ReferenceEquals(Game.Player, player)
            && ReferenceEquals(Kernel.Proxy?.Server, owner)
            && ReferenceEquals(player.Fellow, this) && Health > 0
            && ReferenceEquals(player.Inventory.GetItemAt(potion.Slot), potion)
            && potion.Amount > 0 && potion.Record?.IsFellowHpPotionForLevel(Level) == true
            && ItemUseEvidence.MaySubmitFellowPotion(owner, this, potion.Slot, potion.ItemId, potion.Amount,
                System.Environment.TickCount64));
    }

    /// <summary>
    ///     Uses the hunger potion.
    /// </summary>
    /// <returns></returns>
    public bool UseSatietyPotion()
    {
        var player = Game.Player;
        var owner = Kernel.Proxy?.Server;
        if (player?.Inventory == null || !ReferenceEquals(player.Fellow, this) || UniqueId == 0 || Health <= 0)
            return false;

        var item = player.Inventory.GetItem(p =>
            p.Amount > 0 && p.Record?.IsPet2SatietyPotion == true
            && (
                p.Record.ReqLevelType1 == ObjectReqLevelType.None
                || (Level >= p.Record.ReqLevel1 && Level <= p.Record.ReqLevel2)
            )
        );
        if (item == null)
            return false;

        return item.TryUseFor(UniqueId, () => ReferenceEquals(Game.Player, player)
            && ReferenceEquals(Kernel.Proxy?.Server, owner) && ReferenceEquals(player.Fellow, this)
            && Health > 0 && ReferenceEquals(player.Inventory.GetItemAt(item.Slot), item)
            && ItemUseEvidence.MaySubmitFellowSatietyPotion(owner, this, item.Slot, item.ItemId, item.Amount,
                System.Environment.TickCount64));
    }

    //public override bool UseBadStatusPotion()
    //{
    //    return false;
    //}

    public override void Deserialize(Packet packet)
    {
        Experience = packet.ReadLong();
        Level = packet.ReadByte();
        Satiety = packet.ReadInt();
        var unknown1 = packet.ReadUShort();
        StoredSp = packet.ReadInt();
        var unknown2 = packet.ReadInt();
        Settings = packet.ReadInt();
        Name = packet.ReadString();
        Inventory = new InventoryItemCollection(packet);

        if (string.IsNullOrWhiteSpace(Name))
            Name = LanguageManager.GetLangBySpecificKey("FunSro", "LabelPetName");
    }
}
