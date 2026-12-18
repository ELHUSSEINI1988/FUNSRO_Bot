using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using FunSro.Core;
using FunSro.Core.Client;
using FunSro.Core.Components;
using FunSro.Core.Event;
using FunSro.General.Components;
using FunSro.General.Models;
using SDUI.Controls;

namespace FunSro.General.Views;

[ToolboxItem(false)]
internal partial class Main : DoubleBufferedControl
{
    private bool _clientVisible = true;
    private long _visibilityDeadline;
    private bool _loadingVisibility;
    private bool _refreshingLocalization;
    private int _rebindingSelections;

    /// <summary>
    ///     Initializes a new instance of the <see cref="Main" /> class.
    /// </summary>
    public Main()
    {
        CheckForIllegalCrossThreadCalls = false;

        InitializeComponent();
        components ??= new Container();
        var visibilityTimer = new System.Windows.Forms.Timer(components) { Interval = 1000 };
        visibilityTimer.Tick += (_, _) => ApplyClientVisibility();
        visibilityTimer.Start();
        SubscribeEvents();
        LoginRecovery.Configure(() => StartClientProcess(true));
        InitializeRecoveryButton();

        //btnStartClient.SetUseAsync(true);
        //btnStartClientless.SetUseAsync(true);
    }

    /// <summary>Refresh presentation-only placeholder items without changing account selection.</summary>
    public void RefreshLocalization()
    {
        if (_recoveryButton != null) _recoveryButton.Text = RecoveryText("Title");
        _refreshingLocalization = true;
        try
        {
            foreach (var selector in new System.Windows.Forms.ComboBox[] { comboAccounts, comboCharacter })
            {
                if (selector.Items.Count == 0 || selector.Items[0] is not string) continue;
                var selected = selector.SelectedIndex;
                selector.Items[0] = LanguageManager.GetLangBySpecificKey("FunSro.General", "NotSelected", "Not Selected");
                selector.SelectedIndex = selected;
                selector.Refresh();
            }
        }
        finally { _refreshingLocalization = false; }
    }

    /// <summary>
    ///     Subscribes the events.
    /// </summary>
    private void SubscribeEvents()
    {
        EventManager.SubscribeEvent("OnLoadVersionInfo", new Action<VersionInfo>(OnLoadVersionInfo));
        EventManager.SubscribeEvent("OnAgentServerConnected", OnAgentServerConnected);
        EventManager.SubscribeEvent("OnAgentServerDisconnected", OnAgentServerDisconnected);
        EventManager.SubscribeEvent("OnGatewayServerDisconnected", OnGatewayServerDisconnected);
        EventManager.SubscribeEvent("OnClientConnected", OnClientConnected);
        EventManager.SubscribeEvent("OnEnterGame", OnEnterGame);
        EventManager.SubscribeEvent("OnStartClient", OnStartClient);
        EventManager.SubscribeEvent("OnExitClient", new Action<System.Diagnostics.Process>(OnOwnedClientExited));
        EventManager.SubscribeEvent("OnCharacterListReceived", OnCharacterListReceived);
        EventManager.SubscribeEvent("OnInitialized", OnInitialized);
        EventManager.SubscribeEvent("OnProfileChanged", OnProfileChanged);
    }

    private void OnProfileChanged()
    {
        LoginRecovery.Stop();
        LoadClientVisibilitySetting();
        Accounts.Load();
        LoadAccounts();
    }

    /// <summary>
    ///     Called when gateway server disconnected.
    /// </summary>
    private void OnGatewayServerDisconnected()
    {
        if (!LoginRecovery.PreparingClient && !Game.Ready && !Kernel.Proxy.IsConnectedToAgentserver)
            LoginRecovery.Fail(LoginFailure.NetworkFailure);
        AutoLogin.Pending = false;
        View.PendingWindow?.Hide();
        View.PendingWindow?.StopClientlessQueueTask();

        if (!Kernel.Proxy.IsConnectedToAgentserver)
        {
            Game.Clientless = false;

            btnStartClient.Enabled = true;
            btnStartClientless.Enabled = true;
            btnStartClientless.Text = LanguageManager.GetLang("Start") + " Clientless";
            LoginRecovery.Publish(true);
            Kernel.Proxy.Shutdown();
        }
    }

    /// <summary>
    ///     Called when main window loaded.
    /// </summary>
    private void OnInitialized()
    {
        comboBoxClientType.Items.AddRange(Enum.GetNames(typeof(GameClientType)));
        comboCharacter.SelectedIndex = 0;

        Accounts.Load();
        LoadAccounts();

        //Load and display config

        txtSilkroadPath.Text = Path.Combine(
            GlobalConfig.Get<string>("FunSro.SilkroadDirectory"),
            GlobalConfig.Get<string>("FunSro.SilkroadExecutable")
        );
        checkEnableStaticCaptcha.Checked = GlobalConfig.Get<bool>("FunSro.General.EnableStaticCaptcha");
        checkEnableAutoLogin.Checked = GlobalConfig.Get<bool>("FunSro.General.EnableAutomatedLogin");
        checkStartBot.Checked = GlobalConfig.Get<bool>("FunSro.General.StartBot");
        checkUseReturnScroll.Checked = GlobalConfig.Get<bool>("FunSro.General.UseReturnScroll");
        checkStayConnected.Checked = GlobalConfig.Get<bool>("FunSro.General.StayConnected");
        checkBoxBotTrayMinimized.Checked = GlobalConfig.Get<bool>("FunSro.General.TrayWhenMinimize");
        txtStaticCaptcha.Text = GlobalConfig.Get<string>("FunSro.General.StaticCaptcha");
        checkEnableLoginDelay.Checked = GlobalConfig.Get<bool>("FunSro.General.EnableLoginDelay");
        numLoginDelay.Value = GlobalConfig.Get("FunSro.General.LoginDelay", 3);
        checkWaitAfterDC.Checked = GlobalConfig.Get<bool>("FunSro.General.EnableWaitAfterDC");
        numWaitAfterDC.Value = GlobalConfig.Get("FunSro.General.WaitAfterDC", 3);
        LoadClientVisibilitySetting();
        checkCharAutoSelect.Checked = GlobalConfig.Get<bool>("FunSro.General.CharacterAutoSelect");
        radioAutoSelectFirst.Checked = GlobalConfig.Get<bool>("FunSro.General.CharacterAutoSelectFirst", true);
        radioAutoSelectHigher.Checked = GlobalConfig.Get<bool>("FunSro.General.CharacterAutoSelectHigher");
        checkAutoHidePendingWindow.Checked = GlobalConfig.Get<bool>("FunSro.General.AutoHidePendingWindow");
        checkEnableQueueLogs.Checked = GlobalConfig.Get<bool>("FunSro.General.PendingEnableQueueLogs");
        checkEnableQueueNotification.Checked = GlobalConfig.Get<bool>("FunSro.General.EnableQueueNotification");
        numQueueLeft.Value = GlobalConfig.Get("FunSro.General.QueueLeft", 30);

        if (GlobalConfig.Get<bool>("FunSro.General.CharacterAutoSelect"))
        {
            radioAutoSelectFirst.Enabled = true;
            radioAutoSelectHigher.Enabled = true;
        }

        comboBoxClientType.SelectedIndex = (int)Game.ClientType;

        if (!File.Exists(GlobalConfig.Get<string>("FunSro.SilkroadDirectory") + "\\media.pk2"))
            txtSilkroadPath.BackColor = Color.Red;

        if (!Kernel.OfflineMode && !string.IsNullOrEmpty(Kernel.LaunchMode))
        {
            var plannedGeneration = LoginRecovery.Begin();
            var launchCancellation = LoginRecovery.Token;
            Task.Run(async () =>
            {
                try { await Task.Delay(5000, launchCancellation); }
                catch (OperationCanceledException) { return; }
                if (!LoginRecovery.Current(plannedGeneration) || Game.Ready || IsDisposed) return;
                if (Kernel.LaunchMode == "client")
                {
                    BeginInvoke(new Action(() =>
                    {
                        if (LoginRecovery.Current(plannedGeneration) && !Game.Ready) btnStartClient_Click(btnStartClient, EventArgs.Empty);
                    }));
                }
                else if (Kernel.LaunchMode == "clientless")
                {
                    BeginInvoke(new Action(() =>
                    {
                        if (LoginRecovery.Current(plannedGeneration) && !Game.Ready) btnStartClientless_Click(btnStartClientless, EventArgs.Empty);
                    }));
                }
            });
        }
    }

    /// <summary>
    ///     Called when account character list updated
    /// </summary>
    private void OnCharacterListReceived()
    {
        LoadAccounts();
    }

    /// <summary>
    ///     Loads the accounts.
    /// </summary>
    private void LoadAccounts()
    {
        _rebindingSelections++;
        try
        {
        var autoLoginUserName = GlobalConfig.Get<string>("FunSro.General.AutoLoginAccountUsername");
        comboAccounts.Items.Clear();
        comboAccounts.Items.Add(LanguageManager.GetLang("NotSelected"));

        foreach (var account in Accounts.SavedAccounts ?? new System.Collections.Generic.List<Account>())
        {
            var index = comboAccounts.Items.Add(account);
            if (account.Username == autoLoginUserName)
                comboAccounts.SelectedIndex = index;
        }

        if (comboAccounts.SelectedIndex == -1)
            comboAccounts.SelectedIndex = 0;
        LoadCharacters();
        }
        finally { _rebindingSelections--; }
    }

    /// <summary>
    ///     Fill the combobox on the form
    /// </summary>
    private void LoadCharacters()
    {
        _rebindingSelections++;
        try
        {
        comboCharacter.Items.Clear();
        comboCharacter.Items.Add(LanguageManager.GetLang("NotSelected"));

        var selectedAccount = comboAccounts.SelectedItem as Account;
        if (selectedAccount?.Characters == null)
        {
            comboCharacter.SelectedIndex = 0;
            return;
        }

        foreach (var character in selectedAccount.Characters.Where(n => n != null))
        {
            var index = comboCharacter.Items.Add(character);
            if (character == selectedAccount.SelectedCharacter)
                comboCharacter.SelectedIndex = index;
        }

        if (comboCharacter.SelectedIndex == -1 || string.IsNullOrWhiteSpace(selectedAccount.SelectedCharacter))
            comboCharacter.SelectedIndex = 0;
        }
        finally { _rebindingSelections--; }
    }

    /// <summary>
    /// Starts the client process.
    /// </summary>
    private async Task<bool> StartClientProcess(bool recovery = false)
    {
        if (Kernel.OfflineMode || Game.Ready || ClientManager.IsRunning || ClientManager.StartInProgress) return false;
        var generation = recovery ? LoginRecovery.Generation : LoginRecovery.Begin();
        if (!LoginRecovery.Current(generation)) return false;
        btnStartClient.Enabled = false;
        LoginRecovery.PreparingClient = true;
        try
        {
            Game.Start();
            var startedResult = await Task.Run(() => LoginRecovery.Current(generation) ? ClientManager.Start() : Task.FromResult(false));
            if (!LoginRecovery.Current(generation)) return false;
            if (!startedResult)
            {
                OnExitClient();
                Log.WarnLang("ClientStartingError");
                LoginRecovery.Fail(LoginFailure.ClientStartupFailure);
            }
            return startedResult;
        }
        catch (Exception ex)
        {
            Log.Warn("[Login] Client initialization failed: " + ex.GetType().Name);
            LoginRecovery.Fail(LoginFailure.ClientStartupFailure);
            btnStartClient.Enabled = true; return false;
        }
        finally { LoginRecovery.PreparingClient = false; }
    }

    /// <summary>
    ///     Called when [start client].
    /// </summary>
    private void OnStartClient()
    {
        btnStartClient.Enabled = false;
        btnStartClientless.Enabled = false;
        btnClientHideShow.Enabled = true;
        _visibilityDeadline = 0;
        _clientVisible = !ClientManager.StartupHidesClient;
        UpdateClientVisibilityCaption();
    }

    /// <summary>
    ///     Called when [exit client].
    /// </summary>
    private void OnOwnedClientExited(System.Diagnostics.Process process)
    {
        if (!ClientManager.IsCurrentClientProcess(process) || LoginRecovery.Policy.Stage == LoginStage.Recovering)
            return;

        OnExitClient();
    }

    private void OnExitClient()
    {
        if (!LoginRecovery.PreparingClient && (!Game.Ready || !GlobalConfig.Get<bool>("FunSro.General.StayConnected"))) LoginRecovery.Fail(LoginFailure.ClientCrash);
        LoginRecovery.Publish(true);
        _visibilityDeadline = 0;
        btnStartClient.Text = LanguageManager.GetLang("Start") + " Client";

        if (Game.Clientless)
            return;

        btnStartClient.Enabled = true;
        btnStartClientless.Enabled = true;
        btnClientHideShow.Enabled = false;

        if (!GlobalConfig.Get<bool>("FunSro.General.StayConnected"))
        {
            Kernel.Proxy.Shutdown();
        }
        else
        {
            if (!Kernel.Proxy.IsConnectedToAgentserver)
                return;

            btnStartClient.Enabled = false;

            ClientlessManager.GoClientless();

            btnGoClientless.Enabled = false;
            btnStartClientless.Text = LanguageManager.GetLang("Disconnect");

            Log.NotifyLang("ClientlessModeActivated");
        }
    }

    /// <summary>
    ///     Called when [enter game].
    /// </summary>
    private async void OnEnterGame()
    {
        var generation = LoginRecovery.Generation;
        var token = LoginRecovery.Token;
        var expectedCharacter = Accounts.Joined?.SelectedCharacter;
        var bot = Kernel.Bot;
        var server = Kernel.Proxy?.Server;
        var stopRevision = bot?.StopRevision ?? 0;
        if (!Game.Clientless)
        {
            btnClientHideShow.Enabled = true;
            btnStartClient.Enabled = true;
            btnStartClient.Text = LanguageManager.GetLang("Kill") + " Client";
            btnGoClientless.Enabled = true;
        }

        //Wait for the game to be ready!
        var deadline = Environment.TickCount64 + LoginRecovery.Policy.Options.Validated().TimeoutSeconds * 1000L;
        try
        {
            while (!Game.Ready && LoginRecovery.Current(generation) && Environment.TickCount64 < deadline)
                await Task.Delay(100, token);
        }
        catch (OperationCanceledException) { return; }
        if (!LoginRecovery.Current(generation) || !Game.Ready || Game.Player == null) return;
        if (!string.IsNullOrEmpty(expectedCharacter) && Game.Player.Name != expectedCharacter)
        { LoginRecovery.Fail(LoginFailure.CharacterSelectionFailed); return; }

        if (!Game.Clientless) ClientManager.RecheckStartupVisibility();

        var startBot = GlobalConfig.Get<bool>("FunSro.General.StartBot");
        var useReturnScroll = GlobalConfig.Get<bool>("FunSro.General.UseReturnScroll");

        if (useReturnScroll && LoginRecovery.AutoResumeAllowed && bot?.MayResume(server, stopRevision) == true)
        {
            Log.Notify("[Return] reason=ConfiguredLoginReturn.");
            Game.Player.UseReturnScroll();
        }

        if (LoginRecovery.AutoResumeAllowed && (startBot || bot?.DesiredTraining == true))
            bot?.StartIfUnchanged(server, stopRevision);
    }

    /// <summary>
    ///     The on load version information.
    /// </summary>
    /// <param name="info">The information.</param>
    private void OnLoadVersionInfo(VersionInfo info)
    {
        lblVersion.Text = "v" + ((1000f + info.Version) / 1000f).ToString("0.000", CultureInfo.InvariantCulture);
    }

    /// <summary>
    ///     Called when [agent server connected].
    /// </summary>
    private void OnAgentServerConnected()
    {
        //if (!Game.Clientless)
        //    btnGoClientless.Enabled = true;
    }

    /// <summary>
    ///     Called when [agent server disconnected].
    /// </summary>
    private void OnAgentServerDisconnected()
    {
        var resume = LoginRecovery.AutoResumeAllowed;
        Kernel.Bot.Stop();
        LoginRecovery.AutoResumeAllowed = resume && Kernel.Bot.DesiredTraining;
        if (!LoginRecovery.PreparingClient) LoginRecovery.Fail(LoginFailure.NetworkFailure);
        btnGoClientless.Enabled = false;
        btnStartClient.Enabled = true;
        btnStartClientless.Enabled = true;
    }

    /// <summary>
    ///     Called when [client connected].
    /// </summary>
    private void OnClientConnected()
    {
        btnStartClientless.Enabled = false;
    }

    /// <summary>
    ///     Handles the Click event of the btnBrowseSilkroadPath control.
    /// </summary>
    /// <param name="sender">The source of the event.</param>
    /// <param name="e">The <see cref="EventArgs" /> instance containing the event data.</param>
    private void btnBrowseSilkroadPath_Click(object sender, EventArgs e)
    {
        using (var dialog = new OpenFileDialog())
        {
            var title = LanguageManager.GetLang("BrowseSilkroadPathDialogTitle");

            var msgBoxTitle = LanguageManager.GetLang("BrowseSilkroadPathMsgBoxTitle");
            var msgBoxContent = LanguageManager.GetLang("BrowseSilkroadPathMsgBoxContent");

            dialog.Title = title;
            dialog.Filter = "App (*.exe)|*.exe";
            dialog.FileName = "sro_client.exe";

            var result = dialog.ShowDialog();
            if (result != DialogResult.OK)
                return;

            txtSilkroadPath.Text = dialog.FileName;
            GlobalConfig.Set("FunSro.SilkroadDirectory", Path.GetDirectoryName(dialog.FileName));
            GlobalConfig.Set("FunSro.SilkroadExecutable", Path.GetFileName(dialog.FileName));

            result = MessageBox.Show(msgBoxContent, msgBoxTitle, MessageBoxButtons.YesNo, MessageBoxIcon.Question);

            if (result == DialogResult.No)
                return;

            GlobalConfig.Save();
        }

        Process.Start(Application.ExecutablePath);
        Application.Exit();
    }

    /// <summary>
    ///     Handles the CheckedChanged event of the checkStartBot control.
    /// </summary>
    /// <param name="sender">The source of the event.</param>
    /// <param name="e">The <see cref="EventArgs" /> instance containing the event data.</param>
    private void checkAutoStartBot_CheckedChanged(object sender, EventArgs e)
    {
        GlobalConfig.Set("FunSro.General.StartBot", checkStartBot.Checked);
    }

    /// <summary>
    ///     Handles the CheckedChanged event of the checkUseReturnScroll control.
    /// </summary>
    /// <param name="sender">The source of the event.</param>
    /// <param name="e">The <see cref="EventArgs" /> instance containing the event data.</param>
    private void checkUseReturnScroll_CheckedChanged(object sender, EventArgs e)
    {
        GlobalConfig.Set("FunSro.General.UseReturnScroll", checkUseReturnScroll.Checked);
    }

    /// <summary>
    ///     Handles the Click event of the btnAutoLoginSettings control.
    /// </summary>
    /// <param name="sender">The source of the event.</param>
    /// <param name="e">The <see cref="EventArgs" /> instance containing the event data.</param>
    private void btnAutoLoginSettings_Click(object sender, EventArgs e)
    {
        if (View.AccountsWindow.ShowDialog() == DialogResult.OK)
            LoadAccounts();
    }

    /// <summary>
    ///     Handles the CheckedChanged event of the checkEnableAutoLogin control.
    /// </summary>
    /// <param name="sender">The source of the event.</param>
    /// <param name="e">The <see cref="EventArgs" /> instance containing the event data.</param>
    private void checkEnableAutoLogin_CheckedChanged(object sender, EventArgs e)
    {
        GlobalConfig.Set("FunSro.General.EnableAutomatedLogin", checkEnableAutoLogin.Checked.ToString());
    }

    /// <summary>
    ///     Handles the SelectedIndexChanged event of the comboAccounts control.
    /// </summary>
    /// <param name="sender">The source of the event.</param>
    /// <param name="e">The <see cref="EventArgs" /> instance containing the event data.</param>
    private void comboAccounts_SelectedIndexChanged(object sender, EventArgs e)
    {
        if (_refreshingLocalization || _rebindingSelections != 0 || comboAccounts.SelectedIndex < 0) return;
        var selectedAccount = comboAccounts.SelectedIndex == 0 ? string.Empty : comboAccounts.SelectedItem.ToString();

        GlobalConfig.Set("FunSro.General.AutoLoginAccountUsername", selectedAccount);

        LoadCharacters();
    }

    /// <summary>
    ///     Handles the TextChanged event of the txtStaticCaptcha control.
    /// </summary>
    /// <param name="sender">The source of the event.</param>
    /// <param name="e">The <see cref="EventArgs" /> instance containing the event data.</param>
    private void txtStaticCaptcha_TextChanged(object sender, EventArgs e)
    {
        GlobalConfig.Set("FunSro.General.StaticCaptcha", txtStaticCaptcha.Text);
    }

    /// <summary>
    ///     Handles the CheckedChanged event of the checkEnableStaticCaptcha control.
    /// </summary>
    /// <param name="sender">The source of the event.</param>
    /// <param name="e">The <see cref="EventArgs" /> instance containing the event data.</param>
    private void checkEnableStaticCaptcha_CheckedChanged(object sender, EventArgs e)
    {
        GlobalConfig.Set("FunSro.General.EnableStaticCaptcha", checkEnableStaticCaptcha.Checked.ToString());
    }

    /// <summary>
    ///     Handles the SelectedIndexChanged event of the comboCharacter control.
    /// </summary>
    /// <param name="sender">The source of the event.</param>
    /// <param name="e">The <see cref="EventArgs" /> instance containing the event data.</param>
    private void comboCharacter_SelectedIndexChanged(object sender, EventArgs e)
    {
        if (_refreshingLocalization || _rebindingSelections != 0 || comboCharacter.SelectedIndex < 0) return;
        if (comboAccounts.SelectedIndex == 0)
            return;

        checkCharAutoSelect.Enabled = comboCharacter.SelectedIndex == 0;

        var selectedAccount = comboAccounts.SelectedItem as Account;
        if (selectedAccount == null)
            return;

        selectedAccount.SelectedCharacter =
            comboCharacter.SelectedIndex == 0 ? string.Empty : comboCharacter.SelectedItem.ToString();

        Accounts.Save();
    }

    /// <summary>
    ///     Handles the Click event of the btnGoClientless control.
    /// </summary>
    /// <param name="sender">The source of the event.</param>
    /// <param name="e">The <see cref="EventArgs" /> instance containing the event data.</param>
    private void btnGoClientless_Click(object sender, EventArgs e)
    {
        if (Game.Clientless)
            return;

        var msgBoxTitle = LanguageManager.GetLang("GoClientlessMsgBoxTitle");
        var msgBoxContent = LanguageManager.GetLang("GoClientlessMsgBoxContent");

        if (
            MessageBox.Show(msgBoxContent, msgBoxTitle, MessageBoxButtons.YesNo, MessageBoxIcon.Warning)
            != DialogResult.Yes
        )
            return;

        ClientlessManager.GoClientless();
        ClientManager.Kill();

        btnStartClientless.Text = LanguageManager.GetLang("Disconnect");
        btnGoClientless.Enabled = false;
        btnStartClientless.Enabled = true;
        btnStartClient.Enabled = false;
        btnClientHideShow.Enabled = false;
    }

    /// <summary>
    ///     Handles the Click event of the btnStartClientless control.
    /// </summary>
    /// <param name="sender">The source of the event.</param>
    /// <param name="e">The <see cref="EventArgs" /> instance containing the event data.</param>
    private async void btnStartClientless_Click(object sender, EventArgs e)
    {
        await Task.Run(async () =>
        {
            if (!Game.Clientless)
            {
                if (!checkEnableAutoLogin.Checked || comboAccounts.SelectedIndex <= 0)
                {
                    var msgBoxTitle = LanguageManager.GetLang("StartClientlessMsgBoxTitle");
                    var msgBoxContent = LanguageManager.GetLang("StartClientlessMsgBoxContent");

                    MessageBox.Show(msgBoxContent, msgBoxTitle, MessageBoxButtons.OK, MessageBoxIcon.Warning);

                    return;
                }

                btnStartClient.Enabled = false;
                btnClientHideShow.Enabled = false;

                Game.Clientless = true;
                Log.StatusLang("StartingClientless");
                btnStartClientless.Text = LanguageManager.GetLang("Disconnect");

                var userAuthenticated = await HandleRegionalAuth();

                if (userAuthenticated)
                {
                    LoginRecovery.Begin();
                    Game.Start();
                }
            }
            else
            {
                var msgBoxTitle = LanguageManager.GetLang("MsgBoxDisconnectDialogTitle");
                var msgBoxContent = LanguageManager.GetLang("MsgBoxDisconnectDialogContent");

                var result = MessageBox.Show(
                    msgBoxContent,
                    msgBoxTitle,
                    MessageBoxButtons.YesNo,
                    MessageBoxIcon.Warning
                );
                if (result == DialogResult.No)
                    return;

                Game.Clientless = false;
                LoginRecovery.Stop();

                btnStartClient.Enabled = true;
                btnStartClientless.Enabled = true;
                btnStartClientless.Text = LanguageManager.GetLang("Start") + " Clientless";

                Kernel.Proxy.Shutdown();
            }
        });
    }

    /// <summary>
    ///     Handles the Click event of the btnStartClient control.
    /// </summary>
    /// <param name="sender">The source of the event.</param>
    /// <param name="e">The <see cref="EventArgs" /> instance containing the event data.</param>
    private async void btnStartClient_Click(object sender, EventArgs e)
    {
        if (!Game.Clientless && Kernel.Proxy != null && Kernel.Proxy.IsConnectedToAgentserver)
        {
            var extraStr = LanguageManager.GetLang("KillClientWarnMsgBoxSplit1");
            if (!GlobalConfig.Get<bool>("FunSro.General.StayConnected"))
                extraStr = LanguageManager.GetLang("KillClientWarnMsgBoxSplit2");

            var title = LanguageManager.GetLang("Warning");
            var content = LanguageManager.GetLang("KillClientWarnMsgBoxContent", extraStr);

            if (MessageBox.Show(content, title, MessageBoxButtons.YesNo, MessageBoxIcon.Warning) == DialogResult.Yes)
            {
                LoginRecovery.Stop();
                ClientManager.Kill();
            }

            return;
        }

        var userAuthenticated = await HandleRegionalAuth();

        if (userAuthenticated)
        {
            await StartClientProcess();
        }
    }

    private async Task<bool> HandleRegionalAuth()
    {
        var clientType = (GameClientType)comboBoxClientType.SelectedIndex;

        if (clientType == GameClientType.RuSro)
            return await RuSroAuthService.Auth();
        else if (clientType == GameClientType.Japanese)
            return await JSROAuthService.GetTokenAsync();
        return true;
    }

    /// <summary>
    ///     Handles the CheckedChanged event of the checkStayConnected control.
    /// </summary>
    /// <param name="sender">The source of the event.</param>
    /// <param name="e">The <see cref="EventArgs" /> instance containing the event data.</param>
    private void checkStayConnected_CheckedChanged(object sender, EventArgs e)
    {
        GlobalConfig.Set("FunSro.General.StayConnected", checkStayConnected.Checked);
    }

    /// <summary>
    ///     Handles the CheckedChanged event of the checkBoxBotTrayMinimized control
    /// </summary>
    private void checkBoxBotTrayMinimized_CheckedChanged(object sender, EventArgs e)
    {
        GlobalConfig.Set("FunSro.General.TrayWhenMinimize", checkBoxBotTrayMinimized.Checked);
    }

    private void btnClientHideShow_Click(object sender, EventArgs e)
    {
        if (!ClientManager.IsRunning)
            return;

        RequestClientVisibility(!_clientVisible);
    }

    private void RequestClientVisibility(bool visible)
    {
        _clientVisible = visible;
        _visibilityDeadline = Environment.TickCount64 + 10000;
        UpdateClientVisibilityCaption();
        ApplyClientVisibility();
    }

    private void ApplyClientVisibility()
    {
        if (_visibilityDeadline == 0) return;
        if (Environment.TickCount64 >= _visibilityDeadline || ClientManager.TrySetVisible(_clientVisible))
            _visibilityDeadline = 0;
    }

    private void UpdateClientVisibilityCaption()
        => btnClientHideShow.Text = LanguageManager.GetLang(_clientVisible ? "Hide" : "Show") + " Client";

    private void LoadClientVisibilitySetting()
    {
        _loadingVisibility = true;
        try { checkHideClient.Checked = GlobalConfig.Get<bool>("FunSro.General.HideOnStartClient"); }
        finally { _loadingVisibility = false; }
    }

    /// <summary>
    ///     Handles the SelectedIndexChanged event of the comboBoxClientType control.
    /// </summary>
    /// <param name="sender">The source of the event.</param>
    /// <param name="e">The <see cref="EventArgs" /> instance containing the event data.</param>
    private void comboBoxClientType_SelectedIndexChanged(object sender, EventArgs e)
    {
        // Created from Activator.CreateInstance easy fix ^^
        if (comboBoxClientType.Parent.Parent == null)
            return;

        if (Game.Player != null)
        {
            MessageBox.Show(LanguageManager.GetLang("MsgBoxClientTypeWarn"));
            return;
        }

        var clientType = (GameClientType)comboBoxClientType.SelectedIndex;

        GlobalConfig.Set("FunSro.Game.ClientType", clientType);
        Game.ClientType = clientType;
        GlobalConfig.Save();

        if (clientType.ToString().StartsWith("Vietnam"))
            captchaPanel.Visible = true;
        else
            captchaPanel.Visible = false;
    }

    /// <summary>
    ///     Handles the CheckedChanged event of the checkEnableLoginDelay control.
    /// </summary>
    /// <param name="sender">
    ///     The source of the event.
    /// </param>
    /// <param name="e">
    ///     The <see cref="EventArgs" /> instance containing the event data.
    /// </param>
    private void checkEnableLoginDelay_CheckedChanged(object sender, EventArgs e)
    {
        GlobalConfig.Set("FunSro.General.EnableLoginDelay", checkEnableLoginDelay.Checked);
    }

    /// <summary>
    ///     Handles the ValueChanged event of the numLoginDelay control.
    /// </summary>
    /// <param name="sender">The source of the event.</param>
    /// <param name="e">The <see cref="EventArgs" /> instance containing the event data.</param>
    private void numLoginDelay_ValueChanged(object sender, EventArgs e)
    {
        GlobalConfig.Set("FunSro.General.LoginDelay", numLoginDelay.Value);
    }

    /// <summary>
    ///     Handles the CheckedChanged event of the checkWaitAfterDC control.
    /// </summary>
    /// <param name="sender">The source of the event.</param>
    /// <param name="e">The <see cref="EventArgs" /> instance containing the event data.</param>
    private void checkWaitAfterDC_CheckedChanged(object sender, EventArgs e)
    {
        GlobalConfig.Set("FunSro.General.EnableWaitAfterDC", checkWaitAfterDC.Checked);
    }

    /// <summary>
    ///     Handles the ValueChanged event of the numWaitAfterDC control.
    /// </summary>
    /// <param name="sender">The source of the event.</param>
    /// <param name="e">The <see cref="EventArgs" /> instance containing the event data.</param>
    private void numWaitAfterDC_ValueChanged(object sender, EventArgs e)
    {
        GlobalConfig.Set("FunSro.General.WaitAfterDC", numWaitAfterDC.Value);
    }

    /// <summary>
    ///     Handles the CheckedChanged event of the checkHideClient control.
    /// </summary>
    /// <param name="sender"></param>
    /// <param name="e"></param>
    private void checkHideClient_CheckedChanged(object sender, EventArgs e)
    {
        if (_loadingVisibility) return;
        var previous = GlobalConfig.Get<bool>("FunSro.General.HideOnStartClient");
        GlobalConfig.Set("FunSro.General.HideOnStartClient", checkHideClient.Checked);
        if (previous != checkHideClient.Checked)
            Log.Notify($"[ClientVisibility] Auto Hide checkbox changed; profile={ProfileManager.SelectedProfile}; previous={previous}; savedPreference={checkHideClient.Checked}.");
        RequestClientVisibility(!checkHideClient.Checked);
    }

    /// <summary>
    ///     Handles the CheckedChanged event of the checkCharAutoSelect control.
    /// </summary>
    /// <param name="sender"></param>
    /// <param name="e"></param>
    private void checkCharAutoSelect_CheckedChanged(object sender, EventArgs e)
    {
        if (!GlobalConfig.Get<bool>("FunSro.General.CharacterAutoSelect"))
        {
            radioAutoSelectFirst.Enabled = true;
            radioAutoSelectHigher.Enabled = true;
        }
        else
        {
            radioAutoSelectFirst.Enabled = false;
            radioAutoSelectHigher.Enabled = false;
        }

        GlobalConfig.Set("FunSro.General.CharacterAutoSelect", checkCharAutoSelect.Checked);
    }

    /// <summary>
    ///     Handles the CheckedChanged event of the radioAutoSelectFirst control.
    /// </summary>
    /// <param name="sender"></param>
    /// <param name="e"></param>
    private void radioAutoSelectFirst_CheckedChanged(object sender, EventArgs e)
    {
        GlobalConfig.Set("FunSro.General.CharacterAutoSelectFirst", radioAutoSelectFirst.Checked);
    }

    /// <summary>
    ///     Handles the CheckedChanged event of the radioAutoSelectHigher control.
    /// </summary>
    /// <param name="sender"></param>
    /// <param name="e"></param>
    private void radioAutoSelectHigher_CheckedChanged(object sender, EventArgs e)
    {
        GlobalConfig.Set("FunSro.General.CharacterAutoSelectHigher", radioAutoSelectHigher.Checked);
    }

    /// <summary>
    ///     Handles the CheckedChanged event of the checkDontShowPendingOnStartClient control.
    /// </summary>
    /// <param name="sender"></param>
    /// <param name="e"></param>
    private void checkDontShowPendingOnStartClient_CheckedChanged(object sender, EventArgs e)
    {
        GlobalConfig.Set("FunSro.General.AutoHidePendingWindow", checkAutoHidePendingWindow.Checked);
    }

    /// <summary>
    ///     Handles the CheckedChanged event of the checkEnableQuequeLogs control.
    /// </summary>
    /// <param name="sender"></param>
    /// <param name="e"></param>
    private void checkEnableQueueLogs_CheckedChanged(object sender, EventArgs e)
    {
        GlobalConfig.Set("FunSro.General.PendingEnableQueueLogs", checkEnableQueueLogs.Checked);
    }

    /// <summary>
    ///     Handles the Click event of the btnShowPending control.
    /// </summary>
    /// <param name="sender"></param>
    /// <param name="e"></param>
    private void btnShowPending_Click(object sender, EventArgs e)
    {
        if (!AutoLogin.Pending)
            return;

        if (View.PendingWindow?.Visible == false)
            View.PendingWindow.ShowAtTop(View.Instance);
        else
            View.PendingWindow.Hide();
    }

    /// <summary>
    ///     Handles the CheckedChanged event of the checkEnableQueueNotification control.
    /// </summary>
    /// <param name="sender"></param>
    /// <param name="e"></param>
    private void checkEnableQueueNotification_CheckedChanged(object sender, EventArgs e)
    {
        GlobalConfig.Set("FunSro.General.EnableQueueNotification", checkEnableQueueNotification.Checked);
    }

    /// <summary>
    ///     Handles the ValueChanged event of the numQuequeLeft control.
    /// </summary>
    /// <param name="sender"></param>
    /// <param name="e"></param>
    private void numQueueLeft_ValueChanged(object sender, EventArgs e)
    {
        GlobalConfig.Set("FunSro.General.QueueLeft", numQueueLeft.Value);
    }

    /// <summary>
    /// Handes the SoundSetting event for open dialog
    /// </summary>
    private void btnSoundSettingSetup_Click(object sender, EventArgs e)
    {
        if (View.SoundNotificationWindow.ShowDialog() == DialogResult.OK)
        {
            // nothing
        }
    }
}
