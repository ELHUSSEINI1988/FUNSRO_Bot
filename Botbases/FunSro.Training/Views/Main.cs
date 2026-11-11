using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Windows.Forms;
using FunSro.Core;
using FunSro.Core.Components;
using FunSro.Core.Event;
using FunSro.Core.Objects;
using FunSro.Training.Bundle;
using FunSro.Training.Views.Dialogs;
using SDUI.Controls;
using CheckBox = SDUI.Controls.CheckBox;
using ComboBox = System.Windows.Forms.ComboBox;

namespace FunSro.Training.Views;

[ToolboxItem(false)]
public partial class Main : DoubleBufferedControl
{
    private const int ScriptRecorderOwnerId = 2000;

    #region Fields

    private bool _settingsLoaded;
    private CheckBox checkAutoRoute;
    private CheckBox checkAllowNpcTeleports;
    private System.Windows.Forms.NumericUpDown npcTeleportBudget;
    private ToolStripLabel _npcTeleportBudgetCaption;
    private CheckBox checkSkipTownNpcs;
    private ComboBox comboReverseDestination;
    private SDUI.Controls.Button _buttonSelectAreaByMonster;

    #endregion Fields

    /// <summary>
    ///     Initializes a new instance of the <see cref="Main" /> class.
    /// </summary>
    public Main()
    {
        InitializeComponent();
        InitializeReturnOptions();
        if (GlobalConfig.Get("FunSRO.Diagnostics.EnableExpBaseTrial", false))
        {
        var trialButton = new SDUI.Controls.Button
        {
            Name = "prepareExpBaseTrial", Text = "Prepare ExpBase: 45s / 3 kills",
            Location = new System.Drawing.Point(210, 20), Size = new System.Drawing.Size(245, 28),
        };
        trialButton.Click += (_, _) => Log.Notify("[FunSRO.Trial] " + TrainingTrialGuard.Prepare());
        groupBoxAdvanced.Controls.Add(trialButton);
        }
        SubscribeEvents();

        lvAvoidance.Items[0].Tag = MonsterRarity.General;
        lvAvoidance.Items[1].Tag = MonsterRarity.Champion;
        lvAvoidance.Items[2].Tag = MonsterRarity.Giant;
        lvAvoidance.Items[3].Tag = MonsterRarity.GeneralParty;
        lvAvoidance.Items[4].Tag = MonsterRarity.ChampionParty;
        lvAvoidance.Items[5].Tag = MonsterRarity.GiantParty;
        lvAvoidance.Items[6].Tag = MonsterRarity.Unique | MonsterRarity.Unique2;
        lvAvoidance.Items[7].Tag = MonsterRarity.EliteStrong;
        lvAvoidance.Items[8].Tag = MonsterRarity.Elite;
        lvAvoidance.Items[9].Tag = MonsterRarity.Event;
    }

    private int Dpi(int logicalPixels) => LogicalToDeviceUnits(logicalPixels);
    private System.Drawing.Point DpiPoint(int x, int y) => new(Dpi(x), Dpi(y));
    private System.Drawing.Size DpiSize(int width, int height) => new(Dpi(width), Dpi(height));

    protected override void OnDpiChangedAfterParent(EventArgs e)
    {
        base.OnDpiChangedAfterParent(e);
        RefreshLocalization();
    }

    public void RefreshLocalization()
    {
        if (comboReverseDestination == null || _buttonSelectAreaByMonster == null) return;
        // InitializeComponent scales designer controls; runtime additions must use the same DPI.
        groupBoxWalkback.Size = DpiSize(478, 178);
        groupBoxBerserk.Location = DpiPoint(262, 202);
        groupBoxAdvanced.Location = DpiPoint(262, 358);
        var options = groupBoxWalkback.Controls["returnOptions"];
        if (options != null)
        {
            options.Location = DpiPoint(18, 78);
            options.Size = DpiSize(442, 64);
        }
        comboReverseDestination.Location = DpiPoint(18, 148);
        comboReverseDestination.Width = Dpi(220);
        var fields = new Control[] { txtXCoord, txtYCoord, txtRegion, txtRadius };
        var captions = new System.Windows.Forms.Label[] { label1, label2, label8, label3 };
        int left = Math.Max(Dpi(73), captions.Max(c => c.GetPreferredSize(System.Drawing.Size.Empty).Width) + Dpi(18));
        for (int i = 0; i < fields.Length; i++)
        {
            fields[i].Left = left;
            captions[i].Left = Math.Max(Dpi(4), left - captions[i].Width - Dpi(6));
        }
        label4.Top = Math.Max(Dpi(22), txtWalkscript.Top - label4.Height - Dpi(4));
        label7.Left = numBerzerkMonsterAmount.Right + Dpi(6);
        btnGetCurrent.Width = Dpi(83);
        buttonSelectTrainingArea.Left = btnGetCurrent.Right + Dpi(5);
        _buttonSelectAreaByMonster.Width = Dpi(24);
        _buttonSelectAreaByMonster.Left = buttonSelectTrainingArea.Right + Dpi(5);
        checkAllowNpcTeleports.Text=LanguageManager.GetLangBySpecificKey("FunSro.Training","Navigation.AllowNpcTeleports","Allow NPC teleport");
        _npcTeleportBudgetCaption.Text=LanguageManager.GetLangBySpecificKey("FunSro.Training","Navigation.FeeLimit","Fee limit (gold)");
        comboReverseDestination.Refresh();
    }

    /// <summary>
    ///     Adds the auto-route / skip-town / reverse-destination controls to the walkback group.
    ///     They are created in code so the designer file stays untouched.
    /// </summary>
    private void InitializeReturnOptions()
    {
        groupBoxWalkback.Size = DpiSize(478, 178);
        groupBoxBerserk.Location = DpiPoint(262, 202);
        groupBoxAdvanced.Location = DpiPoint(262, 358);

        checkAutoRoute = new CheckBox
        {
            Name = "checkAutoRoute",
            Text = "Auto route (NavMesh)",
            AutoSize = true,
            Depth = 0,
            Location = DpiPoint(18, 112),
        };
        checkAutoRoute.CheckedChanged += settings_CheckedChanged;

        checkSkipTownNpcs = new CheckBox
        {
            Name = "checkSkipTownNpcs",
            Text = "Skip town NPCs",
            AutoSize = true,
            Depth = 0,
            Location = DpiPoint(258, 112),
        };
        checkSkipTownNpcs.CheckedChanged += settings_CheckedChanged;

        comboReverseDestination = new ComboBox
        {
            Name = "comboReverseDestination",
            DropDownStyle = ComboBoxStyle.DropDownList,
            Location = DpiPoint(18, 148),
            Size = DpiSize(220, 24),
        };
        comboReverseDestination.FormattingEnabled = true;
        comboReverseDestination.Format += (_, e) =>
        {
            if (e.ListItem as string == "Last death position") e.Value = LanguageManager.GetLangBySpecificKey("FunSro.Training", "ReturnDestination.Death", "Last death position");
            if (e.ListItem as string == "Last recall position") e.Value = LanguageManager.GetLangBySpecificKey("FunSro.Training", "ReturnDestination.Recall", "Last recall position");
        };
        comboReverseDestination.Items.AddRange(
            new object[] { "Last death position", "Last recall position" }
        );
        comboReverseDestination.SelectedIndexChanged += (_, _) =>
        {
            if (!_settingsLoaded || comboReverseDestination.SelectedIndex < 0)
                return;

            PlayerConfig.Set("FunSro.Training.comboReverseDestination", comboReverseDestination.SelectedIndex);
        };

        checkBoxUseReverse.CheckedChanged += (_, _) =>
        {
            comboReverseDestination.Enabled = checkBoxUseReverse.Checked;
        };
        // Preserve the original serialized key. Reverse and NavMesh fallback are independent choices.
        checkBoxUseReverse.Visible = true;

        groupBoxWalkback.Controls.Add(checkAutoRoute);
        groupBoxWalkback.Controls.Add(checkSkipTownNpcs);
        groupBoxWalkback.Controls.Add(comboReverseDestination);
        var returnOptions = new System.Windows.Forms.FlowLayoutPanel
        {
            Name = "returnOptions", Location = DpiPoint(18, 78),
            Size = DpiSize(442, 64), WrapContents = true,
            Anchor = AnchorStyles.Left | AnchorStyles.Top | AnchorStyles.Right,
        };
        foreach (var option in new[] { checkUseMount, checkCastBuffs, checkUseSpeedDrug, checkBoxUseReverse, checkAutoRoute, checkSkipTownNpcs })
        {
            option.AutoSize = true;
            option.Margin = new Padding(Dpi(3), Dpi(1), Dpi(9), Dpi(1));
            returnOptions.Controls.Add(option);
        }
        checkAllowNpcTeleports=new CheckBox{Name="checkAllowNpcTeleports",Text="Allow NPC teleport",AutoSize=true};
        checkAllowNpcTeleports.CheckedChanged+=settings_CheckedChanged;
        npcTeleportBudget=new System.Windows.Forms.NumericUpDown{Name="npcTeleportFeeBudget",Minimum=0,Maximum=100000000,Increment=1000,Width=Dpi(90),ThousandsSeparator=true};
        npcTeleportBudget.ValueChanged+=(_,_)=>{if(_settingsLoaded)PlayerConfig.Set("FunSro.Training.NpcTeleportFeeBudget",(int)npcTeleportBudget.Value);};
        // Keep the original walkback layout; advanced native-gate settings are
        // available from the existing Automatic route option's context menu.
        var navigationMenu=new System.Windows.Forms.ContextMenuStrip(components);
        navigationMenu.Items.Add(new ToolStripControlHost(checkAllowNpcTeleports));
        _npcTeleportBudgetCaption=new ToolStripLabel("Fee limit (gold)");
        navigationMenu.Items.Add(_npcTeleportBudgetCaption);
        navigationMenu.Items.Add(new ToolStripControlHost(npcTeleportBudget));
        checkAutoRoute.ContextMenuStrip=navigationMenu;
        groupBoxWalkback.Controls.Add(returnOptions);

        _buttonSelectAreaByMonster = new SDUI.Controls.Button
        {
            Name = "buttonSelectAreaByMonster",
            Text = "M",
            Location = DpiPoint(207, 139),
            Size = DpiSize(24, 24),
        };
        _buttonSelectAreaByMonster.Click += buttonSelectAreaByMonster_Click;
        groupBoxArea.Controls.Add(_buttonSelectAreaByMonster);
    }

    /// <summary>
    ///     Opens the monster-spawn catalog and applies the selected spawn as training area.
    /// </summary>
    private void buttonSelectAreaByMonster_Click(object sender, EventArgs e)
    {
        using var dialog = new MonsterSpawnSelectionDialog();

        if (dialog.ShowDialog(this) != DialogResult.OK || dialog.SelectedSpawn == null)
            return;

        var spawn = dialog.SelectedSpawn;

        PlayerConfig.Set("FunSro.Area.Region", (Region)spawn.Position.Region);
        PlayerConfig.Set("FunSro.Area.X", spawn.Position.XOffset);
        PlayerConfig.Set("FunSro.Area.Y", spawn.Position.YOffset);
        PlayerConfig.Set("FunSro.Area.Z", spawn.Position.ZOffset);
        PlayerConfig.Set("FunSro.AutoRoute.MonsterCode", spawn.CodeName);
        PlayerConfig.Set("FunSro.AutoRoute.MonsterCamp", spawn.Camp);

        EventManager.FireEvent("OnSetTrainingArea");
    }

    /// <summary>
    ///     Subscribes the events.
    /// </summary>
    private void SubscribeEvents()
    {
        EventManager.SubscribeEvent("OnLoadCharacter", OnLoadCharacter);
        EventManager.SubscribeEvent("OnSetTrainingArea", OnSetTrainingArea);
        EventManager.SubscribeEvent("OnSaveScript", new Action<int, string>(OnSaveScript));
    }

    /// <summary>
    ///     Loads the settings.
    /// </summary>
    private void LoadSettings()
    {
        const string key = "FunSro.Training.";

        foreach (var checkbox in groupBoxAdvanced.Controls.OfType<CheckBox>())
            checkbox.Checked = PlayerConfig.Get(key + checkbox.Name, checkbox.Checked);

        foreach (var checkbox in groupBoxBerserk.Controls.OfType<CheckBox>())
            checkbox.Checked = PlayerConfig.Get(key + checkbox.Name, checkbox.Checked);

        foreach (var num in groupBoxBerserk.Controls.OfType<NumUpDown>())
            num.Value = PlayerConfig.Get(key + num.Name, num.Value);

        foreach (var checkbox in ReturnCheckboxes())
            checkbox.Checked = PlayerConfig.Get(key + checkbox.Name,
                checkbox == checkUseMount || checkbox == checkCastBuffs || checkbox == checkUseSpeedDrug);

        npcTeleportBudget.Value=Math.Clamp(PlayerConfig.Get("FunSro.Training.NpcTeleportFeeBudget",0),0,100000000);
        comboReverseDestination.Enabled = checkBoxUseReverse.Checked;

        radioCenter.Checked = PlayerConfig.Get(key + radioCenter.Name, false);
        radioWalkAround.Checked = PlayerConfig.Get(key + radioWalkAround.Name, true);

        comboReverseDestination.SelectedIndex = Math.Clamp(
            PlayerConfig.Get<int>("FunSro.Training.comboReverseDestination", 0),
            0,
            1
        );

        LoadAvoidance();
    }

    /// <summary>
    ///     Saves the settings.
    /// </summary>
    private void ApplySettings()
    {
        const string key = "FunSro.Training.";

        foreach (var checkbox in groupBoxAdvanced.Controls.OfType<CheckBox>())
            PlayerConfig.Set(key + checkbox.Name, checkbox.Checked);

        foreach (var checkbox in groupBoxBerserk.Controls.OfType<CheckBox>())
            PlayerConfig.Set(key + checkbox.Name, checkbox.Checked);

        foreach (var num in groupBoxBerserk.Controls.OfType<NumUpDown>())
            PlayerConfig.Set(key + num.Name, num.Value);

        foreach (var checkbox in ReturnCheckboxes())
            PlayerConfig.Set(key + checkbox.Name, checkbox.Checked);

        PlayerConfig.Set(key + radioCenter.Name, radioCenter.Checked);
        PlayerConfig.Set(key + radioWalkAround.Name, radioWalkAround.Checked);
    }

    /// <summary>
    ///     Handles the CheckedChanged event of the settings control.
    /// </summary>
    /// <param name="sender">The source of the event.</param>
    /// <param name="e">The <see cref="EventArgs" /> instance containing the event data.</param>
    private void settings_CheckedChanged(object sender, EventArgs e)
    {
        if (_settingsLoaded)
            ApplySettings();
    }

    private IEnumerable<CheckBox> ReturnCheckboxes() =>
        groupBoxWalkback.Controls["returnOptions"].Controls.OfType<CheckBox>().Concat(new[]{checkAllowNpcTeleports});

    /// <summary>
    ///     Handles the ValueChanged event of the numSettings control.
    /// </summary>
    /// <param name="sender">The source of the event.</param>
    /// <param name="e">The <see cref="EventArgs" /> instance containing the event data.</param>
    private void numSettings_ValueChanged(object sender, EventArgs e)
    {
        if (_settingsLoaded)
            ApplySettings();
    }

    /// <summary>
    ///     Called when the script recorder saves a script.
    /// </summary>
    /// <param name="ownerId"></param>
    /// <param name="path"></param>
    private void OnSaveScript(int ownerId, string path)
    {
        if (IsDisposed || Disposing)
            return;

        if (ownerId != ScriptRecorderOwnerId)
            return;

        txtWalkscript.Text = path;
        PlayerConfig.Set("FunSro.Walkback.File", txtWalkscript.Text);
    }

    /// <summary>
    ///     Called when the training area has been set to a certain location. Will append a new script command "area" and
    ///     update the UI.
    /// </summary>
    private void OnSetTrainingArea()
    {
        if (IsDisposed || Disposing)
            return;

        var area = ConfiguredArea();
        DisplayArea(area);

        EventManager.FireEvent("AppendScriptCommand", area.GetScriptLine());
    }

    /// <summary>
    ///     Saves the avoidance.
    /// </summary>
    private void SaveAvoidance()
    {
        var avoid = new List<MonsterRarity>();
        var prefer = new List<MonsterRarity>();
        var berserk = new List<MonsterRarity>();
        foreach (ListViewItem item in lvAvoidance.Items)
            if (item.Group == lvAvoidance.Groups["grpAvoid"])
                avoid.Add((MonsterRarity)item.Tag);
            else if (item.Group == lvAvoidance.Groups["grpPrefer"])
                prefer.Add((MonsterRarity)item.Tag);
            else if (item.Group == lvAvoidance.Groups["grpBerserk"])
                berserk.Add((MonsterRarity)item.Tag);

        PlayerConfig.SetArray("FunSro.Avoidance.Avoid", avoid);
        PlayerConfig.SetArray("FunSro.Avoidance.Prefer", prefer);
        PlayerConfig.SetArray("FunSro.Avoidance.Berserk", berserk);
    }

    /// <summary>
    ///     Loads the avoidance.
    /// </summary>
    private void LoadAvoidance()
    {
        var prefer = PlayerConfig.GetEnums<MonsterRarity>("FunSro.Avoidance.Prefer").ToLookup(p => "Prefer", p => p);
        var avoid = PlayerConfig.GetEnums<MonsterRarity>("FunSro.Avoidance.Avoid").ToLookup(p => "Avoid", p => p);
        var berserk = PlayerConfig.GetEnums<MonsterRarity>("FunSro.Avoidance.Berserk").ToLookup(p => "Berserk", p => p);

        foreach (var group in avoid.Union(prefer).Union(berserk))
            foreach (var item in group)
            {
                var listViewItem = lvAvoidance
                    .Items.Cast<ListViewItem>()
                    .FirstOrDefault(p => ((MonsterRarity)p.Tag & item) == item);
                if (listViewItem == null)
                    continue;

                listViewItem.Group = lvAvoidance.Groups[$"grp{group.Key}"];
            }
    }

    /// <summary>
    ///     Handles the Click event of the btnGetCurrent control.
    /// </summary>
    /// <param name="sender">The source of the event.</param>
    /// <param name="e">The <see cref="EventArgs" /> instance containing the event data.</param>
    private void btnGetCurrent_Click(object sender, EventArgs e)
    {
        var pos = Game.Player.Position;

        PlayerConfig.Set("FunSro.Area.Region", pos.Region);
        PlayerConfig.Set("FunSro.Area.X", pos.XOffset);
        PlayerConfig.Set("FunSro.Area.Y", pos.YOffset);
        PlayerConfig.Set("FunSro.Area.Z", pos.ZOffset);

        EventManager.FireEvent("OnSetTrainingArea");
    }

    /// <summary>
    ///     Handles the TextChanged event of the txtXCoord control.
    /// </summary>
    /// <param name="sender">The source of the event.</param>
    /// <param name="e">The <see cref="EventArgs" /> instance containing the event data.</param>
    private void txtXCoord_TextChanged(object sender, EventArgs e)
    {
        if (!float.TryParse(txtXCoord.Text, out var result))
            return;
    }

    /// <summary>
    ///     Handles the TextChanged event of the txtYCoord control.
    /// </summary>
    /// <param name="sender">The source of the event.</param>
    /// <param name="e">The <see cref="EventArgs" /> instance containing the event data.</param>
    private void txtYCoord_TextChanged(object sender, EventArgs e)
    {
        if (!float.TryParse(txtYCoord.Text, out var result))
            return;
    }

    /// <summary>
    ///     Handles the TextChanged event of the txtRadius control.
    /// </summary>
    /// <param name="sender">The source of the event.</param>
    /// <param name="e">The <see cref="EventArgs" /> instance containing the event data.</param>
    private void txtRadius_TextChanged(object sender, EventArgs e)
    {
        if (!_settingsLoaded) return;
        if (!int.TryParse(txtRadius.Text, out var result))
            return;

        PlayerConfig.Set("FunSro.Area.Radius", result);
    }

    /// <summary>
    ///     Handles the TextChanged event of the txtRegion control.
    /// </summary>
    /// <param name="sender">The source of the event.</param>
    /// <param name="e">The <see cref="EventArgs" /> instance containing the event data.</param>
    private void txtRegion_TextChanged(object sender, EventArgs e)
    {
        if (!ushort.TryParse(txtRegion.Text, out ushort result))
            return;
    }

    /// <summary>
    ///     Handles the Click event of the btnApplyArea control.
    /// </summary>
    /// <param name="sender">The source of the event.</param>
    /// <param name="e">The <see cref="EventArgs" /> instance containing the event data.</param>
    private void btnApplyArea_Click(object sender, EventArgs e)
    {
        if (
            !float.TryParse(txtYCoord.Text, out var y)
            || !float.TryParse(txtXCoord.Text, out var x)
            || !ushort.TryParse(txtRegion.Text, out ushort region)
        )
        {
            Log.Warn("[Training area] Check that the X, Y, and Region coordinates have been entered correctly.");
            return;
        }

        var area = Kernel.Bot.Botbase.Area;
        Position pos = new(x, y, region);

        PlayerConfig.Set("FunSro.Area.Region", pos.Region);
        PlayerConfig.Set("FunSro.Area.X", pos.XOffset);
        PlayerConfig.Set("FunSro.Area.Y", pos.YOffset);
        PlayerConfig.Set("FunSro.Area.Z", pos.ZOffset);

        Log.Notify(
            "[Training area] New training area coordinates set. "
                + $"X: {pos.XOffset}, Y: {pos.YOffset}, Z: {pos.ZOffset}, Region: {pos.Region}"
        );
        EventManager.FireEvent("OnSetTrainingArea");
    }

    /// <summary>
    ///     Handles the Click event of the btnBrowse control.
    /// </summary>
    /// <param name="sender">The source of the event.</param>
    /// <param name="e">The <see cref="EventArgs" /> instance containing the event data.</param>
    private void btnBrowse_Click(object sender, EventArgs e)
    {
        var diag = new OpenFileDialog
        {
            Filter = @"FunSro Bot script (*.rbs)|*.rbs",
            Title = @"Browse for a walkback script",
        };

        if (diag.ShowDialog() != DialogResult.OK)
            return;

        txtWalkscript.Text = diag.FileName;
        PlayerConfig.Set("FunSro.Walkback.File", txtWalkscript.Text);
        btnRemove.Visible = true;
    }

    /// <summary>
    ///     Handles the Click event of the btnAvoid control.
    /// </summary>
    /// <param name="sender">The source of the event.</param>
    /// <param name="e">The <see cref="System.EventArgs" /> instance containing the event data.</param>
    private void btnAvoid_Click(object sender, EventArgs e)
    {
        if (lvAvoidance.SelectedItems.Count <= 0)
            return;

        foreach (ListViewItem item in lvAvoidance.SelectedItems)
            item.Group = lvAvoidance.Groups["grpAvoid"];

        SaveAvoidance();
    }

    /// <summary>
    ///     Handles the Click event of the btnPrefer control.
    /// </summary>
    /// <param name="sender">The source of the event.</param>
    /// <param name="e">The <see cref="EventArgs" /> instance containing the event data.</param>
    private void btnPrefer_Click(object sender, EventArgs e)
    {
        if (lvAvoidance.SelectedItems.Count <= 0)
            return;
        foreach (ListViewItem item in lvAvoidance.SelectedItems)
            item.Group = lvAvoidance.Groups["grpPrefer"];

        SaveAvoidance();
    }

    /// <summary>
    ///     Handles the Click event of the btnBerserk control.
    /// </summary>
    /// <param name="sender">The source of the event.</param>
    /// <param name="e">The <see cref="EventArgs" /> instance containing the event data.</param>
    private void btnBerserk_Click(object sender, EventArgs e)
    {
        if (lvAvoidance.SelectedItems.Count <= 0)
            return;
        foreach (ListViewItem item in lvAvoidance.SelectedItems)
            item.Group = lvAvoidance.Groups["grpBerserk"];

        SaveAvoidance();
    }

    /// <summary>
    ///     Handles the Click event of the btnNoCustomBehavior control.
    /// </summary>
    /// <param name="sender">The source of the event.</param>
    /// <param name="e">The <see cref="EventArgs" /> instance containing the event data.</param>
    private void btnNoCustomBehavior_Click(object sender, EventArgs e)
    {
        if (lvAvoidance.SelectedItems.Count <= 0)
            return;
        foreach (ListViewItem item in lvAvoidance.SelectedItems)
            item.Group = lvAvoidance.Groups["grpNone"];

        SaveAvoidance();
    }

    private void timerGrabByAbilityPet_Tick(object sender, EventArgs e)
    {
        if (Kernel.Bot.Running || !Game.Ready || Game.Player == null)
            return;

        var lootConfig = Bundles.Loot.Config;
        if (lootConfig == null)
            return;

        if (lootConfig.UseAbilityPet && Game.Player.HasActiveAbilityPet && !PickupManager.RunningAbilityPetPickup)
            PickupManager.RunAbilityPet(Game.Player.Position);
    }

    /// <summary>
    /// </summary>
    private void OnLoadCharacter()
    {
        if (IsDisposed || Disposing)
            return;

        _settingsLoaded = false;
        try
        {
            DisplayArea(ConfiguredArea());
            txtWalkscript.Text = PlayerConfig.Get<string>("FunSro.Walkback.File");
            btnRemove.Visible = !string.IsNullOrEmpty(txtWalkscript.Text);
            LoadSettings();
        }
        finally { _settingsLoaded = true; }
    }

    private static Area ConfiguredArea() => new()
    {
        Position = new Position(PlayerConfig.Get<ushort>("FunSro.Area.Region"),
            PlayerConfig.Get<float>("FunSro.Area.X"), PlayerConfig.Get<float>("FunSro.Area.Y"),
            PlayerConfig.Get<float>("FunSro.Area.Z")),
        Radius = Math.Clamp(PlayerConfig.Get("FunSro.Area.Radius", 50), 5, 100),
    };

    private void DisplayArea(Area area)
    {
        var loaded = _settingsLoaded;
        _settingsLoaded = false;
        try
        {
            txtXCoord.Text = area.Position.X.ToString("0.0");
            txtYCoord.Text = area.Position.Y.ToString("0.0");
            txtRadius.Text = area.Radius.ToString();
            txtRegion.Text = area.Position.Region.Id.ToString();
        }
        finally { _settingsLoaded = loaded; }
    }

    private void buttonSelectTrainingArea_Click(object sender, EventArgs e)
    {
        var trainingArea = new TrainingAreasDialog();
        if (trainingArea.ShowDialog(this) == DialogResult.OK)
            EventManager.FireEvent("OnSetTrainingArea");
    }

    private void linkAttackWeakerMobsHelp_LinkClicked(object sender, LinkLabelLinkClickedEventArgs e)
    {
        MessageBox.Show(
            "If the player is under attack by a monster that is set to be avoided the bot will counter attack weaker mobs that are currently attacking the player first before targeting the avoided monster again. The bot will only kill weaker monsters that are attacking the player and won't start to pull new mobs to the battle.",
            "Attack weaker mobs first",
            MessageBoxButtons.OK,
            MessageBoxIcon.Question
        );
    }

    private void linkRecord_LinkClicked(object sender, LinkLabelLinkClickedEventArgs e)
    {
        EventManager.FireEvent("OnShowScriptRecorder", ScriptRecorderOwnerId, true);
    }

    private void Main_Load(object sender, EventArgs e)
    {
        _settingsLoaded = false;
        LoadSettings();
        _settingsLoaded = true;
    }

    private void btnRemove_Click(object sender, EventArgs e)
    {
        txtWalkscript.Text = string.Empty;
        PlayerConfig.Set("FunSro.Walkback.File", txtWalkscript.Text);
        btnRemove.Visible = false;
    }
}
