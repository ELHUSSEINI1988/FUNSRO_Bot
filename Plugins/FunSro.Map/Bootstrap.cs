using System.Windows.Forms;
using FunSro.Core;
using FunSro.Core.Components;
using FunSro.Core.Event;
using FunSro.Core.Plugins;

namespace FunSro.Map;

public class Bootstrap : IPlugin
{
    private Views.SidebarMiniMap _sidebarMiniMap;
    /// <inheritdoc />
    public string Author => "RSBot Team";

    /// <inheritdoc />
    public string Description => "Provides a map interface for navigation and location tracking.";

    /// <inheritdoc />
    public string Name => "FunSro.Map";

    /// <inheritdoc />
    public string Title => "Map";

    /// <inheritdoc />
    public string Version => "1.0.0";

    /// <inheritdoc />
    public bool Enabled { get; set; }

    /// <inheritdoc />
    public bool DisplayAsTab => true;

    /// <inheritdoc />
    public int Index => 6;

    /// <inheritdoc />
    public bool RequireIngame => true;

    /// <inheritdoc />
    public void Initialize()
    {
        if (_sidebarMiniMap == null)
            _sidebarMiniMap = new Views.SidebarMiniMap();

        EventManager.FireEvent("OnAddSidebarElement", _sidebarMiniMap);
    }

    /// <inheritdoc />
    public Control View => Views.View.Instance;

    /// <inheritdoc />
    public void Translate()
    {
        LanguageManager.Translate(View, Kernel.Language);
    }

    /// <inheritdoc />
    public void OnLoadCharacter()
    {
        Views.View.Instance.InitUniqueObjects();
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
