using FunSro.Core;
using FunSro.Core.Components;
using FunSro.Core.Plugins;
using FunSro.Views.Dialog;
using SDUI;
using SDUI.Controls;
using SDUI.Helpers;
using System;
using System.ComponentModel;
using System.Drawing;
using System.IO;
using System.Windows.Forms;

namespace FunSro.Views;

public partial class SplashScreen : UIWindowBase
{
    public readonly Main _mainForm;
    private readonly bool _previewOnly;

    /// <summary>
    ///     Initializes a new instance of the <see cref="SplashScreen" /> class.
    /// </summary>
    public SplashScreen(Main mainForm) : this(mainForm, false) { }

    public SplashScreen(Main mainForm, bool previewOnly)
    {
        InitializeComponent();
        Icon = ProductStyle.Icon();
        Text = "FunSRO Bot";
        pictureBox.Image = ProductStyle.Image("splash.png");
        logoLabel.Visible = false;
        logoLabel.Text = "FunSRO Bot";
        labelVersion.Visible = false;

        ColorScheme.BackColor = Main.DarkThemeColor;
        BackColor = Main.DarkThemeColor;
        ConfigurePresentation();
        _previewOnly = previewOnly;
        CheckForIllegalCrossThreadCalls = false;

        _mainForm = mainForm;

        labelVersion.Text = Program.AssemblyVersion;
        referenceDataLoader.RunWorkerCompleted += ReferenceDataLoaderCompleted;
    }

    /// <summary>
    ///     Handles the Load event of the SplashScreen control.
    /// </summary>
    /// <param name="sender">The source of the event.</param>
    /// <param name="e">The <see cref="EventArgs" /> instance containing the event data.</param>
    internal static bool TrySelectClient(DialogResult result,object selection,out GameClientType clientType)
    {
        clientType=default;
        return result==DialogResult.OK && selection!=null
            && Enum.TryParse(selection.ToString(),out clientType) && Enum.IsDefined(typeof(GameClientType),clientType);
    }

    private void SplashScreen_Load(object sender, EventArgs e)
    {
        if (_previewOnly) return; // Explicit Offline preview: no profile, GameData or client startup.
        if (!LoadProfileConfig())
        {
            Environment.Exit(0);
            return;
        }

        Kernel.Language = GlobalConfig.Get("FunSro.Language", "en_US");

        LanguageManager.Translate(_mainForm, Kernel.Language);

        if (
            !GlobalConfig.Exists("FunSro.SilkroadDirectory")
            || !File.Exists(GlobalConfig.Get<string>("FunSro.SilkroadDirectory") + "\\media.pk2")
        )
        {
            var dialog = new OpenFileDialog
            {
                Title = LanguageManager.GetLang("OpenFileDialogTitle"),
                Filter = "Executable (*.exe)|*.exe",
                FileName = "sro_client.exe",
            };

            var result = dialog.ShowDialog(this);

            var silkroadDirectory = Path.GetDirectoryName(dialog.FileName);

            if (result == DialogResult.OK && File.Exists(Path.Combine(silkroadDirectory, "media.pk2")))
            {
                GlobalConfig.Set("FunSro.SilkroadDirectory", silkroadDirectory);
                GlobalConfig.Set("FunSro.SilkroadExecutable", Path.GetFileName(dialog.FileName));

                var title = LanguageManager.GetLang("ClientTypeInputDialogTitle");
                var content = LanguageManager.GetLang("ClientTypeInputDialogContent");

                var clientTypeDialog = new InputDialog(title, title, content, InputDialog.InputType.Combobox);
                clientTypeDialog.ShowInTaskbar = true;
                clientTypeDialog.StartPosition = FormStartPosition.CenterScreen;
                clientTypeDialog.Selector.Items.AddRange(Enum.GetNames(typeof(GameClientType)));
                clientTypeDialog.Selector.SelectedIndex = 2;
                clientTypeDialog.TopMost = true;
                clientTypeDialog.StartPosition = FormStartPosition.CenterScreen;

                if (TrySelectClient(clientTypeDialog.ShowDialog(),clientTypeDialog.Value,out var clientType))
                    GlobalConfig.Set("FunSro.Game.ClientType", clientType);
                else
                {
                    // Cancel must never select a different protocol and launch a client.
                    Kernel.LaunchMode = null;
                    Environment.Exit(0);
                    return;
                }
            }
            else
            {
                MessageBox.Show(LanguageManager.GetLang("SelectSroDirWarn"));
                Environment.Exit(0);
            }
        }

        InitializeBot();

        referenceDataLoader.RunWorkerAsync();
    }

    private void ConfigurePresentation()
    {
        SuspendLayout();
        MinimumSize = Size.Empty;
        MaximumSize = Size.Empty;
        AutoScaleMode = AutoScaleMode.Dpi;
        AutoScaleDimensions = new SizeF(96, 96);
        BackColor = Color.FromArgb(7, 23, 40);
        Padding = new Padding(2);
        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 4, BackColor = BackColor, Padding = new Padding(10) };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 10));
        foreach (Control control in new Control[] { pictureBox, labelVersion, lblLoading, progressLoading, label3 }) Controls.Remove(control);
        logoLabel.Visible = false;
        label2.Visible = false; // Product name is already part of the approved artwork.
        pictureBox.Dock = DockStyle.Fill;
        pictureBox.SizeMode = PictureBoxSizeMode.Zoom;
        pictureBox.Margin = new Padding(0, 0, 0, 8);
        pictureBox.BackColor = BackColor;
        labelVersion.Text = Program.AssemblyVersion;
        foreach (var label in new[] { labelVersion, lblLoading })
        {
            label.Visible = true; label.Dock = DockStyle.Fill; label.AutoSize = true;
            label.Font = new Font("Segoe UI", 9F); label.ForeColor = Color.FromArgb(232, 199, 126);
            label.BackColor = BackColor; label.TextAlign = ContentAlignment.MiddleCenter;
            label.Margin = new Padding(0, 3, 0, 3);
        }
        label3.Text = string.Empty;
        label3.Visible = false; // Attribution remains in About / Licenses and the distribution.
        progressLoading.Dock = DockStyle.Fill; progressLoading.Margin = new Padding(12, 2, 12, 2);
        progressLoading.ShowValue = false; progressLoading.ShowAsPercent = false;
        layout.Controls.Add(pictureBox, 0, 0); layout.Controls.Add(labelVersion, 0, 1);
        layout.Controls.Add(lblLoading, 0, 2); layout.Controls.Add(progressLoading, 0, 3);
        Controls.Add(layout); layout.BringToFront();
        var working = Screen.FromControl(this).WorkingArea;
        var width = Math.Min(504, Math.Max(320, working.Width - 40));
        ClientSize = new Size(width, Math.Min((width - 24) * 9 / 16 + 95, Math.Max(280, working.Height - 60)));
        Paint += (_, e) => { using var pen = new Pen(Color.FromArgb(185, 139, 67)); e.Graphics.DrawRectangle(pen, 0, 0, ClientSize.Width - 1, ClientSize.Height - 1); };
        ResumeLayout(true);
    }

    /// <summary>
    ///     Handles the RunWorkerCompleted event of the Initializer control.
    /// </summary>
    /// <param name="sender">The source of the event.</param>
    /// <param name="e">
    ///     The <see cref="System.ComponentModel.RunWorkerCompletedEventArgs" /> instance containing the event
    ///     data.
    /// </param>
    private void ReferenceDataLoaderCompleted(object sender, RunWorkerCompletedEventArgs e)
    {
        //Never continue silently with missing game data: it would lead to
        //unparsable packets and crashes after logging in.
        if (e.Error != null)
            Log.Fatal(e.Error);

        var detectDarkLight = GlobalConfig.Get("FunSro.Theme.Auto", true);
        if (detectDarkLight)
        {
            if (WindowsHelper.IsDark())
                ColorScheme.BackColor = Main.DarkThemeColor;
            else
                ColorScheme.BackColor = Main.LightThemeColor;
        }
        else
        {
            ColorScheme.BackColor = Color.FromArgb(GlobalConfig.Get("SDUI.Color", Color.White.ToArgb()));
        }

        _mainForm.RefreshTheme();

        Close();
    }

    /// <summary>
    ///     Loads the profile configuration.
    /// </summary>
    private bool LoadProfileConfig()
    {
        if (!ProfileManager.IsProfileLoadedByArgs)
        {
            if (ProfileManager.ShowProfileDialog)
            {
                var dialog = new ProfileSelectionDialog();
                if (dialog.ShowDialog() != DialogResult.Cancel)
                    ProfileManager.SetSelectedProfile(dialog.SelectedProfile);
                else
                    return false;
            }
            else //Load selected profile without dialog
            {
                var selectedProfile = ProfileManager.SelectedProfile;
                var profilePath = ProfileManager.GetProfileFile(selectedProfile);

                //Configured profile could not be found. Fallback to default profile
                if (!string.IsNullOrEmpty(selectedProfile) && !File.Exists(profilePath))
                    selectedProfile = "Default";

                ProfileManager.SetSelectedProfile(selectedProfile);
            }
        }

        GlobalConfig.Load();
        Log.Notify($"Loaded profile {ProfileManager.SelectedProfile}");

        return true;
    }

    /// <summary>
    ///     Initializes the bot.
    /// </summary>
    private void InitializeBot()
    {
        //---- Boot kernel -----
        Kernel.Initialize();
        Game.Initialize();

        //---- Load Plugins ----
        if (!ExtensionManager.LoadAssemblies<IPlugin>())
        {
            MessageBox.Show(
                @"Failed to load plugins. Process canceled!",
                @"Initialize Application - Error",
                MessageBoxButtons.OK,
                MessageBoxIcon.Error
            );
            return;
        }

        //---- Load Botbases ----
        if (!ExtensionManager.LoadAssemblies<IBotbase>())
            MessageBox.Show(
                @"Failed to load botbases. Process canceled!",
                @"Initialize Application - Error",
                MessageBoxButtons.OK,
                MessageBoxIcon.Error
            );

        CommandManager.Initialize();
    }

    /// <summary>
    ///     Handles the DoWork event of the referenceDataLoader control.
    /// </summary>
    /// <param name="sender">The source of the event.</param>
    /// <param name="e">The <see cref="System.ComponentModel.DoWorkEventArgs" /> instance containing the event data.</param>
    private void referenceDataLoader_DoWork(object sender, DoWorkEventArgs e)
    {
        if (!Game.InitializeArchiveFiles())
        {
            MessageBox.Show(
                @"Failed to load game data. Boot process canceled!",
                @"Initialize Application - Error",
                MessageBoxButtons.OK,
                MessageBoxIcon.Error
            );
            return;
        }

        Game.ReferenceManager.Load(GlobalConfig.Get("FunSro.TranslationIndex", 9), referenceDataLoader);
    }

    private void referenceDataLoader_ProgressChanged(object sender, ProgressChangedEventArgs e)
    {
        lblLoading.Text = $"Loading: {e.UserState}";
        progressLoading.Value = e.ProgressPercentage;
    }
}
