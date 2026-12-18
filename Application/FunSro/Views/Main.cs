using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Linq;
using System.Net;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Win32;
using FunSro.Core;
using FunSro.Core.Client;
using FunSro.Core.Components;
using FunSro.Core.Event;
using FunSro.Core.Plugins;
using FunSro.General.Components;
using FunSro.Update;
using FunSro.Views.Dialog;
using SDUI;
using SDUI.Controls;
using SDUI.Helpers;

namespace FunSro.Views;

public partial class Main : UIWindow
{
    public static readonly Color LightThemeColor = Color.FromArgb(255, 255, 255);
    public static readonly Color DarkThemeColor = Color.FromArgb(10, 28, 49);

    #region Members

    /// <summary>
    ///     Bot player name [_cached]
    /// </summary>
    private string _playerName;
    private readonly Dictionary<string, UIWindow> _pluginWindows = new(8);
    private readonly List<Control> _sidebarElements = new(4);
    private bool _layingOutSidebar;
    private bool _isWindowLoaded;
    private ToolStripStatusLabel _lblServerStatus;
    private ToolStripComboBox _comboConfiguration;
    private bool _syncingConfiguration;
    private bool _trainingButtonShowsStop;
    private long _trainingButtonStartAfter;
    private (Bot Bot, bool Stop, System.Threading.CancellationTokenSource Run, long Revision)? _trainingButtonIntent;

    #endregion Members

    #region Commercial feature switches

    /// <summary>
    ///     Bật/tắt popup kêu gọi donate hiển thị sau khi khởi động.
    ///     UI: <c>Views/Dialog/DonationReminderDialog.cs</c> (+ <c>.Designer.cs</c>, <c>.resx</c>);
    ///     luồng hiển thị: <see cref="CheckAndShowDonationReminder" />, được gọi từ <see cref="Main_Shown" />.
    ///     Bản thương mại chỉ cần đổi cờ này thành <c>true</c> rồi thay nội dung/đường dẫn ủng hộ
    ///     bên trong dialog. Xem <c>docs/COMMERCIAL_NOTES.md</c>.
    /// </summary>
    private static readonly bool EnableDonationReminder = false;

    /// <summary>
    ///     Bật/tắt dòng trạng thái server (tên server + số người trực tuyến) trên thanh status.
    ///     Dữ liệu do plugin General (ServerStatusMonitor) đẩy qua event "OnServerStatusUpdated";
    ///     tắt cờ này chỉ ẩn phần hiển thị, monitor vẫn chạy để phục vụ auto login.
    /// </summary>
    private static readonly bool ShowServerStatus = false;

    #endregion Commercial feature switches

    #region Constructor

    /// <summary>
    ///     Initializes a new instance of the <see cref="Main" /> class.
    /// </summary>
    public Main()
    {
        InitializeComponent();
        btnStartStop.MouseDown += (_, e) => { if (e.Button == MouseButtons.Left) CaptureTrainingButtonIntent(); };
        btnStartStop.KeyDown += (_, e) => { if (e.KeyCode is Keys.Space or Keys.Enter) CaptureTrainingButtonIntent(); };
        btnStartStop.MouseUp += (_, e) => { if (e.Button == MouseButtons.Left) ClearTrainingButtonIntentAfterClick(); };
        btnStartStop.KeyUp += (_, e) => { if (e.KeyCode is Keys.Space or Keys.Enter) ClearTrainingButtonIntentAfterClick(); };
        ProductStyle.Apply(this);
        entity1.MinimumSize = new Size(0, LogicalToDeviceUnits(104));
        entity1.Height = LogicalToDeviceUnits(104);
        cosController.AutoSize = false;
        cosController.Height = LogicalToDeviceUnits(170);
        InitializeStatusBarExtensions();
        InitializeSidebarLayout();
        CheckForIllegalCrossThreadCalls = false;
        SystemEvents.UserPreferenceChanged += SystemEvents_UserPreferenceChanged;
        RegisterEvents();

        Text = "FunSRO Bot";
        notifyIcon.Text = "FunSRO Bot";
        RefreshTrayIdentity();
        notifyIcon.Icon = Icon;
        Shown += Main_Shown;
    }

    /// <summary>
    ///     Adds the server status indicator and the character configuration selector to the status bar.
    ///     They are created in code so the auto-generated designer file stays untouched.
    /// </summary>
    private void InitializeStatusBarExtensions()
    {
        _lblServerStatus = new ToolStripStatusLabel
        {
            Name = "lblServerStatus",
            Text = "Server: --",
            ForeColor = Color.Gray,
            ToolTipText = string.Empty,
            Visible = ShowServerStatus,
        };

        _comboConfiguration = new ToolStripComboBox
        {
            Name = "comboConfiguration",
            DropDownStyle = ComboBoxStyle.DropDownList,
            AutoSize = false,
            Width = 140,
            ToolTipText = "Character configuration",
        };
        _comboConfiguration.SelectedIndexChanged += (_, _) =>
        {
            if (_syncingConfiguration)
                return;

            if (_comboConfiguration.SelectedItem is string configuration)
                OnRequestCharacterConfigurationSwitch(configuration);
        };
        _comboConfiguration.ComboBox.FormattingEnabled = true;
        _comboConfiguration.ComboBox.Format += (_, e) =>
        {
            if (e.ListItem is string value && value == PlayerConfig.DefaultConfiguration)
                e.Value = LanguageManager.GetLangBySpecificKey("FunSro", "DefaultConfiguration", "Default");
        };

        stripStatus.Items.Insert(0, _lblServerStatus);
        stripStatus.Items.Add(_comboConfiguration);

        RefreshConfigurationSelector();
    }

    /// <summary>
    ///     Reloads the list of available character configurations.
    /// </summary>
    private void RefreshConfigurationSelector()
    {
        _syncingConfiguration = true;

        try
        {
            _comboConfiguration.Items.Clear();
            _comboConfiguration.Items.AddRange(PlayerConfig.GetConfigurations());
            _comboConfiguration.SelectedItem = PlayerConfig.SelectedConfiguration;
        }
        finally
        {
            _syncingConfiguration = false;
        }
    }

    /// <summary>
    ///     Handles the server status updates published by the General plugin.
    /// </summary>
    private void OnServerStatusUpdated(
        string serverName,
        ushort currentCapacity,
        ushort maxCapacity,
        bool online,
        string state,
        DateTime updatedAt
    )
    {
        if (!ShowServerStatus)
            return;

        if (InvokeRequired)
        {
            BeginInvoke(
                new Action<string, ushort, ushort, bool, string, DateTime>(OnServerStatusUpdated),
                serverName,
                currentCapacity,
                maxCapacity,
                online,
                state,
                updatedAt
            );
            return;
        }

        if (state == "Offline")
        {
            _lblServerStatus.Text = FunSro.Core.Components.LanguageManager.Text("Legacy.Main.06f0465caf", "{0}: ● Offline", serverName);
            _lblServerStatus.ForeColor = Color.LightCoral;
        }
        else if (!online)
        {
            _lblServerStatus.Text = FunSro.Core.Components.LanguageManager.Text("Legacy.Main.3a5a257367", "{0}: ● Maintenance", serverName);
            _lblServerStatus.ForeColor = Color.Khaki;
        }
        else
        {
            _lblServerStatus.Text = FunSro.Core.Components.LanguageManager.Text("Legacy.Main.750520e5c0", "{0}: ● Online / {1:N0}/{2:N0}", serverName, currentCapacity, maxCapacity);
            _lblServerStatus.ForeColor = Color.PaleGreen;
        }

        _lblServerStatus.ToolTipText = FunSro.Core.Components.LanguageManager.Text("Legacy.Main.130d39ca02", "Updated at {0:HH:mm:ss}", updatedAt);
    }

    /// <summary>
    ///     Switches the active character configuration. Triggered by the fatigue handler or the status bar selector.
    /// </summary>
    private void OnRequestCharacterConfigurationSwitch(string configuration)
    {
        if (InvokeRequired)
        {
            BeginInvoke(new Action<string>(OnRequestCharacterConfigurationSwitch), configuration);
            return;
        }

        if (Game.Player == null || string.IsNullOrWhiteSpace(configuration))
        {
            Log.Warn(FunSro.Core.Components.LanguageManager.Text("Legacy.Main.4ce74d912a", "[Configuration] Character not ready; cannot switch."));
            RefreshConfigurationSelector();
            return;
        }

        var wasRunning = Kernel.Bot != null && Kernel.Bot.Running;
        if (wasRunning)
            Kernel.Bot.Stop();

        if (!PlayerConfig.SelectConfiguration(configuration))
        {
            Log.Warn(FunSro.Core.Components.LanguageManager.Text("Legacy.Main.ee17740af8", "[Configuration] Cannot load [{0}]; Training remains stopped.", configuration));
            RefreshConfigurationSelector();
            return;
        }

        EventManager.FireEvent("OnLoadCharacter");
        PlayerConfig.Save();
        RefreshConfigurationSelector();

        var botName = PlayerConfig.Get("FunSro.BotName", "FunSro.Default");
        if (!string.Equals(Kernel.Bot?.Botbase?.Name, botName, StringComparison.Ordinal))
        {
            Log.Warn(FunSro.Core.Components.LanguageManager.Text("Legacy.Main.8369fd95b1", "[Configuration] Cannot activate [{0}]; Training remains stopped.", configuration));
            return;
        }

        if (!wasRunning || !Game.Ready || Game.Player == null)
            return;

        var bot = Kernel.Bot;
        var owner = Kernel.Proxy?.Server;
        var revision = bot.StopRevision;
        BeginInvoke(
            new Action(() =>
            {
                if (Game.Ready && Game.Player != null && Kernel.Bot != null && !Kernel.Bot.Running)
                {
                    bot.StartIfUnchanged(owner, revision);
                    if (Kernel.Bot.Running)
                        Log.Notify(FunSro.Core.Components.LanguageManager.Text("Legacy.Main.0665201bc6", "[Configuration] Switched to [{0}] and resumed.", configuration));
                    else
                        Log.Warn(FunSro.Core.Components.LanguageManager.Text("Legacy.Main.749bf695fa", "[Configuration] Loaded [{0}] but Training could not restart.", configuration));
                }
            })
        );
    }

    #endregion Constructor

    #region Methods

    private void donateButton_Click(object sender, EventArgs e)
    {
        Process.Start(new ProcessStartInfo { FileName = "https://buymeacoffee.com/sdclowen", UseShellExecute = true });
        Process.Start(
            new ProcessStartInfo { FileName = "https://github.com/sponsors/SDClowen", UseShellExecute = true }
        );
        Process.Start(new ProcessStartInfo { FileName = "https://www.patreon.com/sdclowen", UseShellExecute = true });
    }

    /// <summary>
    ///     Called when user preference changing
    /// </summary>
    /// <param name="sender">The sender</param>
    /// <param name="e">The event args</param>
    private void SystemEvents_UserPreferenceChanged(object sender, UserPreferenceChangedEventArgs e)
    {
        if (BackColor.IsDark() == WindowsHelper.IsDark())
            return;

        var detectDarkLight = GlobalConfig.Get("FunSro.Theme.Auto", true);
        if (!detectDarkLight)
            return;

        if (WindowsHelper.IsDark())
            SetThemeColor(DarkThemeColor);
        else
            SetThemeColor(LightThemeColor);
    }

    /// <summary>
    ///     Set theme color
    /// </summary>
    /// <param name="color">The color</param>
    private void SetThemeColor(Color color)
    {
        GlobalConfig.Set("SDUI.Color", color.ToArgb());
        ColorScheme.BackColor = color;
        RefreshTheme();
    }

    /// <summary>
    ///     Refreshes the theme.
    /// </summary>
    public void RefreshTheme(bool save = true)
    {
        ApplyThemeAnimated();
        stripStatus.BackColor = ColorScheme.BackColor.IsDark() ? ColorScheme.BorderColor : Color.FromArgb(33, 150, 243);
        stripStatus.ForeColor = ColorScheme.ForeColor;

        if (save)
            GlobalConfig.Save();
    }

    /// <summary>
    ///     Registers the events.
    /// </summary>
    private void RegisterEvents()
    {
        EventManager.SubscribeEvent("OnChangeStatusText", new Action<string>(OnChangeStatusText));
        EventManager.SubscribeEvent("OnShowBotWindow", OnShowBotWindow);
        EventManager.SubscribeEvent("OnLoadPlugins", OnLoadPlugins);
        EventManager.SubscribeEvent("OnLoadDivisionInfo", new Action<DivisionInfo>(OnLoadDivisionInfo));
        EventManager.SubscribeEvent("OnLoadBotbases", OnLoadBotbases);
        EventManager.SubscribeEvent("OnLoadCharacter", OnLoadCharacter);
        EventManager.SubscribeEvent("OnStartBot", OnStartBot);
        EventManager.SubscribeEvent("OnStopBot", OnStopBot);
        EventManager.SubscribeEvent("OnPatrolRecoveryChanged", RefreshBotControls);
        EventManager.SubscribeEvent("OnAgentServerDisconnected", OnAgentServerDisconnected);
        EventManager.SubscribeEvent("OnStuckActionRecoveryExhausted", OnStuckActionRecoveryExhausted);
        EventManager.SubscribeEvent("OnShowScriptRecorder", new Action<int, bool>(OnShowScriptRecorder));
        EventManager.SubscribeEvent("OnAddSidebarElement", new Action<Control>(OnAddSidebarElement));
        EventManager.SubscribeEvent("OnPluginEnabled", new Action<IPlugin>(OnPluginStateChanged));
        EventManager.SubscribeEvent("OnPluginDisabled", new Action<IPlugin>(OnPluginStateChanged));
        EventManager.SubscribeEvent("OnPluginLoaded", new Action<IPlugin>(OnPluginLoaded));
        EventManager.SubscribeEvent("OnPluginUnloaded", new Action<IPlugin>(OnPluginUnloaded));
        EventManager.SubscribeEvent("OnPluginListChanged", OnPluginListChanged);
        EventManager.SubscribeEvent(
            "OnServerStatusUpdated",
            new Action<string, ushort, ushort, bool, string, DateTime>(OnServerStatusUpdated)
        );
        EventManager.SubscribeEvent(
            "OnRequestCharacterConfigurationSwitch",
            new Action<string>(OnRequestCharacterConfigurationSwitch)
        );
    }

    /// <summary>
    ///     Prepares the plugin sidebar for several elements: the minimap is pinned on top and
    ///     the remaining elements (for example the quest log) are stacked below it.
    /// </summary>
    private void InitializeSidebarLayout()
    {
        // Designer left this anchored at y132, overlapping taller pet/target controls.
        pSidebarCustom.Dock = DockStyle.Fill;
        pSidebarCustom.BringToFront();
        pSidebarCustom.AutoScroll = true;
        pSidebarCustom.ClientSizeChanged += (_, _) => LayoutSidebarElements();
        pSidebarCustom.VisibleChanged += (_, _) => LayoutSidebarElements();
    }

    private void OnAddSidebarElement(Control obj)
    {
        if (obj == null)
            return;

        _sidebarElements.Add(obj);
        pSidebarCustom.Controls.Add(obj);
        obj.VisibleChanged += (_, _) => LayoutSidebarElements();

        LayoutSidebarElements();
    }

    /// <summary>
    ///     Stacks the plugin sidebar elements vertically. The pinned minimap is square and uses
    ///     the full width of the sidebar; other elements (quest log) are placed below it.
    /// </summary>
    private void LayoutSidebarElements()
    {
        if (_layingOutSidebar || pSidebarCustom == null)
            return;

        _layingOutSidebar = true;

        try
        {
            var width = Math.Max(0, pSidebarCustom.ClientSize.Width - 8);
            var visible = _sidebarElements
                .Where(control => control != null && !control.IsDisposed && control.Visible)
                .OrderBy(control => IsSidebarPinned(control) ? 0 : 1)
                .ToList();

            var otherHeight = visible
                .Where(control => !IsSidebarPinned(control))
                .Sum(control => control.Height + 6);
            var availableHeight =
                pSidebarCustom.ClientSize.Height - pSidebarCustom.Padding.Top - pSidebarCustom.Padding.Bottom;

            var top = pSidebarCustom.Padding.Top;

            // When no quest log is visible, center the square minimap vertically in the panel.
            if (otherHeight == 0 && availableHeight > width)
                top += (availableHeight - width) / 2;

            foreach (var control in visible)
            {
                control.Left = 4;
                control.Width = width;

                // The sidebar minimap must stay square: width == height.
                if (IsSidebarPinned(control))
                    control.Height = width;

                control.Top = top;
                top += control.Height + 6;
            }

            pSidebarCustom.AutoScrollMinSize = new Size(0, Math.Max(0, top));
        }
        finally
        {
            _layingOutSidebar = false;
        }
    }

    private static bool IsSidebarPinned(Control control)
    {
        return string.Equals(control.Tag as string, "SidebarPinned", StringComparison.Ordinal)
            || string.Equals(control.GetType().Name, "SidebarMiniMap", StringComparison.Ordinal);
    }

    private void OnShowScriptRecorder(int ownerId, bool startRecording)
    {
        var recorder = new ScriptRecorder(ownerId, startRecording);
        recorder.FormClosed += (s, _) => ((Form)s).Dispose();
        recorder.Show();
    }

    /// <summary>
    ///     Forces to show the bot window
    /// </summary>
    private void OnShowBotWindow()
    {
        if (WindowState == FormWindowState.Minimized)
            WindowState = FormWindowState.Normal;

        TopMost = true;

        BringToFront();
        Activate();

        TopMost = false;
    }

    /// <summary>
    ///     Selects the botbase.
    /// </summary>
    /// <param name="index">The index.</param>
    private async Task SelectBotbase(string name)
    {
        if (Kernel.Bot.Running)
            return;

        var oldBotbaseName = Kernel.Bot?.Botbase?.Title;
        var previousSelectedIndex = windowPageControl.SelectedIndex;

        var newBotbase = ExtensionManager.Bots.FirstOrDefault(bot => bot.Name == name);
        if (newBotbase == null)
        {
            Log.Error($"Botbase [{name}] could not be found!");

            return;
        }

        newBotbase.Translate();

        var control = newBotbase.View;
        control.Name = newBotbase.Name;
        control.Text = LanguageManager.GetLangBySpecificKey(newBotbase.Name, "TabText", newBotbase.Title);
        control.Enabled = Game.Ready;
        windowPageControl.Controls.Add(control);

        var botbaseIndex = 1;

        windowPageControl.SetPageIndex(control, botbaseIndex);

        if (_isWindowLoaded)
        {
            if (!string.IsNullOrWhiteSpace(oldBotbaseName) && previousSelectedIndex == botbaseIndex)
            {
                // If a botbase was previously selected and the new one replaces it at the same index,
                // move to the next tab if available.
                if (botbaseIndex + 1 < windowPageControl.Controls.Count)
                {
                    windowPageControl.SelectedIndex = botbaseIndex + 1;
                    await Task.Delay(100);
                    windowPageControl.SelectedIndex = botbaseIndex;
                }
            }
            else
            {
                windowPageControl.SelectedIndex = botbaseIndex;
            }
        }

        Kernel.Bot?.SetBotbase(newBotbase);
        GlobalConfig.Set("FunSro.BotName", newBotbase.Name);

        if (Game.Player != null)
            EventManager.FireEvent("OnLoadCharacter");

        foreach (ToolStripMenuItem item in botsToolStripMenuItem.DropDown.Items)
            item.Checked = newBotbase.Name == item.Name;

        if (!string.IsNullOrWhiteSpace(oldBotbaseName) && windowPageControl.Controls.ContainsKey(oldBotbaseName))
            windowPageControl.Controls.RemoveByKey(oldBotbaseName);
    }

    /// <summary>
    ///     Loads the extensions.
    /// </summary>
    private void LoadExtensions()
    {
        foreach (var plugin in ExtensionManager.Plugins)
            plugin.Initialize();

        var preferred = new[] { "FunSro.General", "FunSro.Skills", "FunSro.Statistics", "FunSro.Protection", "FunSro.Map", "FunSro.Inventory", "FunSro.Items", "FunSro.Party", "FunSro.Chat", "FunSro.Log" };
        var extensions = ExtensionManager.Plugins.OrderBy(p => Array.IndexOf(preferred, p.Name) < 0 ? int.MaxValue : Array.IndexOf(preferred, p.Name)).ToArray();

        foreach (var extension in extensions.Where(extension => extension.DisplayAsTab))
        {
            extension.Translate();

            var control = extension.View;
            control.Name = extension.Name;
            control.Text = LanguageManager.GetLangBySpecificKey(
                extension.Name,
                "DisplayName",
                extension.Title
            );
            control.Visible = extension.Enabled;
            control.Enabled = extension.Enabled && !extension.RequireIngame;
            control.Dock = DockStyle.Fill;

            windowPageControl.Controls.Add(control);
        }

        foreach (var extension in extensions.Where(extension => !extension.DisplayAsTab))
        {
            var menuItemText = LanguageManager.GetLangBySpecificKey(
                extension.Name,
                "DisplayName",
                extension.Title
            );
            var menuItem = new ToolStripMenuItem(menuItemText)
            {
                Enabled = extension.Enabled && !extension.RequireIngame,
                Visible = extension.Enabled,
            };
            menuItem.Click += PluginMenuItem_Click;
            menuItem.Tag = extension;

            menuPlugins.DropDownItems.Add(menuItem);
        }
    }

    /// <summary>
    ///     Configures the sidebar.
    /// </summary>
    private void ConfigureSidebar()
    {
        pSidebar.Visible = menuSidebar.Checked;
    }

    /// <summary>
    ///     Populates the server combobox.
    /// </summary>
    /// <param name="info">The information.</param>
    private void PopulateServerCombobox(DivisionInfo info)
    {
        comboServer.Items.Clear();
        foreach (var item in info.Divisions[comboDivision.SelectedIndex].GatewayServers)
            comboServer.Items.Add(item);

        var gatewayIndex = GlobalConfig.Get<int>("FunSro.GatewayIndex");

        if (comboServer.Items.Count > 0)
            comboServer.SelectedIndex = comboServer.Items.Count - 1 >= gatewayIndex ? gatewayIndex : 0;

        GlobalConfig.Set("FunSro.GatewayIndex", comboServer.SelectedIndex.ToString());
    }

    private async void Main_Shown(object sender, EventArgs e)
    {
        LanguageManager.TranslateMenu(menuStrip, "FunSro");
        RefreshTrayIdentity();
        if (!Game.Ready) OnChangeStatusText("Not in game");
        if (Kernel.Bot?.Running == true) OnStartBot(); else OnStopBot();
        _isWindowLoaded = true;

        // Popup donate đã bị tắt cho bản này. Vị trí xử lý: CheckAndShowDonationReminder()
        // + Views/Dialog/DonationReminderDialog.cs. Đổi EnableDonationReminder = true để bật lại
        // cho bản thương mại; xem docs/COMMERCIAL_NOTES.md.
        if (EnableDonationReminder)
            CheckAndShowDonationReminder();

        // Runs in the background: an unreachable update server must not delay the start.
        await UpdateCoordinator.CheckOnStartupAsync(this);
    }

    /// <summary>
    ///     Checks and shows donation reminder if needed (once per day).
    ///     Toàn bộ logic popup donate nằm ở đây; bị tắt qua <see cref="EnableDonationReminder" />.
    /// </summary>
    private void CheckAndShowDonationReminder()
    {
        if (!EnableDonationReminder)
            return;

        if (GlobalConfig.Get("FunSro.DonationReminderDisabled", false))
            return;

        var lastShownDateStr = GlobalConfig.Get("FunSro.LastDonationReminderDate", string.Empty);
        var today = DateTime.Now.ToString("yyyy-MM-dd");

        if (lastShownDateStr == today)
            return;

        var appUsageCount = GlobalConfig.Get("FunSro.AppUsageCount", 0);
        GlobalConfig.Set("FunSro.AppUsageCount", appUsageCount + 1);
        GlobalConfig.Save();

        if (appUsageCount < 3)
            return;

        Task.Delay(2000).ContinueWith(_ =>
        {
            if (InvokeRequired)
            {
                Invoke(new Action(() =>
                {
                    using var donationDialog = new DonationReminderDialog();
                    donationDialog.ShowDialog(this);
                }));
            }
            else
            {
                using var donationDialog = new DonationReminderDialog();
                donationDialog.ShowDialog(this);
            }
        });
    }

    #endregion Methods

    #region Form events

    /// <summary>
    ///     Handles the Click event of the MenuItem control.
    /// </summary>
    /// <param name="sender">The source of the event.</param>
    /// <param name="e">The <see cref="EventArgs" /> instance containing the event data.</param>
    /// <exception cref="System.NotImplementedException"></exception>
    private void PluginMenuItem_Click(object sender, EventArgs e)
    {
        var menuItem = (ToolStripMenuItem)sender;
        var plugin = (IPlugin)menuItem.Tag;
        var content = plugin.View;

        if (content == null)
        {
            Log.Debug($"Plugin [{plugin.Name}] does not have a view defined!");
            return;
        }

        if (!_pluginWindows.TryGetValue(plugin.Name, out var pluginWindow) || pluginWindow.IsDisposed)
        {
            pluginWindow = new UIWindow
            {
                Text = plugin.Title,
                Name = plugin.Name,
                AutoSize = true,
                MaximizeBox = false,
                FormBorderStyle = FormBorderStyle.FixedDialog,
                Icon = Icon,
                StartPosition = FormStartPosition.CenterParent,
                ShowTitle = true,
                Dock = DockStyle.Fill,
            };

            content.Dock = DockStyle.Fill;

            plugin.Translate();

            pluginWindow.Size = new Size(content.Size.Width + 16, content.Size.Height + 32);
            pluginWindow.Controls.Add(content);

            _pluginWindows[plugin.Name] = pluginWindow;
        }

        if (!pluginWindow.Visible)
            pluginWindow.Show();
    }

    /// <summary>
    ///     Handles the Click event of the menuScriptRecorder control.
    /// </summary>
    /// <param name="sender">The source of the event.</param>
    /// <param name="e">The <see cref="EventArgs" /> instance containing the event data.</param>
    private void menuScriptRecorder_Click(object sender, EventArgs e)
    {
        var scriptRecorder = new ScriptRecorder();
        scriptRecorder.FormClosed += (s, _) => ((Form)s).Dispose();
        scriptRecorder.Show();
    }

    private void btnSave_Click(object sender, EventArgs e)
    {
        GlobalConfig.Save();
        PlayerConfig.Save();
    }

    /// <summary>
    ///     Handles the Click event of the menuSidebar control.
    /// </summary>
    /// <param name="sender">The source of the event.</param>
    /// <param name="e">The <see cref="EventArgs" /> instance containing the event data.</param>
    private void menuSidebar_Click(object sender, EventArgs e)
    {
        menuSidebar.Checked = !menuSidebar.Checked;
        GlobalConfig.Set("FunSro.ShowSidebar", menuSidebar.Checked.ToString());

        ConfigureSidebar();
    }

    /// <summary>
    ///     Handles the SelectedIndexChanged event of the comboDivision control.
    /// </summary>
    /// <param name="sender">The source of the event.</param>
    /// <param name="e">The <see cref="EventArgs" /> instance containing the event data.</param>
    private void comboDivision_SelectedIndexChanged(object sender, EventArgs e)
    {
        GlobalConfig.Set("FunSro.DivisionIndex", comboDivision.SelectedIndex.ToString());

        if (Game.ReferenceManager.DivisionInfo != null)
            PopulateServerCombobox(Game.ReferenceManager.DivisionInfo);
    }

    /// <summary>
    ///     Handles the SelectedIndexChanged event of the comboServer control.
    /// </summary>
    /// <param name="sender">The source of the event.</param>
    /// <param name="e">The <see cref="EventArgs" /> instance containing the event data.</param>
    private void comboServer_SelectedIndexChanged(object sender, EventArgs e)
    {
        GlobalConfig.Set("FunSro.GatewayIndex", comboServer.SelectedIndex.ToString());
    }

    /// <summary>
    ///     Handles the Load event of the Main window.
    /// </summary>
    /// <param name="sender">The source of the event.</param>
    /// <param name="e">The <see cref="EventArgs" /> instance containing the event data.</param>
    private void Main_Load(object sender, EventArgs e)
    {
        menuSidebar.Checked = GlobalConfig.Get("FunSro.ShowSidebar", true);

        foreach (var item in LanguageManager.GetLanguages())
        {
            var dropdown = new ToolStripMenuItem(item.Value);
            dropdown.Click += LanguageDropdown_Click;
            dropdown.Tag = item.Key;
            languageToolStripMenuItem.DropDownItems.Add(dropdown);

            if (Kernel.Language == dropdown.Text)
                dropdown.Checked = true;
        }

        ConfigureSidebar();
        BackColor = ColorScheme.BackColor;
        ApplyTheme();

        menuCurrentProfile.Text = string.Format(LanguageManager.GetLangBySpecificKey("FunSro", "ProfileCaption", "Profile: {0}"), ProfileManager.SelectedProfile);

        AddUpdateMenuItem();
        if (Kernel.OfflineMode)
            Text = "FunSRO Bot - OFFLINE - " + ProfileManager.SelectedProfile;

        EventManager.FireEvent("OnInitialized");
    }

    /// <summary>
    ///     Adds the "Check for updates" entry to the Tools menu. The item is created in code so the
    ///     designer files stay untouched.
    /// </summary>
    private void AddUpdateMenuItem()
    {
        if (toolsToolStripMenuItem.DropDownItems.ContainsKey("menuCheckUpdates"))
            return;

        var checkUpdates = new ToolStripMenuItem("Check for updates") { Name = "menuCheckUpdates" };
        checkUpdates.Click += async (_, _) => await UpdateCoordinator.CheckNowAsync(this);

        toolsToolStripMenuItem.DropDownItems.Add(checkUpdates);
    }

    /// <summary>
    ///     Handles the Click event of the MenuItem control.
    /// </summary>
    /// <param name="sender">The source of the event.</param>
    /// <param name="e">The <see cref="EventArgs" /> instance containing the event data.</param>
    /// <exception cref="System.NotImplementedException"></exception>
    private void LanguageDropdown_Click(object sender, EventArgs e)
    {
        var dropdown = sender as ToolStripMenuItem;
        if (dropdown.Checked)
            return;

        Kernel.Language = dropdown.Tag.ToString();

        foreach (ToolStripMenuItem item in languageToolStripMenuItem.DropDownItems)
            item.Checked = false;

        foreach (var plugin in ExtensionManager.Plugins)
        {
            plugin.Translate();

            var tabpage = windowPageControl.Controls[plugin.Name];
            if (tabpage == null)
                continue;

            tabpage.Text = LanguageManager.GetLangBySpecificKey(plugin.Name, "DisplayName", tabpage.Text);
        }

        foreach (var botbase in ExtensionManager.Bots)
        {
            botbase.Translate();

            if (!windowPageControl.Controls.ContainsKey(botbase.Name))
                continue;

            var tabpage = windowPageControl.Controls[botbase.Name];
            tabpage.Text = LanguageManager.GetLangBySpecificKey(botbase.Name, "DisplayName", tabpage.Text);
        }

        LanguageManager.Translate(this, Kernel.Language);

        dropdown.Checked = true;
        LanguageManager.TranslateMenu(menuStrip, "FunSro");
        RefreshTrayIdentity();
        if (Kernel.Bot.Running) OnStartBot(); else OnStopBot();
        RefreshConfigurationSelector();
        menuCurrentProfile.Text = string.Format(LanguageManager.GetLangBySpecificKey("FunSro", "ProfileCaption", "Profile: {0}"), ProfileManager.SelectedProfile);
        if (!Game.Ready)
        {
            topCharacter.Controls.Find("lblPlayerName", true).FirstOrDefault()!.Text = LanguageManager.GetLangOrDefault("LabelPlayerName", "Not in game");
            lblIngameStatus.Text = LanguageManager.GetLangOrDefault("LabelPlayerName", "Not in game");
        }
        if (Game.SelectedEntity == null)
            entity1.Controls.Find("lblEntityName", true).FirstOrDefault()!.Text = LanguageManager.GetLangOrDefault("LabelEntityName", "No entity selected");

        GlobalConfig.Set("FunSro.Language", Kernel.Language);
        GlobalConfig.Save();
    }

    /// <summary>
    ///     Executes the command shown when activation began.
    /// </summary>
    private void btnStartStop_Click(object sender, EventArgs e)
    {
        CaptureTrainingButtonIntent();
        var activation = _trainingButtonIntent;
        _trainingButtonIntent = null;
        if (activation is not { } intent || !ReferenceEquals(intent.Bot, Kernel.Bot))
            return;
        if (intent.Stop)
        {
            intent.Bot.ApplyTrainingButton(true, intent.Run, intent.Revision);
            if (Game.Ready && !intent.Bot.Running) Log.StatusLang("Ready");
            RefreshBotControls();
            return;
        }

        if (Kernel.Proxy == null)
            return;

        if (!Kernel.Proxy.IsConnectedToAgentserver)
            return;

        if (Kernel.Bot == null)
        {
            Log.NotifyLang("NotifyPleaseSelectProperBotBase");
            return;
        }

        if (Game.Player == null)
        {
            Log.WarnLang("NotifyPlayerWasNull");
            return;
        }

        intent.Bot.ApplyTrainingButton(false, intent.Run, intent.Revision);
        if (Kernel.Bot.Running)
            Log.StatusLang("Running");
        RefreshBotControls();
    }

    private void CaptureTrainingButtonIntent()
    {
        if (_trainingButtonIntent != null || Kernel.Bot is not { } bot) return;
        // A click already in flight, or immediately following an automatic
        // Stop, may still refer to the previously presented Stop command.
        var stop = _trainingButtonShowsStop || Bot.PatrolRecoveryPending || Environment.TickCount64 < _trainingButtonStartAfter;
        _trainingButtonIntent = (bot, stop, bot.TokenSource, bot.StopRevision);
    }

    private void ClearTrainingButtonIntentAfterClick()
    {
        if (!IsHandleCreated || IsDisposed || Disposing) return;
        BeginInvoke(new Action(() => _trainingButtonIntent = null));
    }

    /// <summary>
    ///     Handles the FormClosing event of the Main control.
    /// </summary>
    /// <param name="sender">The source of the event.</param>
    /// <param name="e">The <see cref="FormClosingEventArgs" /> instance containing the event data.</param>
    private void Main_FormClosing(object sender, FormClosingEventArgs e)
    {
        if (Kernel.Proxy == null || !Kernel.Proxy.ClientConnected || !GlobalConfig.Get("FunSro.showExitDialog", true))
        {
            GlobalConfig.Save();
            PlayerConfig.Save();

            Environment.Exit(0);
        }

        using var exitDialog = new ExitDialog();
        if (exitDialog.ShowDialog(this) != DialogResult.Yes)
        {
            e.Cancel = true;
            return;
        }

        GlobalConfig.Save();
        PlayerConfig.Save();
        ClientManager.Kill();

        Environment.Exit(0);
    }

    /// <summary>
    ///     Handles the Click event of the notifyIcon control.
    /// </summary>
    /// <param name="sender">The source of the event.</param>
    /// <param name="e">The <see cref="EventArgs" /> instance containing the event data.</param>
    private void notifyIcon_Click(object sender, EventArgs e)
    {
        if (WindowState == FormWindowState.Normal)
            return;

        /*notifyIcon.Visible = true;
        notifyIcon.ShowBalloonTip(1000, "FunSro", "FunSro visible mode", ToolTipIcon.Info);*/

        Show();
        WindowState = FormWindowState.Normal;
    }

    /// <summary>
    ///     Handles the Click event of the menuItemExit control.
    /// </summary>
    /// <param name="sender">The source of the event.</param>
    /// <param name="e">The <see cref="EventArgs" /> instance containing the event data.</param>
    private void menuItemExit_Click(object sender, EventArgs e)
    {
        if (Kernel.Proxy == null || !Kernel.Proxy.ClientConnected || !GlobalConfig.Get("FunSro.showExitDialog", true))
        {
            GlobalConfig.Save();
            PlayerConfig.Save();

            Environment.Exit(0);
        }

        using var exitDialog = new ExitDialog();
        if (exitDialog.ShowDialog(this) != DialogResult.Yes)
            return;

        GlobalConfig.Save();
        PlayerConfig.Save();
        ClientManager.Kill();

        Environment.Exit(0);
    }

    /// <summary>
    ///     Handles the Resize event of the Main control.
    /// </summary>
    /// <param name="sender">The source of the event.</param>
    /// <param name="e">The <see cref="EventArgs" /> instance containing the event data.</param>
    public void RefreshTrayIdentity()
    {
        notifyIcon.Text = "FunSRO Bot";
        notifyIcon.BalloonTipTitle = "FunSRO Bot";
        notifyIcon.BalloonTipText = LanguageManager.GetLangBySpecificKey("FunSro", "TrayRunning",
            "FunSRO Bot is running in the system tray.");
    }

    private void Main_Resize(object sender, EventArgs e)
    {
        if (WindowState != FormWindowState.Minimized)
            return;

        if (!GlobalConfig.Get<bool>("FunSro.General.TrayWhenMinimize"))
            return;

        notifyIcon.Visible = true;
        RefreshTrayIdentity();
        notifyIcon.ShowBalloonTip(1000);

        Hide();
    }

    /// <summary>
    ///     Handles the Click event of the menuItemThis control.
    /// </summary>
    /// <param name="sender">The source of the event.</param>
    /// <param name="e">The <see cref="EventArgs" /> instance containing the event data.</param>
    private void menuItemThis_Click(object sender, EventArgs e)
    {
        using var aboutDialog = new AboutDialog();
        aboutDialog.ShowDialog(this);
    }

    /// <summary>
    ///     Handles the Click event of the networkConfigToolStripMenuItem control.
    /// </summary>
    /// <param name="sender">The source of the event.</param>
    /// <param name="e">The <see cref="EventArgs" /> instance containing the event data.</param>
    private void networkConfigToolStripMenuItem_Click(object sender, EventArgs e)
    {
        using var configDialog = new ConfigDialog();
        configDialog.ShowDialog();
    }

    /// <summary>
    ///     Handles the Click event of the darkToolStripMenuItem control.
    /// </summary>
    /// <param name="sender">The source of the event.</param>
    /// <param name="e">The <see cref="EventArgs" /> instance containing the event data.</param>
    private void darkToolStripMenuItem_Click(object sender, EventArgs e)
    {
        GlobalConfig.Set("FunSro.Theme.Auto", false);
        SetThemeColor(DarkThemeColor);
    }

    /// <summary>
    ///     Handles the Click event of the lightToolStripMenuItem control.
    /// </summary>
    /// <param name="sender">The source of the event.</param>
    /// <param name="e">The <see cref="EventArgs" /> instance containing the event data.</param>
    private void lightToolStripMenuItem_Click(object sender, EventArgs e)
    {
        GlobalConfig.Set("FunSro.Theme.Auto", false);
        SetThemeColor(LightThemeColor);
    }

    /// <summary>
    ///     Handles the Click event of the autoToolStripMenuItem control.
    /// </summary>
    /// <param name="sender">The source of the event.</param>
    /// <param name="e">The <see cref="EventArgs" /> instance containing the event data.</param>
    private void autoToolStripMenuItem_Click(object sender, EventArgs e)
    {
        if (WindowsHelper.IsModern)
        {
            GlobalConfig.Set("FunSro.Theme.Auto", true);
            SystemEvents_UserPreferenceChanged(null, new UserPreferenceChangedEventArgs(UserPreferenceCategory.Color));

            return;
        }

        MessageBox.Show(
            "Unfortunately, it does not support this mode because your operating system is outdated!",
            "Warning",
            MessageBoxButtons.OK,
            MessageBoxIcon.Warning
        );
    }

    /// <summary>
    ///     Handles the Click event of the menuPluginManager control.
    /// </summary>
    /// <param name="sender">The source of the event.</param>
    /// <param name="e">The <see cref="EventArgs" /> instance containing the event data.</param>
    private void menuPluginManager_Click(object sender, EventArgs e)
    {
        var pluginManager = new PluginManager();
        pluginManager.FormClosed += (s, _) => ((Form)s).Dispose();
        pluginManager.Show();
    }

    /// <summary>
    ///     Handles the Click event of the coloredToolStripMenuItem control.
    /// </summary>
    /// <param name="sender">The source of the event.</param>
    /// <param name="e">The <see cref="EventArgs" /> instance containing the event data.</param>
    private void coloredToolStripMenuItem_Click(object sender, EventArgs e)
    {
        using var colorDialog = new ColorDialog { CustomColors = GlobalConfig.GetArray<int>("SDUI.CustomColors") };

        if (colorDialog.ShowDialog() == DialogResult.OK)
        {
            GlobalConfig.SetArray("SDUI.CustomColors", colorDialog.CustomColors);
            SetThemeColor(colorDialog.Color);
        }
    }

    /// <summary>
    ///     Handles the Click event of the menuSelectProfile control.
    /// </summary>
    /// <param name="sender">The source of the event.</param>
    /// <param name="e">The <see cref="EventArgs" /> instance containing the event data.</param>
    private void menuSelectProfile_Click(object sender, EventArgs e)
    {
        using var dialog = new ProfileSelectionDialog();
        dialog.StartPosition = FormStartPosition.CenterParent;
        dialog.ShowInTaskbar = false;
        if (dialog.ShowDialog() != DialogResult.OK)
            return;

        if (dialog.SelectedProfile == ProfileManager.SelectedProfile)
            return;

        var oldSroPath = GlobalConfig.Get("FunSro.SilkroadDirectory", "");

        //We need this to check if the sro directories are different
        var tempNewConfig = new Config(ProfileManager.GetProfileFile(dialog.SelectedProfile));

        if (oldSroPath != tempNewConfig.Get("FunSro.SilkroadDirectory", ""))
            if (
                MessageBox.Show(
                    "This profile references to a different client, do you want to restart the bot?",
                    "Restart bot?",
                    MessageBoxButtons.OKCancel,
                    MessageBoxIcon.Warning
                ) == DialogResult.OK
            )
                Application.Restart();

        ProfileManager.SetSelectedProfile(dialog.SelectedProfile);
        GlobalConfig.Load();

        EventManager.FireEvent("OnProfileChanged");
        menuCurrentProfile.Text = dialog.SelectedProfile;

        if (Game.Player == null)
            return;

        //Reload player config
        PlayerConfig.Load(Game.Player.Name);

        //A little hack to tell all plugins to reload their UI
        EventManager.FireEvent("OnLoadCharacter");
    }

    /// <summary>
    ///     Handles the Click event of the buttonConfig control.
    /// </summary>
    /// <param name="sender">The source of the event.</param>
    /// <param name="e">The <see cref="EventArgs" /> instance containing the event data.</param>
    private void buttonConfig_Click(object sender, EventArgs e)
    {
        const string title = "IP Bind";

        var currentBind = GlobalConfig.Get("FunSro.Network.BindIp", "0.0.0.0");

        const string message =
            "Use your custom interface ip for connect to game.\nEnter your interface Ip:\t(default: 0.0.0.0)";

        using var dialog = new InputDialog(title, title, message, defaultValue: currentBind);
        if (dialog.ShowDialog() != DialogResult.OK)
            return;

        if (!IPAddress.TryParse(dialog.Value.ToString(), out var ipAddress))
        {
            const string errorMessage = "The IP address is incorrect or cannot be verified.You can try like '0.0.0.0'.";
            MessageBox.Show(errorMessage);

            return;
        }

        GlobalConfig.Set("FunSro.Network.BindIp", ipAddress.ToString());
    }

    #endregion Form events

    #region Core events

    /// <summary>
    ///     Called when [start bot].
    /// </summary>
    private void OnStartBot() => RefreshBotControls();

    /// <summary>
    ///     Called when [stop bot].
    /// </summary>
    private void OnStopBot() => RefreshBotControls();

    private void RefreshBotControls()
    {
        if (IsDisposed || Disposing) return;
        if (InvokeRequired)
        {
            if (IsHandleCreated) BeginInvoke(new Action(RefreshBotControls));
            return;
        }
        var running = Kernel.Bot?.Running == true || Bot.PatrolRecoveryPending;
        if (_trainingButtonShowsStop && !running)
            _trainingButtonStartAfter = Environment.TickCount64 + SystemInformation.DoubleClickTime;
        _trainingButtonShowsStop = running;
        btnStartStop.Text = running
            ? LanguageManager.GetLangOrDefault("StopBot", "STOP BOT")
            : LanguageManager.GetLangOrDefault("StartBot", "START BOT");
        btnStartStop.BackColor = running ? Color.FromArgb(169, 52, 65) : Color.FromArgb(24, 133, 125);
    }

    /// <summary>
    ///     Called when [load botbases].
    /// </summary>
    private void OnLoadBotbases()
    {
        if (ExtensionManager.Bots == null || ExtensionManager.Bots.Count() == 0)
        {
            var title = LanguageManager.GetLangOrDefault("NoBotbaseDetected", "No botbase detected!");
            var message = LanguageManager.GetLangOrDefault(
                "NoBotbaseDetectedDesc",
                "The bot cannot run without any botbase!\nPlease install a proper botbase and try again."
            );
            var messageResult = MessageBox.Show(
                message,
                title,
                MessageBoxButtons.AbortRetryIgnore,
                MessageBoxIcon.Error
            );

            if (messageResult == DialogResult.Retry)
                ExtensionManager.LoadAssemblies<IBotbase>();
            else if (messageResult == DialogResult.Abort)
                Environment.Exit(-1);
        }

        foreach (var bot in ExtensionManager.Bots)
        {
            var item = new ToolStripMenuItem { Name = bot.Name, Text = bot.Title };
            item.Click += Item_Click;
            botsToolStripMenuItem.DropDown.Items.Add(item);
        }

        // Event handlers cannot be awaited; the botbase is selected asynchronously.
        _ = SelectBotbase(GlobalConfig.Get("FunSro.BotName", "FunSro.Training"));
    }

    /// <summary>
    ///     Handles the Click event of the MenuItem control.
    /// </summary>
    /// <param name="sender">The source of the event.</param>
    /// <param name="e">The <see cref="EventArgs" /> instance containing the event data.</param>
    /// <exception cref="System.NotImplementedException"></exception>
    private async void Item_Click(object sender, EventArgs e)
    {
        var item = sender as ToolStripMenuItem;
        await SelectBotbase(item.Name);
    }

    /// <summary>
    ///     Reset UI after character disconnect
    /// </summary>
    private void OnAgentServerDisconnected()
    {
        foreach (Control control in windowPageControl.Controls)
        {
            if (!control.Controls.ContainsKey("overlay"))
                continue;

            control.Enabled = false;
            control.Controls["overlay"].Show();
        }

        var disconnectedText = LanguageManager.GetLangOrDefault("Disconnected", "Disconnected");
        if (!Text.EndsWith(disconnectedText))
        {
            Text = $@"FunSRO Bot - {_playerName} - {disconnectedText}";
            RefreshTrayIdentity();
        }
    }

    /// <summary>
    ///     Called when native action recovery budget is exhausted due to stuck server action.
    ///     Triggers a full character relog to clear the server-side stuck action state.
    /// </summary>
    private void OnStuckActionRecoveryExhausted()
    {
        if (InvokeRequired)
        {
            BeginInvoke(new Action(OnStuckActionRecoveryExhausted));
            return;
        }

        Log.Notify("[Main] Stuck action recovery exhausted; triggering character relog via LoginRecovery.");
        LoginRecovery.Fail(LoginFailure.ClientCrash);
    }

    /// <summary>
    ///     Called when [change status text].
    /// </summary>
    /// <param name="text">The text.</param>
    private void OnChangeStatusText(string text)
    {
        string key = text switch { "Not in game" => "LabelPlayerName", "Ready" => "Ready", "Bot stopped" => "StatusStopped", "Attacking" => "StatusAttacking", "Buffing" => "StatusBuffing", _ => null };
        lblIngameStatus.Text = key == null ? text : LanguageManager.GetLangBySpecificKey("FunSro", key, text);
    }

    /// <summary>
    ///     Called when [load plugins].
    /// </summary>
    private void OnLoadPlugins()
    {
        LoadExtensions();
    }

    /// <summary>
    ///     Called when [load division information].
    /// </summary>
    /// <param name="info">The information.</param>
    private void OnLoadDivisionInfo(DivisionInfo info)
    {
        comboDivision.Items.Clear();
        foreach (var divInfo in info.Divisions)
            comboDivision.Items.Add(divInfo.Name);

        var divisionIndex = GlobalConfig.Get<int>("FunSro.DivisionIndex");

        if (comboDivision.Items.Count >= info.Divisions.Count)
            comboDivision.SelectedIndex = comboDivision.SelectedIndex =
                comboDivision.Items.Count - 1 >= divisionIndex ? divisionIndex : 0;

        PopulateServerCombobox(info);
    }

    /// <summary>
    ///     Called when [load character].
    /// </summary>
    private void OnLoadCharacter()
    {
        foreach (Control control in windowPageControl.Controls)
        {
            control.Enabled = true;

            control.Controls["overlay"]?.Hide();
        }

        foreach (ToolStripItem item in menuPlugins.DropDownItems)
            item.Enabled = true;

        _playerName = Game.Player.Name;
        RefreshConfigurationSelector();
        Text = $@"FunSRO Bot - {_playerName}";
        notifyIcon.Text = Text;

        if (Game.Clientless)
            Text += " [Clientless]";

        // Account identifiers are internal; public window titles show only the character.

        ApplyPlayerConfig();
    }

    /// <summary>
    /// Applys all player settings to plugins
    /// </summary>
    private static void ApplyPlayerConfig()
    {
        foreach (var plugin in ExtensionManager.Plugins)
            plugin.OnLoadCharacter();
    }

    /// <summary>
    ///     Called when a plugin's state changes (enabled/disabled).
    /// </summary>
    /// <param name="plugin">The plugin that changed state.</param>
    private void OnPluginStateChanged(IPlugin plugin)
    {
        // Update tab control if plugin displays as tab
        if (plugin.DisplayAsTab)
        {
            foreach (Control control in windowPageControl.Controls)
            {
                if (control.Name == plugin.Name)
                {
                    // Hide/Show the tab based on enabled state
                    control.Visible = plugin.Enabled;
                    control.Enabled = plugin.Enabled && (!plugin.RequireIngame || Game.Ready);
                    break;
                }
            }
        }
        else
        {
            // Update menu item
            foreach (ToolStripItem item in menuPlugins.DropDownItems)
            {
                if (item.Tag is IPlugin menuPlugin && menuPlugin.Name == plugin.Name)
                {
                    item.Visible = plugin.Enabled;
                    item.Enabled = plugin.Enabled && (!plugin.RequireIngame || Game.Ready);
                    break;
                }
            }
        }
    }

    /// <summary>
    ///     Called when a plugin is loaded at runtime.
    /// </summary>
    /// <param name="plugin">The plugin that was loaded.</param>
    private void OnPluginLoaded(IPlugin plugin)
    {
        if (plugin.DisplayAsTab)
        {
            var control = plugin.View;
            control.Name = plugin.Name;
            control.Text = LanguageManager.GetLangBySpecificKey(
                plugin.Name,
                "DisplayName",
                plugin.Title
            );
            control.Visible = plugin.Enabled;
            control.Enabled = plugin.Enabled && (!plugin.RequireIngame || Game.Ready);
            control.Dock = DockStyle.Fill;

            windowPageControl.Controls.Add(control);
        }
        else
        {
            var menuItemText = LanguageManager.GetLangBySpecificKey(
                plugin.Name,
                "DisplayName",
                plugin.Title
            );
            var menuItem = new ToolStripMenuItem(menuItemText)
            {
                Enabled = plugin.Enabled && (!plugin.RequireIngame || Game.Ready),
                Visible = plugin.Enabled,
            };
            menuItem.Click += PluginMenuItem_Click;
            menuItem.Tag = plugin;

            menuPlugins.DropDownItems.Add(menuItem);
        }

        Log.Notify($"Plugin '{plugin.Title}' added to UI");
    }

    /// <summary>
    ///     Called when a plugin is unloaded at runtime.
    /// </summary>
    /// <param name="plugin">The plugin that was unloaded.</param>
    private void OnPluginUnloaded(IPlugin plugin)
    {
        if (plugin.DisplayAsTab)
        {
            foreach (Control control in windowPageControl.Controls)
            {
                if (control.Name == plugin.Name)
                {
                    windowPageControl.Controls.Remove(control);
                    control.Dispose();
                    break;
                }
            }

            Invalidate();
        }
        else
        {
            ToolStripItem itemToRemove = null;
            foreach (ToolStripItem item in menuPlugins.DropDownItems)
            {
                if (item.Tag is IPlugin menuPlugin && menuPlugin.Name == plugin.Name)
                {
                    itemToRemove = item;
                    break;
                }
            }

            if (itemToRemove != null)
            {
                menuPlugins.DropDownItems.Remove(itemToRemove);
                itemToRemove.Dispose();
            }
        }

        Log.Notify($"Plugin '{plugin.Title}' removed from UI");
    }

    /// <summary>
    ///     Called when the plugin list changes (for general refresh).
    /// </summary>
    private void OnPluginListChanged()
    {
        // General refresh if needed
        Log.Debug("Plugin list changed, UI updated");
    }

    #endregion Core events
}
