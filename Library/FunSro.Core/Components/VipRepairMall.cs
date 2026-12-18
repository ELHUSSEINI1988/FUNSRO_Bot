#if !LITE
// The Item Mall (F10) feature is compiled out in the Lite edition (see Directory.Build.props).
using System;
using System.Collections.Generic;
using System.Linq;
using FunSro.Core.Client.ReferenceObjects;
using FunSro.Core.Event;
using FunSro.Core.Network;
using FunSro.Core.Objects;
using FunSro.Core.Objects.Inventory;
using FunSro.FileSystem;

namespace FunSro.Core.Components;

/// <summary>
///     Buys the selected Item Mall (F10) products for the player.
///     The product catalogue is read from the Item Mall of the client that is currently configured
///     (<c>GROUP_MALL</c> in the reference data), so every server offers its own list instead of a
///     hard coded one. Only one purchase is kept in flight at a time. The server response is
///     verified against the purchase that was sent and then rewritten into an inventory pick-up
///     request, because the client expects to pick the purchased package up from the inventory.
///     Whenever the server state cannot be verified the component stops itself and asks for a
///     re-login, so the inventory is never desynchronised silently.
/// </summary>
public static class VipRepairMall
{
    /// <summary>
    ///     Player config key of the package that is treated as the premium (x2 exp / Thượng hạng)
    ///     time ticket. The ticket code differs between servers, so the player marks the item in the
    ///     Item Mall view instead of relying on a hard coded code list.
    /// </summary>
    private const string PremiumPackageKey = "FunSro.Items.VipMall.PremiumPackage";

    private const string ConfigPrefix = "FunSro.Items.VipMall.";
    private const string SelectedSuffix = ".Selected";
    private const string PackagesSuffix = ".Packages";

    private const string PremiumUnconfirmedKey = "FunSro.Items.VipMall.PremiumUnconfirmed";
    private const string PremiumPurchaseUnconfirmedKey = "FunSro.Items.VipMall.PremiumPurchaseUnconfirmed";

    private const string ReferenceFolder = "server_dep\\silkroad\\textdata";
    private const string PackageItemIndexPath = ReferenceFolder + "\\RefPackageItem.txt";

    private const ushort PurchaseOpcode = 0x7034;
    private const ushort PickItemOpcode = 0xB034;
    private const ushort UseItemOpcode = 0x704C;

    private const int FirstInventorySlot = 13;
    private const int AmmunitionPetSlot = 7;
    private const int MaxPackagesPerProduct = 10;
    private const int ResponseTimeoutSeconds = 15;
    private const int PremiumUseTimeoutSeconds = 15;

    private static readonly object Sync = new();

    private static bool _initialized;

    private static Product[] _products = Array.Empty<Product>();
    private static QueuedProduct[] _queue = Array.Empty<QueuedProduct>();
    private static string _status = FunSro.Core.Components.LanguageManager.Text("Legacy.VipRepairMall.0498a09046", "Auto purchase disabled.");
    private static string _premiumPackage = string.Empty;

    private static Dictionary<string, uint> _packageItemIds;
    private static IFileSystem _packageItemIdsSource;

    private static bool _armed;
    private static bool _requiresRelogin;
    private static int _currentProductIndex;
    private static int _remainingPackages;

    private static Product _pendingPurchase;
    private static Packet _pendingPickPacket;
    private static byte[] _lastPurchaseResponse;
    private static DateTime _purchaseSentAt;

    private static bool _premiumUsePending;
    private static DateTime _premiumUseSentAt;

    private static bool _petTransferPending;
    private static DateTime _inventoryActionCooldownUntil;

    /// <summary>
    ///     Reserves the inventory for a pet transfer so the component does not start a purchase in
    ///     the middle of it.
    /// </summary>
    /// <returns><c>true</c> when the reservation was granted.</returns>
    public static bool BeginPetTransfer()
    {
        lock (Sync)
        {
            if (_pendingPurchase != null || _premiumUsePending || _petTransferPending)
                return false;

            _petTransferPending = true;

            return true;
        }
    }

    /// <summary>
    ///     Releases a reservation made by <see cref="BeginPetTransfer" />.
    /// </summary>
    /// <param name="confirmed">Whether the transfer finished as expected.</param>
    public static void EndPetTransfer(bool confirmed)
    {
        lock (Sync)
        {
            _petTransferPending = false;
            _inventoryActionCooldownUntil = DateTime.UtcNow.AddSeconds(2.0);

            if (!confirmed)
            {
                AbortForManualInterference(
                    FunSro.Core.Components.LanguageManager.Text("Legacy.VipRepairMall.b7a0f6e709", "Pet transfer unconfirmed; F10 purchase blocked to avoid overlapping transactions.")
                );
            }
        }
    }

    /// <summary>
    ///     Gets the human readable state of the component (shown in the Item Mall view).
    /// </summary>
    public static string Status
    {
        get
        {
            lock (Sync)
            {
                return _status;
            }
        }
    }

    /// <summary>
    ///     Gets a value indicating whether automatic buying is enabled.
    /// </summary>
    public static bool Armed
    {
        get
        {
            lock (Sync)
            {
                return _armed;
            }
        }
    }

    /// <summary>
    ///     Gets a value indicating whether a purchase or a premium ticket use is in flight.
    /// </summary>
    public static bool Busy
    {
        get
        {
            lock (Sync)
            {
                return _pendingPurchase != null || _premiumUsePending;
            }
        }
    }

    /// <summary>
    ///     Gets a value indicating whether a pet transfer reservation is active.
    /// </summary>
    public static bool PetTransferPending
    {
        get
        {
            lock (Sync)
            {
                return _petTransferPending;
            }
        }
    }

    /// <summary>
    ///     Gets the number of times the product catalogue was rebuilt. The Item Mall view reloads its
    ///     rows when the version changes, e.g. after the game data finished loading.
    /// </summary>
    public static int CatalogVersion { get; private set; }

    /// <summary>
    ///     Gets the products that were loaded from the game data.
    /// </summary>
    public static IReadOnlyList<Product> Products
    {
        get
        {
            lock (Sync)
            {
                return Array.AsReadOnly(_products);
            }
        }
    }

    /// <summary>
    ///     Blocks automatic buying for a while so another component can use the inventory.
    /// </summary>
    /// <param name="cooldownMilliseconds">Minimum time the inventory must stay reserved.</param>
    /// <returns><c>true</c> when the reservation was granted.</returns>
    public static bool TryReserveInventoryAction(int cooldownMilliseconds)
    {
        lock (Sync)
        {
            if (_pendingPurchase != null || _premiumUsePending || _petTransferPending)
                return false;

            var reservedUntil = DateTime.UtcNow.AddMilliseconds(Math.Max(0, cooldownMilliseconds));

            if (reservedUntil > _inventoryActionCooldownUntil)
                _inventoryActionCooldownUntil = reservedUntil;

            return true;
        }
    }

    /// <summary>
    ///     Subscribes the component to the events it needs. Calling it more than once has no effect.
    /// </summary>
    public static void Initialize()
    {
        if (_initialized)
            return;

        _initialized = true;

        EventManager.SubscribeEvent("OnTick", OnTick);
        EventManager.SubscribeEvent("OnStartBot", RestoreSelections);
        EventManager.SubscribeEvent("OnLoadGameData", LoadProducts);
        EventManager.SubscribeEvent("OnAgentServerDisconnected", ResetSession);
        EventManager.SubscribeEvent("OnEnterGame", ResetSession);
    }

    /// <summary>
    ///     Restores the selection saved in <c>PlayerConfig</c> and arms the component.
    /// </summary>
    public static void RestoreSelections()
    {
        lock (Sync)
        {
            if (_armed || _pendingPurchase != null || _premiumUsePending || _requiresRelogin || !Game.Ready)
                return;

            if (_products.Length == 0)
                LoadProducts();

            var selections = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

            foreach (var product in _products)
            {
                if (!product.Available || !IsSelected(product))
                    continue;

                selections[product.PackageCode] = GetSelectedPackages(product);
            }

            if (selections.Count > 0)
                Arm(selections);
        }
    }

    /// <summary>
    ///     Reads the Item Mall (F10) catalogue of the current client: every product the mall of this
    ///     server actually sells. The list is derived from the client reference data
    ///     (<c>GROUP_MALL</c> → shops → tabs → goods → package), so it follows the server the bot is
    ///     connected to instead of a hard coded product list.
    /// </summary>
    public static void LoadProducts()
    {
        lock (Sync)
        {
            if (_armed || _pendingPurchase != null)
                return;

            var products = new List<Product>();
            string error = null;

            try
            {
                var mallGroup = FindMallGroup();
                var packageItemIds = GetMallPackageItemIds();

                AddMallProducts(mallGroup, packageItemIds, products);

                Log.Debug(
                    $"[ItemMall] {mallGroup.CodeName} (id {mallGroup.Id}): "
                        + $"{products.Count} product(s), "
                        + $"{products.Count(product => !product.Available)} unavailable."
                );
            }
            catch (Exception ex)
            {
                error = ex.Message;

                Log.Debug(
                    $"[ItemMall] Could not read the Item Mall reference data: {ex.GetType().Name}: {ex.Message}"
                );
            }

            _premiumPackage = PlayerConfig.Get<string>(PremiumPackageKey, string.Empty) ?? string.Empty;
            _products = products.ToArray();
            CatalogVersion++;

            if (error != null)
                _status = FunSro.Core.Components.LanguageManager.Text("Legacy.VipRepairMall.b6db740958", "Cannot read client Item Mall data: ") + error;
        }
    }

    /// <summary>
    ///     Finds the shop group of the Item Mall of the current client.
    /// </summary>
    private static RefShopGroup FindMallGroup()
    {
        var groups = Game.ReferenceManager.ShopGroups.Values
            .Where(group => group != null && group.Service == 1)
            .ToArray();

        var mall = groups.FirstOrDefault(
            group => string.Equals(group.CodeName, "GROUP_MALL", StringComparison.OrdinalIgnoreCase)
        );

        if (mall != null)
            return mall;

        // Some clients rename the group: the mall is the group whose shops are all MALL_* shops.
        foreach (var group in groups)
        {
            var shops = (group.GetShops() ?? new List<RefShop>())
                .Where(shop => shop != null)
                .ToArray();

            if (shops.Length > 0
                && shops.All(shop => shop.CodeName.StartsWith("MALL_", StringComparison.OrdinalIgnoreCase)))
            {
                return group;
            }
        }

        throw new InvalidOperationException(FunSro.Core.Components.LanguageManager.Text("Mall.MissingGroup", "Client lacks Item Mall shop group (GROUP_MALL)."));
    }

    /// <summary>
    ///     Enumerates every good of the mall group and adds the consumable products to the catalogue.
    /// </summary>
    private static void AddMallProducts(
        RefShopGroup mallGroup,
        IReadOnlyDictionary<string, uint> packageItemIds,
        ICollection<Product> products
    )
    {
        var shops = mallGroup.GetShops().Where(shop => shop != null).ToArray();
        var seenPackages = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        for (var shopIndex = 0; shopIndex < shops.Length; shopIndex++)
        {
            var tabs = shops[shopIndex].GetTabs();

            for (var tabIndex = 0; tabIndex < tabs.Count; tabIndex++)
            {
                var tab = tabs[tabIndex];
                var tabName = GetTabDisplayName(tab);

                foreach (var good in tab.GetGoods())
                {
                    if (good == null || good.Service != 1)
                        continue;

                    // A package sold in more than one slot is bought from its first slot only.
                    if (!seenPackages.Add(good.RefPackageItemCodeName))
                        continue;

                    var product = CreateProduct(
                        good,
                        mallGroup.Id,
                        shopIndex,
                        tabIndex,
                        tabName,
                        packageItemIds
                    );

                    if (product != null)
                        products.Add(product);
                }
            }
        }
    }

    /// <summary>
    ///     Creates the product of a single mall good, or returns <c>null</c> when the good cannot be
    ///     offered (missing reference data, or not a consumable).
    /// </summary>
    private static Product CreateProduct(
        RefShopGood good,
        int shopGroupId,
        int shopIndex,
        int tabIndex,
        string tabName,
        IReadOnlyDictionary<string, uint> packageItemIds
    )
    {
        if (shopIndex > byte.MaxValue || tabIndex > byte.MaxValue)
        {
            Log.Debug(FunSro.Core.Components.LanguageManager.Text("Legacy.VipRepairMall.0159cdaaf7", "[ItemMall] Skipping {0}: too many shops/tabs.", good.RefPackageItemCodeName));

            return null;
        }

        var package = Game.ReferenceManager.GetRefPackageItem(good.RefPackageItemCodeName);

        if (package == null)
        {
            Log.Debug(FunSro.Core.Components.LanguageManager.Text("Legacy.VipRepairMall.17805ba13e", "[ItemMall] Skipping {0}: package absent from client.", good.RefPackageItemCodeName));

            return null;
        }

        var item = Game.ReferenceManager.GetRefItem(package.RefItemCodeName);

        if (item == null)
        {
            Log.Debug(
                FunSro.Core.Components.LanguageManager.Text("Legacy.VipRepairMall.57da455fa0", "[ItemMall] Skipping {0}: ", good.RefPackageItemCodeName)
                    + FunSro.Core.Components.LanguageManager.Text("Legacy.VipRepairMall.5bdecec793", "client lacks item {0}.", package.RefItemCodeName)
            );

            return null;
        }

        // The view only lists consumables: equipment, avatars and pets cannot be picked up by the
        // automatic purchase flow yet.
        if (item.TypeID2 != 3)
            return null;

        var product = new Product
        {
            ItemCode = item.CodeName,
            PackageCode = good.RefPackageItemCodeName,
            Item = item,
            TabName = tabName,
            ShopGroupId = (ushort)shopGroupId,
            ShopIndex = (byte)shopIndex,
            TabIndex = (byte)tabIndex,
            SlotIndex = good.SlotIndex,
        };

        // Clients do not always ship the package amount (`Data`): mall packages of single items
        // (tickets, pets, booths, alchemy stones) report zero while one item is bought.
        var bundleSize = package.Data > 0 ? package.Data : 1;

        if (bundleSize > ushort.MaxValue || (item.MaxStack > 0 && bundleSize > item.MaxStack))
        {
            product.Error = FunSro.Core.Components.LanguageManager.Text("Legacy.VipRepairMall.640ae7afcb", "Package {0} has invalid quantity ({1}).", product.PackageCode, package.Data);

            return product;
        }

        product.BundleSize = (ushort)bundleSize;

        if (!packageItemIds.TryGetValue(product.PackageCode, out product.PackageItemId))
            product.Error = string.Format(FunSro.Core.Components.LanguageManager.Text("Mall.MissingPackageId", "RefPackageItem has no ID for package {0}."), product.PackageCode);

        return product;
    }

    /// <summary>
    ///     Resolves the display name of a mall tab, falling back to the tab code.
    /// </summary>
    private static string GetTabDisplayName(RefShopTab tab)
    {
        var name = string.IsNullOrEmpty(tab.StrID128_Tab)
            ? null
            : Game.ReferenceManager.GetTranslation(tab.StrID128_Tab);

        if (string.IsNullOrWhiteSpace(name) || string.Equals(name, tab.StrID128_Tab, StringComparison.Ordinal))
            return tab.CodeName;

        return name;
    }

    /// <summary>
    ///     Checks whether the product is selected for automatic buying.
    /// </summary>
    public static bool IsSelected(Product product)
    {
        if (product == null)
            return false;

        var key = ConfigPrefix + product.PackageCode + SelectedSuffix;

        if (PlayerConfig.Exists(key))
            return PlayerConfig.Get<bool>(key, false);

        // Migration: earlier builds stored the selection by item code.
        return PlayerConfig.Get<bool>(ConfigPrefix + product.ItemCode + SelectedSuffix, false);
    }

    /// <summary>
    ///     Gets the number of packages configured for the product (1-10).
    /// </summary>
    public static int GetSelectedPackages(Product product)
    {
        if (product == null)
            return 1;

        var key = ConfigPrefix + product.PackageCode + PackagesSuffix;
        var packages = PlayerConfig.Exists(key)
            ? PlayerConfig.Get<int>(key, 1)
            : PlayerConfig.Get<int>(ConfigPrefix + product.ItemCode + PackagesSuffix, 1);

        return Math.Clamp(packages, 1, MaxPackagesPerProduct);
    }

    /// <summary>
    ///     Stores the selection of the product in <c>PlayerConfig</c>.
    /// </summary>
    public static void SetSelection(Product product, bool selected, int packages)
    {
        if (product == null)
            return;

        PlayerConfig.Set(ConfigPrefix + product.PackageCode + SelectedSuffix, selected);
        PlayerConfig.Set(
            ConfigPrefix + product.PackageCode + PackagesSuffix,
            Math.Clamp(packages, 1, MaxPackagesPerProduct)
        );
    }

    /// <summary>
    ///     Gets the package code that is treated as the premium (x2HH) ticket, or an empty string.
    /// </summary>
    public static string PremiumPackage => _premiumPackage;

    /// <summary>
    ///     Checks whether the product is the premium (x2HH) ticket marked by the player.
    /// </summary>
    public static bool IsPremium(Product product)
    {
        return product != null
            && !string.IsNullOrEmpty(_premiumPackage)
            && string.Equals(product.PackageCode, _premiumPackage, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    ///     Marks the product as the premium (x2HH) ticket, or clears the mark when <c>null</c>.
    /// </summary>
    public static void SetPremiumPackage(Product product)
    {
        lock (Sync)
        {
            _premiumPackage = product?.PackageCode ?? string.Empty;

            PlayerConfig.Set(PremiumPackageKey, _premiumPackage);
            PlayerConfig.Save();

            _status = product == null
                ? FunSro.Core.Components.LanguageManager.Text("Legacy.VipRepairMall.8e147bbd6e", "Premium ticket selection cleared.")
                : FunSro.Core.Components.LanguageManager.Text("Legacy.VipRepairMall.1b64e5f3e7", "Set {0} as premium ticket (x2HH).", product.Name);
        }
    }

    /// <summary>
    ///     Maps a mall package code (<c>PACKAGE_ITEM_MALL_...</c>) to the package item id that is sent
    ///     with the purchase packet. Clients ship <c>RefPackageItem.txt</c> in two layouts: iSRO ships
    ///     a list of the split <c>refpackageitem_*.txt</c> files, while most private servers (Lac Viet,
    ///     VTC, ...) ship the data rows directly, so both layouts have to be supported.
    /// </summary>
    private static IReadOnlyDictionary<string, uint> GetMallPackageItemIds()
    {
        if (_packageItemIds != null && ReferenceEquals(_packageItemIdsSource, Game.MediaPk2))
            return _packageItemIds;

        var ids = new Dictionary<string, uint>(StringComparer.OrdinalIgnoreCase);

        try
        {
            if (Game.MediaPk2.TryGetFile(PackageItemIndexPath, out var indexFile))
            {
                var text = indexFile.ReadAllText();
                var lines = text.Split('\n')
                    .Select(line => line.Trim())
                    .Where(line => line.Length > 0 && !line.StartsWith("//"))
                    .ToArray();

                if (IsFileList(lines))
                {
                    foreach (var file in Game.MediaPk2.GetFileList(ReferenceFolder, lines))
                        CollectPackageItemIds(file.ReadAllText(), ids);
                }
                else
                {
                    CollectPackageItemIds(text, ids);
                }
            }
        }
        catch (Exception ex)
        {
            Log.Debug(
                $"[ItemMall] Could not read the package item ids: {ex.GetType().Name}: {ex.Message}"
            );
        }

        _packageItemIds = ids;
        _packageItemIdsSource = Game.MediaPk2;

        return ids;
    }

    /// <summary>
    ///     Determines whether <c>RefPackageItem.txt</c> only lists the names of the split data files
    ///     instead of containing the reference rows themselves.
    /// </summary>
    private static bool IsFileList(IReadOnlyList<string> lines)
    {
        return lines.Count > 0
            && lines[0].IndexOf('\t') < 0
            && lines[0].EndsWith(".txt", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    ///     Collects the <c>package code -&gt; package item id</c> pairs of a reference data block.
    ///     The column layout is <c>Service, Country, ID, CodeName, ...</c>.
    /// </summary>
    private static void CollectPackageItemIds(string text, IDictionary<string, uint> ids)
    {
        foreach (var line in text.Split('\n'))
        {
            var fields = line.Trim().Split('\t');

            if (fields.Length < 4 || fields[0] != "1")
                continue;

            if (!uint.TryParse(fields[2], out var packageItemId) || packageItemId == 0U)
                continue;

            ids[fields[3]] = packageItemId;
        }
    }

    /// <summary>
    ///     Starts automatic buying for the given selection.
    /// </summary>
    /// <param name="selections">Package code to number of packages (1-10) mapping.</param>
    /// <returns><c>true</c> when the component was armed.</returns>
    public static bool Arm(IReadOnlyDictionary<string, int> selections)
    {
        lock (Sync)
        {
            if (_armed
                || _pendingPurchase != null
                || _premiumUsePending
                || _requiresRelogin
                || DateTime.UtcNow < _inventoryActionCooldownUntil
                || !Game.Ready)
            {
                return false;
            }

            if (selections == null || selections.Count == 0)
                return false;

            LoadProducts();

            var knownPackages = new HashSet<string>(
                _products.Select(product => product.PackageCode),
                StringComparer.OrdinalIgnoreCase
            );

            if (selections.Any(
                    selection =>
                        selection.Value < 1
                        || selection.Value > MaxPackagesPerProduct
                        || !knownPackages.Contains(selection.Key)
                ))
            {
                return false;
            }

            var queue = new List<QueuedProduct>();

            foreach (var product in _products)
            {
                if (!selections.TryGetValue(product.PackageCode, out var packages))
                    continue;

                if (!product.Available || !CanBuy(product))
                {
                    _status = FunSro.Core.Components.LanguageManager.Text("Legacy.VipRepairMall.82e49d2f14", "Cannot purchase {0}: check data, level and race.", product.Name);

                    return false;
                }

                queue.Add(
                    new QueuedProduct(product, IsPremium(product) ? 1 : packages)
                );
            }

            _queue = queue.OrderBy(entry => GetPurchasePriority(entry.Product)).ToArray();
            _currentProductIndex = 0;
            _remainingPackages = 0;
            _armed = true;
            _status = FunSro.Core.Components.LanguageManager.Text("Legacy.VipRepairMall.7e62e10800", "Enabled; purchase depleted items while Training runs.");

            return true;
        }
    }

    /// <summary>
    ///     Stops automatic buying.
    /// </summary>
    /// <param name="reason">Reason shown in <see cref="Status" />.</param>
    public static void Stop(string reason)
    {
        lock (Sync)
        {
            _armed = false;
            _remainingPackages = 0;
            _status = reason;
        }
    }

    /// <summary>
    ///     Checks whether the product can currently be bought by the player.
    /// </summary>
    /// <param name="product">Product to check.</param>
    public static bool CanBuy(Product product)
    {
        if (!Game.Ready || Game.Player == null || product?.Item == null || !product.CanAutoBuy)
            return false;

        if (product.Item.ReqLevel1 > Game.Player.Level)
            return false;

        // Chinese characters use arrows (quiver), European characters use bolts.
        if (product.Item.IsAmmunition)
        {
            if (product.Item.TypeID4 == 1 && Game.Player.Race != ObjectCountry.Chinese)
                return false;

            if (product.Item.TypeID4 == 2 && Game.Player.Race != ObjectCountry.Europe)
                return false;
        }

        return true;
    }

    /// <summary>
    ///     Counts how many items of the product the player already carries.
    /// </summary>
    /// <param name="product">Product to count.</param>
    public static int Count(Product product)
    {
        return Game.Player.Inventory.Where(item => MatchesProduct(item, product))
            .Sum(item => (int)item.Amount);
    }

    /// <summary>
    ///     Checks whether the armed queue contains a product matching the given filter and whether
    ///     that product can currently be bought. Used by the protection handlers to skip their own
    ///     supply logic while the Item Mall provides the supplies.
    /// </summary>
    /// <param name="filter">Item type filter.</param>
    public static bool HasAutomaticSupply(TypeIdFilter filter)
    {
        lock (Sync)
        {
            return _armed
                && !_requiresRelogin
                && Game.Ready
                && _queue.Any(
                    entry => filter.EqualsRefItem(entry.Product.Item) && CanBuy(entry.Product)
                );
        }
    }

    /// <summary>
    ///     Builds the Item Mall purchase payload for the product.
    /// </summary>
    /// <param name="product">Product to buy.</param>
    /// <exception cref="InvalidOperationException">The product data is incomplete.</exception>
    public static byte[] PurchasePayload(Product product)
    {
        if (product == null || !product.Available)
            throw new InvalidOperationException("Unknown mall product.");

        var packet = new Packet(PurchaseOpcode);
        packet.WriteByte(24);
        packet.WriteUShort(product.ShopGroupId);
        packet.WriteByte(product.ShopIndex);
        packet.WriteByte(product.TabIndex);
        packet.WriteByte(product.SlotIndex);
        packet.WriteString(product.PackageCode, 20127);
        packet.WriteUShort(1);
        packet.WriteULong(0UL);
        packet.WriteUInt(product.PackageItemId);

        return packet.GetBytes();
    }

    /// <summary>
    ///     Called when the player bought something in the Item Mall manually: automatic buying is
    ///     stopped so the two flows never interleave.
    /// </summary>
    public static void ObserveManualPurchase()
    {
        lock (Sync)
        {
            if (_armed)
                Stop(FunSro.Core.Components.LanguageManager.Text("Legacy.VipRepairMall.b2f49b5eea", "Auto purchase stopped for manual Item Mall purchase."));

            _lastPurchaseResponse = null;
        }
    }

    /// <summary>
    ///     Rewrites the verified purchase response into the pick-up request the client expects.
    /// </summary>
    /// <param name="original">Response packet coming from the server.</param>
    /// <returns>
    ///     The pick-up packet, <paramref name="original" /> when the packet is unrelated, or
    ///     <c>null</c> when the packet must be swallowed.
    /// </returns>
    public static Packet RewritePurchaseForClient(Packet original)
    {
        var bytes = original.GetBytes();

        lock (Sync)
        {
            if (_pendingPurchase == null)
            {
                if (_lastPurchaseResponse != null && bytes.SequenceEqual(_lastPurchaseResponse))
                    return null;

                return original;
            }

            if (bytes.Length != 0 && bytes[0] != 1)
            {
                AbortForManualInterference(
                    FunSro.Core.Components.LanguageManager.Text("Legacy.VipRepairMall.b3aeadd711", "Transaction rejected or unknown. Check balance and inventory.")
                );

                return null;
            }

            if (bytes.Length < 2 || bytes[1] != 24)
                return original;

            try
            {
                if (!IsMatchingPurchaseResponse(bytes, _pendingPurchase)
                    || bytes.Length != 15
                    || bytes[7] != 1
                    || bytes[8] < FirstInventorySlot
                    || bytes[8] >= Game.Player.Inventory.Capacity
                    || BitConverter.ToUInt16(bytes, 9) != 1
                    || BitConverter.ToUInt32(bytes, 11) != 0U)
                {
                    throw new InvalidOperationException();
                }

                if (_lastPurchaseResponse != null && bytes.SequenceEqual(_lastPurchaseResponse))
                    return null;

                if (Game.Player.Inventory.GetItemAt(bytes[8]) != null)
                    throw new InvalidOperationException();

                var pick = new Packet(PickItemOpcode);
                pick.WriteByte(1);
                pick.WriteByte(InventoryOperation.SP_PICK_ITEM);
                pick.WriteByte(bytes[8]);

                if (Game.ClientType > GameClientType.Thailand)
                    pick.WriteInt(0);

                pick.WriteUInt(_pendingPurchase.Item.ID);
                pick.WriteUShort(_pendingPurchase.BundleSize);

                _pendingPickPacket = pick;
                _lastPurchaseResponse = bytes;

                return pick;
            }
            catch
            {
                AbortForManualInterference(
                    FunSro.Core.Components.LanguageManager.Text("Legacy.VipRepairMall.e21b005b42", "Unexpected purchase response or occupied destination slot.")
                );

                return null;
            }
        }
    }

    /// <summary>
    ///     Called when the server acknowledged the rewitten pick-up request.
    /// </summary>
    /// <param name="response">Pick-up response packet.</param>
    internal static void OnPickResponse(Packet response)
    {
        lock (Sync)
        {
            if (_pendingPurchase == null || response != _pendingPickPacket)
                return;

            var name = _pendingPurchase.Name;

            if (IsPremium(_pendingPurchase))
            {
                PlayerConfig.Set<bool>(PremiumPurchaseUnconfirmedKey, false);
                PlayerConfig.Save();
            }

            _pendingPurchase = null;
            _pendingPickPacket = null;
            _remainingPackages = Math.Max(0, _remainingPackages - 1);
            _inventoryActionCooldownUntil = DateTime.UtcNow.AddSeconds(3.0);

            if (!_requiresRelogin)
            {
                _status = _armed
                    ? FunSro.Core.Components.LanguageManager.Text("Legacy.VipRepairMall.0b407427c1", "Received one package of {0}; {1} remain in this batch.", name, _remainingPackages)
                    : FunSro.Core.Components.LanguageManager.Text("Legacy.VipRepairMall.d3cc7a9823", "Final transaction received: {0}. Auto purchase stopped.", name);
            }

            Log.Notify(FunSro.Core.Components.LanguageManager.Text("Legacy.VipRepairMall.59cb649d3f", "Item Mall: received one package of {0}.", name));

            if (_remainingPackages == 0 && _queue.Length != 0)
                _currentProductIndex = (_currentProductIndex + 1) % _queue.Length;
        }
    }

    /// <summary>
    ///     Checks whether the premium (Thượng hạng) buff is active.
    /// </summary>
    public static bool HasPremiumBuff()
    {
        if (!Game.Ready)
            return false;

        var state = Game.Player?.State;

        if (state?.ActiveBuffs == null)
            return false;

        // The buff list is changed by the packet handler thread while the tick enumerates it; a
        // snapshot keeps the tick from failing with "Collection was modified".
        foreach (var skill in state.ActiveBuffs.ToArray())
        {
            if (skill == null)
                continue;

            if (skill.Record?.Basic_Code == "SKILL_MALL_PRE_APRU_4W_01" || skill.Id == 5412U)
                return true;
        }

        return false;
    }

    private static int GetPurchasePriority(Product product)
    {
        if (product.Item.TypeID3 == 1)
            return 0;

        return product.Item.IsAmmunition ? 1 : 2;
    }

    private static bool MatchesProduct(InventoryItem item, Product product)
    {
        if (item.Record == null || item.Amount <= 0)
            return false;

        var inCarriedSlot = item.Slot >= FirstInventorySlot
            || (item.Slot == AmmunitionPetSlot && product.Item.IsAmmunition);

        if (!inCarriedSlot)
            return false;

        if (item.Record.CodeName == product.ItemCode)
            return true;

        return product.Item.IsAmmunition
            && item.Record.IsAmmunition
            && item.Record.TypeID4 == product.Item.TypeID4;
    }

    private static bool HasAmmunitionInPetInventory(Product product)
    {
        if (!product.Item.IsAmmunition)
            return false;

        var abilityPet = Game.Player.AbilityPet;

        return abilityPet != null
            && abilityPet.Inventory.Any(
                item =>
                    item.Amount > 0
                    && item.Record != null
                    && item.Record.IsAmmunition
                    && item.Record.TypeID4 == product.Item.TypeID4
            );
    }

    private static bool IsMatchingPurchaseResponse(byte[] response, Product product)
    {
        return response.Length >= 7
            && response[0] == 1
            && response[1] == 24
            && BitConverter.ToUInt16(response, 2) == product.ShopGroupId
            && response[4] == product.ShopIndex
            && response[5] == product.TabIndex
            && response[6] == product.SlotIndex;
    }

    /// <summary>
    ///     Stops buying and blocks further attempts until the next session, because the inventory
    ///     can no longer be trusted.
    /// </summary>
    private static void AbortForManualInterference(string reason)
    {
        _requiresRelogin = true;

        // Release the in-flight transaction: leaving a pending purchase behind keeps Busy true
        // forever, which blocks the player's own Item Mall purchases (MallPurchaseHook) and keeps
        // the Item Mall view disabled until the next login.
        _pendingPurchase = null;
        _pendingPickPacket = null;
        _lastPurchaseResponse = null;
        _premiumUsePending = false;

        Stop(reason + FunSro.Core.Components.LanguageManager.Text("Legacy.VipRepairMall.ed02a019aa", " Purchase stopped; log in again to synchronize inventory."));
        Log.Warn(_status);
    }

    private static void SetPremiumUnconfirmed(bool value)
    {
        PlayerConfig.Set<bool>(PremiumUnconfirmedKey, value);
        PlayerConfig.Save();
    }

    private static void ResetSession()
    {
        lock (Sync)
        {
            Stop(FunSro.Core.Components.LanguageManager.Text("Legacy.VipRepairMall.ed585dff4f", "Session changed; selected items purchased when Training starts."));
            _pendingPurchase = null;
            _pendingPickPacket = null;
            _lastPurchaseResponse = null;
            _premiumUsePending = false;
            _petTransferPending = false;
            _requiresRelogin = false;
            _inventoryActionCooldownUntil = DateTime.MinValue;
        }
    }

    private static void OnTick()
    {
        lock (Sync)
        {
            try
            {
                Tick();
            }
            catch (Exception ex)
            {
                Log.Debug(
                    FunSro.Core.Components.LanguageManager.Text("Legacy.VipRepairMall.bea48f1228", "[ItemMall] Transaction/check error: {0}; ", ex.GetType().Name)
                        + $"purchasePending={_pendingPurchase != null}; usePending={_premiumUsePending}."
                );

                if (_pendingPurchase == null && !_premiumUsePending)
                {
                    _remainingPackages = 0;
                    _inventoryActionCooldownUntil = DateTime.UtcNow.AddSeconds(2.0);
                    _status = FunSro.Core.Components.LanguageManager.Text("Legacy.VipRepairMall.b6abe372c1", "Inventory updating or unreadable. No purchase sent; waiting.");
                }
                else
                {
                    AbortForManualInterference(FunSro.Core.Components.LanguageManager.Text("Legacy.VipRepairMall.df0e686147", "Sent transaction result unknown."));
                }
            }
        }
    }

    private static void Tick()
    {
        var now = DateTime.UtcNow;

        if (Game.Ready
            && HasPremiumBuff()
            && (_premiumUsePending
                || PlayerConfig.Get<bool>(PremiumUnconfirmedKey, false)
                || PlayerConfig.Get<bool>(PremiumPurchaseUnconfirmedKey, false)))
        {
            PlayerConfig.Set<bool>(PremiumPurchaseUnconfirmedKey, false);
            SetPremiumUnconfirmed(false);
            _premiumUsePending = false;
            _status = FunSro.Core.Components.LanguageManager.Text("Legacy.VipRepairMall.51b23443d0", "Premium buff confirmed; no extra x2HH tickets will be bought/used.");
        }

        if (_premiumUsePending)
        {
            if (now - _premiumUseSentAt > TimeSpan.FromSeconds(PremiumUseTimeoutSeconds))
            {
                _premiumUsePending = false;
                Stop(
                    FunSro.Core.Components.LanguageManager.Text("Legacy.VipRepairMall.c061b51c74", "x2HH buff unconfirmed; ticket purchase/use locked; ")
                        + FunSro.Core.Components.LanguageManager.Text("Legacy.VipRepairMall.60386cd8e1", "check ticket and log in again.")
                );
            }

            return;
        }

        if (_pendingPurchase != null)
        {
            if (!_requiresRelogin && now - _purchaseSentAt > TimeSpan.FromSeconds(ResponseTimeoutSeconds))
                AbortForManualInterference(FunSro.Core.Components.LanguageManager.Text("Legacy.VipRepairMall.6af3f3501b", "Transaction not confirmed before timeout."));

            return;
        }

        if (!_armed || !Game.Ready)
            return;

        if (!Kernel.Bot.Running
            || Game.Player.State.LifeState == LifeState.Dead
            || now < _inventoryActionCooldownUntil
            || Game.Player.Inventory.IsSorting
            || Game.Player.Exchanging)
        {
            return;
        }

        var teleportation = Game.Player.Teleportation;

        if ((teleportation != null && teleportation.IsTeleporting)
            || ShoppingManager.Running
            || _petTransferPending
            || PickupManager.RunningAbilityPetPickup
            || PickupManager.RunningPlayerPickup)
        {
            return;
        }

        if (TryUsePremiumTicket(now))
            return;

        var product = SelectNextProduct();

        if (product == null)
            return;

        if (product.Item.IsAmmunition && HasAmmunitionInPetInventory(product))
        {
            _remainingPackages = 0;
        }
        else if (!CanBuy(product))
        {
            Stop(FunSro.Core.Components.LanguageManager.Text("Legacy.VipRepairMall.bad5ea155c", "Item incompatible with character; purchase stopped."));
        }
        else if (CountFreeInventorySlots() < _remainingPackages)
        {
            Stop(FunSro.Core.Components.LanguageManager.Text("Legacy.VipRepairMall.84739037a7", "Insufficient free inventory slots; auto purchase stopped."));
        }
        else
        {
            SendPurchase(product, now);
        }
    }

    /// <summary>
    ///     Uses a premium (x2HH) ticket when the queue contains the premium product and the buff
    ///     is not active yet.
    /// </summary>
    private static bool TryUsePremiumTicket(DateTime now)
    {
        var premiumEntry = _queue.FirstOrDefault(entry => IsPremium(entry.Product));

        if (premiumEntry == null
            || HasPremiumBuff()
            || PlayerConfig.Get<bool>(PremiumUnconfirmedKey, false))
        {
            return false;
        }

        var ticket = Game.Player.Inventory.FirstOrDefault(
            item =>
                item.Slot >= FirstInventorySlot
                && item.Amount > 0
                && string.Equals(
                    item.Record?.CodeName,
                    premiumEntry.Product.ItemCode,
                    StringComparison.OrdinalIgnoreCase
                )
        );

        if (ticket == null || !CanBuy(premiumEntry.Product))
            return false;

        var owner = Kernel.Proxy;
        var player = Game.Player;
        var packet = new Packet(UseItemOpcode);
        ItemUseEvidence.SelectSource(packet, ticket);
        packet.WriteByte(ticket.Slot);

        if (Game.ClientType > GameClientType.Vietnam)
            packet.WriteInt(ticket.Record.Tid);
        else
            packet.WriteUShort(ticket.Record.Tid);

        if (!PacketManager.SendObservedItemUse(packet, owner, owner?.Server, null, player))
            return false;

        SetPremiumUnconfirmed(true);
        _premiumUsePending = true;
        _premiumUseSentAt = now;
        _status = FunSro.Core.Components.LanguageManager.Text("Legacy.VipRepairMall.cfb8237889", "Using x2HH ticket; waiting for premium buff.");
        return true;
    }

    /// <summary>
    ///     Returns the product of the current batch, advancing to the next queued product when the
    ///     previous batch has been received.
    /// </summary>
    private static Product SelectNextProduct()
    {
        if (_remainingPackages != 0)
            return _queue[_currentProductIndex].Product;

        var found = false;

        for (var offset = 0; offset < _queue.Length; offset++)
        {
            var index = (_currentProductIndex + offset) % _queue.Length;
            var candidate = _queue[index].Product;

            if (HasAmmunitionInPetInventory(candidate)
                || (IsPremium(candidate)
                    && (HasPremiumBuff()
                        || PlayerConfig.Get<bool>(PremiumUnconfirmedKey, false)
                        || PlayerConfig.Get<bool>(PremiumPurchaseUnconfirmedKey, false)))
                || !CanBuy(candidate)
                || Count(candidate) != 0)
            {
                continue;
            }

            _currentProductIndex = index;
            _remainingPackages = _queue[index].Packages;
            found = true;

            break;
        }

        return found ? _queue[_currentProductIndex].Product : null;
    }

    private static int CountFreeInventorySlots()
    {
        var capacity = (int)Game.Player.Inventory.Capacity;
        var free = 0;

        for (var slot = FirstInventorySlot; slot < capacity; slot++)
        {
            if (Game.Player.Inventory.GetItemAt((byte)slot) == null)
                free++;
        }

        return free;
    }

    private static void SendPurchase(Product product, DateTime now)
    {
        var packet = new Packet(PurchaseOpcode);
        packet.WriteBytes(PurchasePayload(product));

        if (IsPremium(product))
        {
            PlayerConfig.Set<bool>(PremiumPurchaseUnconfirmedKey, true);
            PlayerConfig.Save();
        }

        _pendingPurchase = product;
        _pendingPickPacket = null;
        _lastPurchaseResponse = null;
        _purchaseSentAt = now;
        _status = FunSro.Core.Components.LanguageManager.Text("Legacy.VipRepairMall.71dfc1b3a3", "Waiting to purchase one package of {0}…", product.Name);
        Log.Notify(FunSro.Core.Components.LanguageManager.Text("Legacy.VipRepairMall.a965f13e09", "Item Mall: requesting one package of {0}.", product.Name));
        PacketManager.SendPacket(packet, PacketDestination.Server);
    }

    /// <summary>
    ///     Product that is queued for automatic buying together with the number of packages of the
    ///     current batch.
    /// </summary>
    private sealed class QueuedProduct
    {
        public QueuedProduct(Product product, int packages)
        {
            Product = product;
            Packages = packages;
        }

        public Product Product { get; }

        public int Packages { get; }
    }

    /// <summary>
    ///     Item Mall product resolved from the game reference data.
    /// </summary>
    public sealed class Product
    {
        /// <summary>
        ///     Gets the item code (e.g. <c>ITEM_MALL_REPAIR_HAMMER</c>).
        /// </summary>
        public string ItemCode { get; internal set; }

        /// <summary>
        ///     Gets the package code (<c>RefShopGoods</c> → <c>PACKAGE_...</c>) that the mall of this
        ///     server sells.
        /// </summary>
        public string PackageCode { get; internal set; }

        /// <summary>
        ///     Gets the reference item of the product, if the data was resolved.
        /// </summary>
        public RefObjItem Item { get; internal set; }

        /// <summary>
        ///     Gets the number of items contained in one purchased package.
        /// </summary>
        public ushort BundleSize { get; internal set; }

        /// <summary>
        ///     Gets the display name of the mall tab that sells the product.
        /// </summary>
        public string TabName { get; internal set; }

        /// <summary>
        ///     Gets the error that prevented the product from being resolved, or <c>null</c>.
        /// </summary>
        public string Error { get; internal set; }

        /// <summary>
        ///     Gets a value indicating whether the product data is complete.
        /// </summary>
        public bool Available => string.IsNullOrEmpty(Error);

        /// <summary>
        ///     Gets a value indicating whether the automatic purchase flow can handle the product.
        ///     Only stackable consumables can be picked up by the rewritten purchase response.
        /// </summary>
        public bool CanAutoBuy => Item != null && Item.TypeID2 == 3;

        /// <summary>
        ///     Gets the display name of the product.
        /// </summary>
        public string Name
        {
            get
            {
                if (ItemCode == "ITEM_MALL_QUIVER")
                    return FunSro.Core.Components.LanguageManager.Text("Mall.Arrows", "Arrows (Chinese bow)");

                if (ItemCode == "ITEM_MALL_BOLT")
                    return FunSro.Core.Components.LanguageManager.Text("Legacy.VipRepairMall.ca16b6be07", "Bolts (European crossbow)");

                var name = Item?.GetRealName(false);

                if (string.IsNullOrWhiteSpace(name) || name.StartsWith("SN_", StringComparison.OrdinalIgnoreCase))
                    return ItemCode;

                return name;
            }
        }

        internal ushort ShopGroupId;
        internal byte ShopIndex;
        internal byte TabIndex;
        internal byte SlotIndex;

        /// <summary>
        ///     Gets the package item id (RefPackageItem) sent with the purchase packet.
        /// </summary>
        internal uint PackageItemId;
    }
}
#endif
