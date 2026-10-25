using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Windows.Forms;
using TNBot.Core;
using TNBot.Core.Components;
using TNBot.Core.Event;
using TNBot.Core.Objects;
using TNBot.Training.Bundle;
using TNBot.Training.Views.Dialogs;
using SDUI.Controls;
using CheckBox = SDUI.Controls.CheckBox;
using ComboBox = System.Windows.Forms.ComboBox;

namespace TNBot.Training.Views;

[ToolboxItem(false)]
public partial class Main : DoubleBufferedControl
{
    private const int ScriptRecorderOwnerId = 2000;

    #region Fields

    private bool _settingsLoaded;
    private CheckBox checkAutoRoute;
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

    /// <summary>
    ///     Adds the auto-route / skip-town / reverse-destination controls to the walkback group.
    ///     They are created in code so the designer file stays untouched.
    /// </summary>
    private void InitializeReturnOptions()
    {
        groupBoxWalkback.Size = new System.Drawing.Size(478, 156);
        groupBoxBerserk.Location = new System.Drawing.Point(262, 180);
        groupBoxAdvanced.Location = new System.Drawing.Point(262, 336);

        checkAutoRoute = new CheckBox
        {
            Name = "checkAutoRoute",
            Text = "Auto route (NavMesh)",
            AutoSize = true,
            Depth = 0,
            Location = new System.Drawing.Point(18, 112),
        };
        checkAutoRoute.CheckedChanged += settings_CheckedChanged;

        checkSkipTownNpcs = new CheckBox
        {
            Name = "checkSkipTownNpcs",
            Text = "Skip town NPCs",
            AutoSize = true,
            Depth = 0,
            Location = new System.Drawing.Point(258, 112),
        };
        checkSkipTownNpcs.CheckedChanged += settings_CheckedChanged;

        comboReverseDestination = new ComboBox
        {
            Name = "comboReverseDestination",
            DropDownStyle = ComboBoxStyle.DropDownList,
            Location = new System.Drawing.Point(18, 132),
            Size = new System.Drawing.Size(220, 24),
        };
        comboReverseDestination.Items.AddRange(
            new object[] { "Last death position", "Last recall position" }
        );
        comboReverseDestination.SelectedIndexChanged += (_, _) =>
        {
            if (!_settingsLoaded || comboReverseDestination.SelectedIndex < 0)
                return;

            PlayerConfig.Set("TNBot.Training.comboReverseDestination", comboReverseDestination.SelectedIndex);
        };

        groupBoxWalkback.Controls.Add(checkAutoRoute);
        groupBoxWalkback.Controls.Add(checkSkipTownNpcs);
        groupBoxWalkback.Controls.Add(comboReverseDestination);

        _buttonSelectAreaByMonster = new SDUI.Controls.Button
        {
            Name = "buttonSelectAreaByMonster",
            Text = "M",
            Location = new System.Drawing.Point(207, 139),
            Size = new System.Drawing.Size(24, 24),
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

        PlayerConfig.Set("TNBot.Area.Region", (Region)spawn.Position.Region);
        PlayerConfig.Set("TNBot.Area.X", spawn.Position.XOffset);
        PlayerConfig.Set("TNBot.Area.Y", spawn.Position.YOffset);
        PlayerConfig.Set("TNBot.Area.Z", spawn.Position.ZOffset);
        PlayerConfig.Set("TNBot.AutoRoute.MonsterCode", spawn.CodeName);
        PlayerConfig.Set("TNBot.AutoRoute.MonsterCamp", spawn.Camp);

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
        const string key = "TNBot.Training.";

        foreach (var checkbox in groupBoxAdvanced.Controls.OfType<CheckBox>())
            checkbox.Checked = PlayerConfig.Get(key + checkbox.Name, checkbox.Checked);

        foreach (var checkbox in groupBoxBerserk.Controls.OfType<CheckBox>())
            checkbox.Checked = PlayerConfig.Get(key + checkbox.Name, checkbox.Checked);

        foreach (var num in groupBoxBerserk.Controls.OfType<NumUpDown>())
            num.Value = PlayerConfig.Get(key + num.Name, num.Value);

        foreach (var checkbox in groupBoxWalkback.Controls.OfType<CheckBox>())
            checkbox.Checked = PlayerConfig.Get(key + checkbox.Name, checkbox.Checked);

        radioCenter.Checked = PlayerConfig.Get(key + radioCenter.Name, false);
        radioWalkAround.Checked = PlayerConfig.Get(key + radioWalkAround.Name, true);

        comboReverseDestination.SelectedIndex = Math.Clamp(
            PlayerConfig.Get<int>("TNBot.Training.comboReverseDestination", 0),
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
        const string key = "TNBot.Training.";

        foreach (var checkbox in groupBoxAdvanced.Controls.OfType<CheckBox>())
            PlayerConfig.Set(key + checkbox.Name, checkbox.Checked);

        foreach (var checkbox in groupBoxBerserk.Controls.OfType<CheckBox>())
            PlayerConfig.Set(key + checkbox.Name, checkbox.Checked);

        foreach (var num in groupBoxBerserk.Controls.OfType<NumUpDown>())
            PlayerConfig.Set(key + num.Name, num.Value);

        foreach (var checkbox in groupBoxWalkback.Controls.OfType<CheckBox>())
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
        PlayerConfig.Set("TNBot.Walkback.File", txtWalkscript.Text);
    }

    /// <summary>
    ///     Called when the training area has been set to a certain location. Will append a new script command "area" and
    ///     update the UI.
    /// </summary>
    private void OnSetTrainingArea()
    {
        if (IsDisposed || Disposing)
            return;

        var area = Kernel.Bot.Botbase.Area;

        txtXCoord.Text = area.Position.X.ToString("0.0");
        txtYCoord.Text = area.Position.Y.ToString("0.0");
        txtRadius.Text = area.Radius.ToString();
        txtRegion.Text = area.Position.Region.Id.ToString();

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

        PlayerConfig.SetArray("TNBot.Avoidance.Avoid", avoid);
        PlayerConfig.SetArray("TNBot.Avoidance.Prefer", prefer);
        PlayerConfig.SetArray("TNBot.Avoidance.Berserk", berserk);
    }

    /// <summary>
    ///     Loads the avoidance.
    /// </summary>
    private void LoadAvoidance()
    {
        var prefer = PlayerConfig.GetEnums<MonsterRarity>("TNBot.Avoidance.Prefer").ToLookup(p => "Prefer", p => p);
        var avoid = PlayerConfig.GetEnums<MonsterRarity>("TNBot.Avoidance.Avoid").ToLookup(p => "Avoid", p => p);
        var berserk = PlayerConfig.GetEnums<MonsterRarity>("TNBot.Avoidance.Berserk").ToLookup(p => "Berserk", p => p);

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

        PlayerConfig.Set("TNBot.Area.Region", pos.Region);
        PlayerConfig.Set("TNBot.Area.X", pos.XOffset);
        PlayerConfig.Set("TNBot.Area.Y", pos.YOffset);
        PlayerConfig.Set("TNBot.Area.Z", pos.ZOffset);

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
        if (!int.TryParse(txtRadius.Text, out var result))
            return;

        PlayerConfig.Set("TNBot.Area.Radius", result);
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

        PlayerConfig.Set("TNBot.Area.Region", pos.Region);
        PlayerConfig.Set("TNBot.Area.X", pos.XOffset);
        PlayerConfig.Set("TNBot.Area.Y", pos.YOffset);
        PlayerConfig.Set("TNBot.Area.Z", pos.ZOffset);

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
            Filter = @"TNBot Bot script (*.rbs)|*.rbs",
            Title = @"Browse for a walkback script",
        };

        if (diag.ShowDialog() != DialogResult.OK)
            return;

        txtWalkscript.Text = diag.FileName;
        PlayerConfig.Set("TNBot.Walkback.File", txtWalkscript.Text);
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

        var area = Kernel.Bot.Botbase.Area;
        //Training Area
        txtXCoord.Text = area.Position.X.ToString("0.0");
        txtYCoord.Text = area.Position.Y.ToString("0.0");
        txtRadius.Text = area.Radius.ToString();
        txtRegion.Text = area.Position.Region.Id.ToString();
        //Walkback
        txtWalkscript.Text = PlayerConfig.Get<string>("TNBot.Walkback.File");
        btnRemove.Visible = !string.IsNullOrEmpty(txtWalkscript.Text);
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
        PlayerConfig.Set("TNBot.Walkback.File", txtWalkscript.Text);
        btnRemove.Visible = false;
    }
}
