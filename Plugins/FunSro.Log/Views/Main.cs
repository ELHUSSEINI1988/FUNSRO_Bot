using System;
using System.ComponentModel;
using System.IO;
using System.Text.RegularExpressions;
using System.Windows.Forms;
using FunSro.Core;
using FunSro.Core.Components;
using FunSro.Core.Event;
using SDUI.Controls;

namespace FunSro.Log.Views;

[ToolboxItem(false)]
public partial class Main : DoubleBufferedControl
{
    /// <summary>
    ///     Initializes a new instance of the <see cref="Main" /> class.
    /// </summary>
    public Main()
    {
        CheckForIllegalCrossThreadCalls = false;
        InitializeComponent();
        LoadConfig();

        EventManager.SubscribeEvent("OnAddLog", new Action<string, LogLevel>(AppendLog));

        if (!Kernel.Debug)
        {
            checkDebug.Checked = false;
            checkError.Visible = false;
            checkNormal.Visible = false;
            checkWarning.Visible = false;
            checkDebug.Visible = false;
        }
    }

    /// <summary>
    ///     Appends the log.
    /// </summary>
    /// <param name="message">The message.</param>
    public void AppendLog(string message, LogLevel level = LogLevel.Notify)
    {
        if (!checkEnabled.Checked)
            return;

        var logFile = Path.Combine(
            Kernel.UserPath,
            "Logs",
            Game.Player == null ? "Environment" : Game.Player.Name,
            $"{DateTime.Now:dd-MM-yyyy}.txt"
        );

        if (level == LogLevel.Debug && !checkDebug.Checked)
            return;

        if (level == LogLevel.Error && !checkError.Checked)
            return;

        if (level == LogLevel.Notify && !checkNormal.Checked)
            return;

        if (level == LogLevel.Warning && !checkWarning.Checked)
            return;

        if (level == LogLevel.Notify)
            message = TranslateNotify(message);

        // Always persist the log: release builds need log files for support just like debug builds.
        // The level filters above decide which entries are written.
        txtLog.Write($"<{level}> \t{message}", true, true, logFile);
    }

    /// <summary>
    ///     Translates common English notify messages to Vietnamese when the language is <c>vn_VN</c>.
    /// </summary>
    private static string TranslateNotify(string message)
    {
        if (string.IsNullOrWhiteSpace(message))
            return message;

        foreach (var entry in NotifyTranslations)
        {
            var match = Regex.Match(message, entry.Pattern, RegexOptions.CultureInvariant);
            if (!match.Success)
                continue;

            var arguments = new object[match.Groups.Count - 1];
            for (var i = 1; i < match.Groups.Count; i++)
                arguments[i - 1] = match.Groups[i].Value;

            var fallback = Kernel.Language == "vn_VN" ? entry.Fallback : message;
            var template = LanguageManager.GetLangBySpecificKey("FunSro.Log", entry.Key, fallback);
            return template == message ? message : string.Format(template, arguments);
        }

        return message;
    }

    /// <summary>
    ///     Loads the configuration.
    /// </summary>
    private void LoadConfig()
    {
        checkEnabled.Checked = GlobalConfig.Get("FunSro.Log.logEnabled", true);
    }

    /// <summary>
    ///     Handles the CheckedChanged event of the checkEnabled control.
    /// </summary>
    /// <param name="sender">The source of the event.</param>
    /// <param name="e">The <see cref="EventArgs" /> instance containing the event data.</param>
    private void checkEnabled_CheckedChanged(object sender, EventArgs e)
    {
        GlobalConfig.Set("FunSro.Log.logEnabled", checkEnabled.Checked.ToString());
    }

    /// <summary>
    ///     Handles the Click event of the btnReset control.
    /// </summary>
    /// <param name="sender">The source of the event.</param>
    /// <param name="e">The <see cref="EventArgs" /> instance containing the event data.</param>
    private void btnReset_Click(object sender, EventArgs e)
    {
        txtLog.Text = string.Empty;
    }

    /// <summary>
    ///     Notify message translation patterns (regex -> localization key + Vietnamese fallback).
    /// </summary>
    private static readonly (string Pattern, string Key, string Fallback)[] NotifyTranslations =
    {
        ("^Buff \\[(.+)\\] added\\.$", "NotifyBuffAdded", "Đã thêm buff [{0}]."),
        ("^The buff \\[(.+)\\] expired$", "NotifyBuffExpired", "Buff [{0}] đã hết hiệu lực."),
        ("^The buff on (.+) \\[(.+)\\] expired$", "NotifyTargetBuffExpired", "Buff của {0} [{1}] đã hết hiệu lực."),
        ("^\\[#377\\] The buff \\[(.+)\\] expired$", "NotifyTrackedBuffExpired", "[#377] Buff [{0}] đã hết hiệu lực."),
        ("^Casting skill \\(self-buff\\) \\[(.+)\\]$", "NotifyCastingSelfBuff", "Đang dùng kỹ năng tự buff [{0}]."),
        ("^Stopping bot (.+)$", "NotifyStoppingBot", "Đang dừng bot {0}."),
        ("^Stoped bot (.+)$", "NotifyBotStopped", "Đã dừng bot {0}."),
        ("^Connecting to gateway server \\[(.+)\\]\\.\\.\\.$", "NotifyConnectingGateway", "Đang kết nối máy chủ Gateway [{0}]..."),
        ("^Connecting to agentserver \\[(.+)\\]\\.\\.\\.$", "NotifyConnectingAgent", "Đang kết nối máy chủ Agent [{0}]..."),
        ("^Trying to connect to proxy server \\[(.+)\\]\\.\\.\\.$", "NotifyConnectingProxy", "Đang thử kết nối máy chủ proxy [{0}]..."),
        ("^Successfully connected to proxy server\\.\\.\\.$", "NotifyProxyConnected", "Đã kết nối thành công tới máy chủ proxy."),
        ("^A new silkroad client connected\\.$", "NotifyClientConnected", "Một client Silkroad mới đã kết nối."),
        ("^Loaded all game data in (.+)ms!$", "NotifyGameDataLoaded", "Đã tải toàn bộ dữ liệu game trong {0} ms."),
        ("^Loaded profile (.+)$", "NotifyProfileLoaded", "Đã tải hồ sơ {0}."),
        ("^\\[Player\\] settings have been loaded!$", "NotifyPlayerSettingsLoaded", "Đã tải cấu hình nhân vật."),
        ("^\\[Player\\] have been saved!$", "NotifyPlayerSettingsSaved", "Đã lưu cấu hình nhân vật."),
        ("^\\[Global\\] settings have been loaded!$", "NotifyGlobalSettingsLoaded", "Đã tải cấu hình chung."),
        ("^\\[Global\\] have been saved!$", "NotifyGlobalSettingsSaved", "Đã lưu cấu hình chung."),
        ("^Picked up \\[(.+)\\] gold$", "NotifyGoldPicked", "Đã nhặt [{0}] vàng."),
        ("^Picked up item \\[(.+)\\]$", "NotifyItemPicked", "Đã nhặt vật phẩm [{0}]."),
        ("^Bought \\[(.+)\\] x (.+) from \\[(.+)\\]$", "NotifyItemBought", "Đã mua [{0}] x {1} từ [{2}]."),
        ("^Sold item \\[(.+)\\] x (.+)$", "NotifyItemSold", "Đã bán vật phẩm [{0}] x {1}."),
        ("^Repairing item (.+)$", "NotifyRepairItem", "Đang sửa vật phẩm {0}."),
        ("^Repairing all items\\.\\.\\.$", "NotifyRepairAll", "Đang sửa toàn bộ vật phẩm..."),
        ("^Found (.+) item\\(s\\) in storage\\.$", "NotifyStorageItems", "Tìm thấy {0} vật phẩm trong kho."),
        ("^Found (.+) item\\(s\\) in guild storage\\.$", "NotifyGuildStorageItems", "Tìm thấy {0} vật phẩm trong kho bang hội."),
        ("^Congratulations, your level has increased to lv\\.(.+)$", "NotifyLevelUp", "Chúc mừng, nhân vật đã lên cấp {0}."),
        ("^Congratulations, your pet \\[(.+)\\] level has increased to \\[(.+)\\]$", "NotifyPetLevelUp", "Chúc mừng, thú nuôi [{0}] đã lên cấp [{1}]."),
        ("^Congratulations, your fellow pet \\[(.+)\\] level has increased to \\[(.+)\\]$", "NotifyFellowLevelUp", "Chúc mừng, thú nuôi chiến đấu [{0}] đã lên cấp [{1}]."),
        ("^Found server: (.+) \\((.+)\\)$", "NotifyServerFound", "Đã tìm thấy máy chủ: {0} ({1})."),
        ("^Refreshing party buff skills$", "NotifyRefreshPartyBuffs", "Đang làm mới kỹ năng buff nhóm."),
        ("^Use \\[(.+)\\] at training place$", "NotifyUseAtTraining", "Dùng [{0}] tại bãi train."),
        ("^Auto\\. increasing stat STR to (.+)$", "NotifyIncreaseStr", "Tự động tăng STR lên {0}."),
        ("^Auto\\. increasing stat INT to (.+)$", "NotifyIncreaseInt", "Tự động tăng INT lên {0}."),
        ("^Auto\\. train mastery \\[(.+)$", "NotifyTrainMastery", "Tự động nâng mastery [{0}"),
        ("^Started exchanging with the player (.+)$", "NotifyExchangeStarted", "Đã bắt đầu trao đổi với người chơi {0}."),
        ("^Exchange has been canceled\\.$", "NotifyExchangeCanceled", "Trao đổi đã bị hủy."),
        ("^Exchange completed\\.$", "NotifyExchangeCompleted", "Trao đổi đã hoàn tất."),
        ("^The game server cap is (.+)!$", "NotifyServerCap", "Cấp tối đa của máy chủ là {0}."),
        ("^The player has left the game!$", "NotifyPlayerLeft", "Nhân vật đã rời game."),
        ("^\\[Script\\] Waiting\\.\\.\\.$", "NotifyScriptWaiting", "[Script] Đang chờ..."),
        ("^\\[Script\\] Teleporting\\.\\.\\.$", "NotifyScriptTeleporting", "[Script] Đang dịch chuyển..."),
        ("^\\[Script\\] storing items\\.\\.\\.$", "NotifyScriptStoring", "[Script] Đang cất vật phẩm..."),
        ("^\\[Script\\] Repairing items\\.\\.\\.$", "NotifyScriptRepairing", "[Script] Đang sửa vật phẩm..."),
        ("^\\[Script\\] Dismounting vehicle\\.\\.\\.$", "NotifyScriptDismounting", "[Script] Đang xuống phương tiện..."),
        ("^\\[Script\\] Purchasing items\\.\\.\\.$", "NotifyScriptPurchasing", "[Script] Đang mua vật phẩm..."),
        ("^\\[Script\\] Setting training area$", "NotifyTrainingArea", "[Script] Đang thiết lập bãi train."),
        ("^Cannot load file \\[(.+)\\] \\(File does not exist\\)!$", "NotifyFileMissing", "Không thể tải file [{0}] (file không tồn tại)."),
        ("^No item found for (.+)$", "NotifyItemNotFound", "Không tìm thấy vật phẩm có ID {0}."),
        ("^Abandon(?:ed)? quest \\[(.+)\\]$", "NotifyQuestAbandoned", "Đã hủy nhiệm vụ [{0}]."),
        ("^Remove quest \\[(.+)$", "NotifyQuestRemoved", "Đã xóa nhiệm vụ [{0}"),
        ("^Added quest \\[(.+)$", "NotifyQuestAdded", "Đã thêm nhiệm vụ [{0}"),
        ("^\\[Lure\\] bot started!$", "NotifyLureStarted", "[Lure] Bot đã bắt đầu."),
        ("^\\[Lure\\] bot stopped!$", "NotifyLureStopped", "[Lure] Bot đã dừng."),
        ("^\\[Trade\\] Summoning transport \\[(.+)\\]$", "NotifySummonTransport", "[Trade] Đang triệu hồi phương tiện [{0}]."),
        ("^\\[Trade\\] Mounting transport$", "NotifyMountTransport", "[Trade] Đang lên phương tiện."),
        ("^\\[Script\\] Selling goods to (.+)\\.\\.\\.$", "NotifySellingGoods", "[Script] Đang bán hàng hóa cho {0}..."),
        ("^\\[Script\\] Purchasing goods from (.+)\\.\\.\\.$", "NotifyPurchasingGoods", "[Script] Đang mua hàng hóa từ {0}..."),
        ("^\\[CommandManager\\] Executing command (.+)$", "NotifyExecuteCommand", "[Lệnh] Đang thực thi {0}."),
        ("^\\[Server Information\\] Plugin initialized!$", "NotifyServerInfoReady", "[Thông tin máy chủ] Plugin đã khởi tạo."),
        ("^\\[Command Center\\] Plugin initialized!$", "NotifyCommandCenterReady", "[Trung tâm lệnh] Plugin đã khởi tạo."),
        ("^\\[Alchemy\\] Initialized botbase$", "NotifyAlchemyReady", "[Giả kim] Đã khởi tạo botbase."),
        ("^\\[Alchemy\\] Attempting \\+(.+)\\.\\.\\.$", "NotifyAlchemyAttempt", "[Giả kim] Đang thử nâng +{0}..."),
        ("^\\[Alchemy\\] Fusing elixir (.+) to (.+) using powder (.+)$", "NotifyFuseElixirPowder", "[Giả kim] Đang ghép elixir {0} vào {1}, dùng bột {2}."),
        ("^\\[Alchemy\\] Fusing elixir (.+) to (.+)$", "NotifyFuseElixir", "[Giả kim] Đang ghép elixir {0} vào {1}."),
        ("^\\[Alchemy\\] Fusing magic stone (.+) to item (.+)$", "NotifyFuseMagicStone", "[Giả kim] Đang ghép đá ma thuật {0} vào vật phẩm {1}."),
        ("^\\[Alchemy\\] Fusing attribute stone (.+) to item (.+)$", "NotifyFuseAttributeStone", "[Giả kim] Đang ghép đá thuộc tính {0} vào vật phẩm {1}."),
        ("^\\[Alchemy\\] Could not fuse (.+) because the immortality option is not high enough$", "NotifyFuseAstralFailed", "[Giả kim] Không thể ghép {0} vì thuộc tính Bất diệt chưa đủ cao."),
        ("^\\[Alchemy\\] Maximum option level reached!$", "NotifyAlchemyMax", "[Giả kim] Đã đạt cấp thuộc tính tối đa."),
        ("^\\[Alchemy\\] Magic stone fusing finished!$", "NotifyMagicStoneDone", "[Giả kim] Đã ghép đá ma thuật xong."),
        ("^\\[Alchemy\\] Attribute stone fusing finished!$", "NotifyAttributeStoneDone", "[Giả kim] Đã ghép đá thuộc tính xong."),
        ("^\\[Alchemy\\] \\[(.+)\\]: Fusing elixir \\[(.+)\\]$", "NotifyAlchemyItemElixir", "[Giả kim] [{0}]: Đang ghép elixir [{1}]."),
        ("^\\[Alchemy\\] \\[(.+)\\]: Fusing magic stone \\[(.+)\\]$", "NotifyAlchemyItemMagic", "[Giả kim] [{0}]: Đang ghép đá ma thuật [{1}]."),
        ("^\\[Alchemy\\] \\[(.+)\\]: Fusing attribute stone \\[(.+)\\]$", "NotifyAlchemyItemAttribute", "[Giả kim] [{0}]: Đang ghép đá thuộc tính [{1}]."),
        ("^\\[Alchemy\\] \\[(.+)\\]: Fusing \\[(.+)\\]$", "NotifyAlchemyItemFuse", "[Giả kim] [{0}]: Đang ghép [{1}]."),
        ("^\\[Alchemy\\] \\[(.+)\\]: The attribute \\[(.+)\\] changed to \\[(.+)\\]$", "NotifyAlchemyAttributeChanged", "[Giả kim] [{0}]: Thuộc tính [{1}] đã đổi thành [{2}]."),
        ("^\\[Alchemy\\] \\[(.+)\\]: The item's option level is (.+)$", "NotifyAlchemyOptionLevel", "[Giả kim] [{0}]: Cấp cường hóa hiện tại là {1}."),
        ("^\\[Alchemy\\] \\[(.+)\\]: (.+)$", "NotifyAlchemyItemMessage", "[Giả kim] [{0}]: {1}"),
        ("^\\[Job\\] Your transport is stuck!$", "NotifyTransportStuck", "[Nghề nghiệp] Phương tiện đang bị kẹt."),
        ("^\\[Job\\] New job alias assigned: (.+)$", "NotifyJobAlias", "[Nghề nghiệp] Bí danh mới: {0}."),
        ("^\\[Job\\] Difficulty set to level (.+)$", "NotifyJobDifficulty", "[Nghề nghiệp] Độ khó đã đặt ở cấp {0}."),
        ("^\\[Job\\] Joined job guild (.+)\\.$", "NotifyJobJoined", "[Nghề nghiệp] Đã gia nhập nghiệp đoàn {0}."),
        ("^\\[Job\\] Left previous job guild\\.$", "NotifyJobLeft", "[Nghề nghiệp] Đã rời nghiệp đoàn trước đó."),
        ("^The mastery \\[(.+)\\] was withdrawn to \\[lv\\.(.+)\\]$", "NotifyMasteryWithdrawn", "Mastery [{0}] đã được hạ xuống [cấp {1}]."),
        ("^Could not auto-equip ammunition: No correct ammunition type was found in the player's inventory$", "NotifyAmmoMissing", "Không thể tự trang bị đạn: không tìm thấy loại đạn phù hợp trong túi đồ."),
        ("^Could not load the (.+) file, because there is no active Archive\\.$", "NotifyArchiveMissing", "Không thể tải file {0} vì chưa có kho dữ liệu đang hoạt động."),
        ("^\\[Fatal\\]: Could not handshake the client, restarting client process now\\.\\.\\.$", "NotifyHandshakeFailed", "[Nghiêm trọng] Không thể bắt tay với client, đang khởi động lại client..."),
        ("^You bought an item without any reference\\.\\.\\.$", "NotifyUnknownPurchase", "Đã mua một vật phẩm không có dữ liệu tham chiếu."),
    };
}
