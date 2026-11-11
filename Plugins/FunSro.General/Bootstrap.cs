using System.Windows.Forms;
using FunSro.Core;
using FunSro.Core.Components;
using FunSro.Core.Plugins;
using FunSro.General.Components;

namespace FunSro.General;

public class Bootstrap : IPlugin
{
    /// <inheritdoc />
    public string Author => "RSBot Team";

    /// <inheritdoc />
    public string Description => "General plugin for FunSro, providing various utilities and features.";

    /// <inheritdoc />
    public string Name => "FunSro.General";

    /// <inheritdoc />
    public string Title => "General";

    /// <inheritdoc />
    public string Version => "1.0.0";

    /// <inheritdoc />
    public bool Enabled { get; set; }

    /// <inheritdoc />
    public bool DisplayAsTab => true;

    /// <inheritdoc />
    public int Index => 0;

    /// <inheritdoc />
    public bool RequireIngame => false;

    /// <inheritdoc />
    public void Initialize()
    {
        Accounts.Load();

        // [SERVER-STATUS] Monitor đọc server-list từ ĐÚNG gateway mà client đang chọn
        // (DivisionInfo...GatewayServers[DivisionIndex/GatewayIndex], giống Game.Start),
        // không còn hardcode IP SRO VOZ. Server-list thật cũng được cập nhật từ packet
        // 0xA101 trong GatewayServerListResponse -> Serverlist.Update -> AutoLogin.Handle.
        // Xem docs/COMMERCIAL_NOTES.md.
        ServerStatusMonitor.Start();
    }

    /// <inheritdoc />
    public Control View => Views.View.Instance;

    /// <inheritdoc />
    public void Translate()
    {
        LanguageManager.Translate(View, Kernel.Language);
        Views.View.Instance.RefreshLocalization();
        LanguageManager.Translate(Views.View.PendingWindow, Kernel.Language);
        LanguageManager.Translate(Views.View.AccountsWindow, Kernel.Language);
    }

    /// <inheritdoc />
    public void OnLoadCharacter()
    {
        // do nothing
    }

    /// <inheritdoc />
    public void Enable()
    {
        if (View != null)
            View.Enabled = true;
    }

    /// <inheritdoc />
    public void Disable()
    {
        if (View != null)
            View.Enabled = false;
    }
}
