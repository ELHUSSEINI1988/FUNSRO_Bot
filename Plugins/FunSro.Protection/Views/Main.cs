using System;
using System.ComponentModel;
using System.Linq;
using System.Threading.Tasks;
using FunSro.Core;
using FunSro.Core.Event;
using FunSro.Core.Objects.Skill;
using FunSro.Protection.Components.Player;
using SDUI.Controls;
using CheckBox = SDUI.Controls.CheckBox;

namespace FunSro.Protection.Views;

[ToolboxItem(false)]
public partial class Main : DoubleBufferedControl
{
    public Main()
    {
        InitializeComponent();
        InitializeFatigueActionControls();
        InitializeRightColumnLayout();
        SubscribeEvents();
    }

    /// <summary>
    ///     Builds the "when training time is over" settings block. The controls are created in code
    ///     so the designer file stays untouched. The location is assigned by
    ///     <see cref="LayoutRightColumn" />, the group is the middle entry of the right column.
    /// </summary>
    private void InitializeFatigueActionControls()
    {
        groupFatigueAction = new SDUI.Controls.GroupBox
        {
            Name = "groupFatigueAction",
            Text = "When time ends (black fatigue)",
            // Placeholder only, LayoutRightColumn assigns the real position. Never give this control an
            // Anchor: it is created at a size that does not fit the view (599 + 330 = 929px inside a
            // 776px wide view), so a right/bottom anchor computes a *negative* margin and drags the
            // group outside the view, where it is clipped.
            Location = new System.Drawing.Point(479, 302),
            Size = new System.Drawing.Size(264, 122),
            BackColor = System.Drawing.Color.Transparent,
            Padding = new System.Windows.Forms.Padding(3, 10, 3, 3),
            Radius = 10,
            ShadowDepth = 4,
            TabIndex = 19,
            TabStop = false,
        };

        checkStopOnFatigueBlack = new CheckBox
        {
            Name = "checkStopOnFatigueBlack",
            Text = "Stop bot and return to town",
            AutoSize = true,
            BackColor = System.Drawing.Color.Transparent,
            Depth = 0,
            Margin = new System.Windows.Forms.Padding(0),
            Location = new System.Drawing.Point(12, 26),
            TabIndex = 0,
            UseVisualStyleBackColor = false,
        };
        checkStopOnFatigueBlack.CheckedChanged += FatigueAction_CheckedChanged;

        checkSwitchConfigurationOnFatigueBlack = new CheckBox
        {
            Name = "checkSwitchConfigurationOnFatigueBlack",
            Text = "Switch to configuration",
            AutoSize = true,
            BackColor = System.Drawing.Color.Transparent,
            Depth = 0,
            Margin = new System.Windows.Forms.Padding(0),
            Location = new System.Drawing.Point(12, 58),
            TabIndex = 1,
            UseVisualStyleBackColor = false,
        };
        checkSwitchConfigurationOnFatigueBlack.CheckedChanged += FatigueAction_CheckedChanged;

        comboFatigueBlackTargetConfiguration = new SDUI.Controls.ComboBox
        {
            Name = "comboFatigueBlackTargetConfiguration",
            Location = new System.Drawing.Point(12, 92),
            Size = new System.Drawing.Size(240, 26),
            DropDownStyle = System.Windows.Forms.ComboBoxStyle.DropDownList,
            Radius = 5,
            ShadowDepth = 4F,
            TabIndex = 2,
        };
        comboFatigueBlackTargetConfiguration.SelectionChangeCommitted += ComboFatigueBlackTargetConfiguration_SelectionChangeCommitted;

        groupFatigueAction.Controls.Add(checkStopOnFatigueBlack);
        groupFatigueAction.Controls.Add(checkSwitchConfigurationOnFatigueBlack);
        groupFatigueAction.Controls.Add(comboFatigueBlackTargetConfiguration);

        // Controls.Add appends to the end of the collection and the last entry is the *back* of the
        // z-order, so this group is painted behind everything added by InitializeComponent. That is why
        // it must not overlap any other group.
        Controls.Add(groupFatigueAction);
    }

    /// <summary>
    ///     Replaces the designer anchors of the right column with a manual vertical stack.
    ///     <para>
    ///         The designer assumes a 776x497 view, but at runtime the view is docked into a tab page
    ///         (about 1090x452 with the default window size, and variable in both directions). The
    ///         bottom anchor of "Stat points" therefore drags it upward into "Back to town", and an
    ///         anchor with a negative margin pushes a group outside the client area. Stacking the
    ///         groups in code keeps them aligned and never overlapping, and the auto scroll makes the
    ///         whole column reachable when the window is shorter than the view content.
    ///     </para>
    /// </summary>
    private void InitializeRightColumnLayout()
    {
        groupBackTown.Anchor = System.Windows.Forms.AnchorStyles.Top | System.Windows.Forms.AnchorStyles.Left;
        groupStatPoints.Anchor = System.Windows.Forms.AnchorStyles.Top | System.Windows.Forms.AnchorStyles.Left;

        AutoScroll = true;
    }

    /// <inheritdoc />
    protected override void OnLayout(System.Windows.Forms.LayoutEventArgs levent)
    {
        base.OnLayout(levent);

        LayoutRightColumn();
    }

    /// <summary>
    ///     Left-aligned stack of the right column: "Back to town", "when time ends", "Stat points".
    /// </summary>
    private void LayoutRightColumn()
    {
        if (_layingOutRightColumn || groupBackTown == null || groupStatPoints == null || groupFatigueAction == null)
            return;

        _layingOutRightColumn = true;

        try
        {
            var left = Math.Max(
                RightColumnMinLeft,
                ClientSize.Width - RightColumnRightMargin - groupBackTown.Width
            );

            groupBackTown.Left = left;

            groupFatigueAction.Left = left;
            groupFatigueAction.Width = groupBackTown.Width;
            groupFatigueAction.Top = groupBackTown.Bottom + GroupSpacing;

            groupStatPoints.Left = left;
            groupStatPoints.Top = groupFatigueAction.Bottom + GroupSpacing;

            var minSize = new System.Drawing.Size(0, groupStatPoints.Bottom + GroupSpacing + 13);
            if (AutoScrollMinSize != minSize)
                AutoScrollMinSize = minSize;
        }
        finally
        {
            _layingOutRightColumn = false;
        }
    }

    /// <summary>
    ///     Loads the black-fatigue action settings.
    /// </summary>
    private void LoadFatigueActionSettings()
    {
        _fatigueActionLoaded = false;

        checkStopOnFatigueBlack.Checked = PlayerConfig.Get<bool>("FunSro.Protection.checkStopOnFatigueBlack");
        checkSwitchConfigurationOnFatigueBlack.Checked = PlayerConfig.Get<bool>(
            "FunSro.Protection.checkSwitchConfigurationOnFatigueBlack"
        );

        RefreshFatigueConfigurationOptions();
        _fatigueActionLoaded = true;
    }

    /// <summary>
    ///     Saves the black-fatigue action settings.
    /// </summary>
    private void ApplyFatigueActionSettings()
    {
        if (!_fatigueActionLoaded)
            return;

        PlayerConfig.Set("FunSro.Protection.checkStopOnFatigueBlack", checkStopOnFatigueBlack.Checked);
        PlayerConfig.Set(
            "FunSro.Protection.checkSwitchConfigurationOnFatigueBlack",
            checkSwitchConfigurationOnFatigueBlack.Checked
        );
    }

    private void RefreshFatigueConfigurationOptions()
    {
        var selected = PlayerConfig.Get<string>(
            "FunSro.Protection.fatigueBlackTargetConfiguration",
            string.Empty
        );
        var configurations = PlayerConfig
            .GetConfigurations()
            .Where(configuration => configuration != PlayerConfig.DefaultConfiguration)
            .ToList();

        comboFatigueBlackTargetConfiguration.BeginUpdate();
        comboFatigueBlackTargetConfiguration.Items.Clear();

        foreach (var configuration in configurations)
            comboFatigueBlackTargetConfiguration.Items.Add(configuration);

        comboFatigueBlackTargetConfiguration.SelectedItem = configurations.FirstOrDefault(configuration =>
            configuration.Equals(selected, StringComparison.OrdinalIgnoreCase)
        );

        comboFatigueBlackTargetConfiguration.EndUpdate();

        var hasConfigurations = configurations.Count > 0;
        checkSwitchConfigurationOnFatigueBlack.Enabled = hasConfigurations;
        comboFatigueBlackTargetConfiguration.Enabled =
            hasConfigurations && checkSwitchConfigurationOnFatigueBlack.Checked;
    }

    private void FatigueAction_CheckedChanged(object sender, EventArgs e)
    {
        if (_fatigueActionLoaded && !_fatigueActionSyncing)
        {
            _fatigueActionSyncing = true;

            if (sender == checkStopOnFatigueBlack && checkStopOnFatigueBlack.Checked)
                checkSwitchConfigurationOnFatigueBlack.Checked = false;
            else if (sender == checkSwitchConfigurationOnFatigueBlack && checkSwitchConfigurationOnFatigueBlack.Checked)
                checkStopOnFatigueBlack.Checked = false;

            comboFatigueBlackTargetConfiguration.Enabled =
                checkSwitchConfigurationOnFatigueBlack.Checked
                && comboFatigueBlackTargetConfiguration.Items.Count > 0;

            _fatigueActionSyncing = false;
        }

        ApplyFatigueActionSettings();
    }

    private void ComboFatigueBlackTargetConfiguration_SelectionChangeCommitted(object sender, EventArgs e)
    {
        if (comboFatigueBlackTargetConfiguration.SelectedItem is string configuration)
            PlayerConfig.Set("FunSro.Protection.fatigueBlackTargetConfiguration", configuration);
    }

    /// <summary>
    ///     Subscribes the events.
    /// </summary>
    private void SubscribeEvents()
    {
        EventManager.SubscribeEvent("OnLoadCharacter", OnLoadCharacter);

        EventManager.SubscribeEvent("OnSkillLearned", new Action<SkillInfo>(OnSkillLearned));
        EventManager.SubscribeEvent("OnSkillUpgraded", new Action<SkillInfo, SkillInfo>(OnSkillUpgraded));

        EventManager.SubscribeEvent("OnIncreaseStrength", OnIncreaseStat);
        EventManager.SubscribeEvent("OnIncreaseIntelligence", OnIncreaseStat);
    }

    /// <summary>
    ///     Loads the settings.
    /// </summary>
    private void LoadSettings()
    {
        const string key = "FunSro.Protection.";

        foreach (var checkbox in groupHPMP.Controls.OfType<CheckBox>())
            checkbox.Checked = PlayerConfig.Get(key + checkbox.Name, checkbox.Checked);

        foreach (var num in groupHPMP.Controls.OfType<NumUpDown>())
            num.Value = PlayerConfig.Get(key + num.Name, num.Value);

        foreach (var checkbox in groupBadStatus.Controls.OfType<CheckBox>())
            checkbox.Checked = PlayerConfig.Get(key + checkbox.Name, checkbox.Checked);

        foreach (var checkbox in groupPet.Controls.OfType<CheckBox>())
            checkbox.Checked = PlayerConfig.Get(key + checkbox.Name, checkbox.Checked);

        foreach (var num in groupPet.Controls.OfType<NumUpDown>())
            num.Value = PlayerConfig.Get(key + num.Name, num.Value);

        foreach (var checkbox in groupBackTown.Controls.OfType<CheckBox>())
            checkbox.Checked = PlayerConfig.Get(key + checkbox.Name, checkbox.Checked);

        foreach (var num in groupBackTown.Controls.OfType<NumUpDown>())
            num.Value = PlayerConfig.Get(key + num.Name, num.Value);

        foreach (var checkbox in groupStatPoints.Controls.OfType<CheckBox>())
            checkbox.Checked = PlayerConfig.Get(key + checkbox.Name, checkbox.Checked);

        foreach (var num in groupStatPoints.Controls.OfType<NumUpDown>())
            num.Value = PlayerConfig.Get(key + num.Name, num.Value);
    }

    /// <summary>
    ///     Saves the settings.
    /// </summary>
    private void ApplySettings()
    {
        const string key = "FunSro.Protection.";
        foreach (var checkbox in groupHPMP.Controls.OfType<CheckBox>())
            PlayerConfig.Set(key + checkbox.Name, checkbox.Checked);

        foreach (var num in groupHPMP.Controls.OfType<NumUpDown>())
            PlayerConfig.Set(key + num.Name, num.Value);

        foreach (var checkbox in groupBadStatus.Controls.OfType<CheckBox>())
            PlayerConfig.Set(key + checkbox.Name, checkbox.Checked);

        foreach (var checkbox in groupPet.Controls.OfType<CheckBox>())
            PlayerConfig.Set(key + checkbox.Name, checkbox.Checked);

        foreach (var num in groupPet.Controls.OfType<NumUpDown>())
            PlayerConfig.Set(key + num.Name, num.Value);

        foreach (var checkbox in groupBackTown.Controls.OfType<CheckBox>())
            PlayerConfig.Set(key + checkbox.Name, checkbox.Checked);

        foreach (var num in groupBackTown.Controls.OfType<NumUpDown>())
            PlayerConfig.Set(key + num.Name, num.Value);

        foreach (var checkbox in groupStatPoints.Controls.OfType<CheckBox>())
            PlayerConfig.Set(key + checkbox.Name, checkbox.Checked);

        foreach (var num in groupStatPoints.Controls.OfType<NumUpDown>())
            PlayerConfig.Set(key + num.Name, num.Value);

        SkillInfo skill = null;

        skill = comboSkillPlayerHP.SelectedItem as SkillInfo;
        PlayerConfig.Set(key + "HpSkill", skill?.Id);

        skill = comboSkillPlayerMP.SelectedItem as SkillInfo;
        PlayerConfig.Set(key + "MpSkill", skill?.Id);

        skill = comboSkillBadStatus.SelectedItem as SkillInfo;
        PlayerConfig.Set(key + "BadStatusSkill", skill?.Id);

        skill = null;
    }

    /// <summary>
    ///     Refreshes the skills.
    /// </summary>
    private void RefreshSkills()
    {
        _skillSettingsLoaded = false;

        comboSkillBadStatus.Items.Clear();
        comboSkillPlayerHP.Items.Clear();
        comboSkillPlayerMP.Items.Clear();

        foreach (var skill in Game.Player.Skills.KnownSkills)
        {
            if (!skill.Enabled)
                continue;

            if (skill.IsPassive)
                continue;

            if (skill.Record.Target_Required && !skill.Record.TargetGroup_Self)
                continue;

            // TODO: Check is the cure skill?
            var index = comboSkillBadStatus.Items.Add(skill);
            var skillId = PlayerConfig.Get<uint>("FunSro.Protection.BadStatusSkill");
            if (skillId == skill.Id)
                comboSkillBadStatus.SelectedIndex = index;

            // TODO: Check is the hp skill?
            index = comboSkillPlayerHP.Items.Add(skill);
            skillId = PlayerConfig.Get<uint>("FunSro.Protection.HpSkill");
            if (skillId == skill.Id)
                comboSkillPlayerHP.SelectedIndex = index;

            // TODO: Check is the mp skill?
            index = comboSkillPlayerMP.Items.Add(skill);
            skillId = PlayerConfig.Get<uint>("FunSro.Protection.MpSkill");
            if (skillId == skill.Id)
                comboSkillPlayerMP.SelectedIndex = index;
        }

        _skillSettingsLoaded = true;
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
    ///     Handles the SelectedIndexChanged event of the comboSkill control.
    /// </summary>
    /// <param name="sender">The source of the event.</param>
    /// <param name="e">The <see cref="EventArgs" /> instance containing the event data.</param>
    private void comboSkill_SelectedIndexChanged(object sender, EventArgs e)
    {
        if (_skillSettingsLoaded)
            ApplySettings();
    }

    /// <summary>
    ///     Call after skill learned
    /// </summary>
    /// <param name="skill">The learned skill.</param>
    private void OnSkillLearned(SkillInfo skill)
    {
        RefreshSkills();
    }

    /// <summary>
    ///     Call after skill learned
    /// </summary>
    /// <param name="skill">The learned skill.</param>
    private void OnSkillUpgraded(SkillInfo oldSkill, SkillInfo newSkill)
    {
        // TODO: Update old skill ids in config
    }

    /// <summary>
    /// </summary>
    private void OnLoadCharacter()
    {
        RefreshSkills();
        RefreshFatigueConfigurationOptions();
    }

    /// <summary>
    ///     Re-calculates the max points of the Str numeric
    /// </summary>
    /// <param name="sender"></param>
    /// <param name="e"></param>
    private void numIncInt_ValueChanged(object sender, EventArgs e)
    {
        numIncStr.Maximum = 3 - numIncInt.Value;

        PlayerConfig.Set("FunSro.Protection.numIncInt", numIncInt.Value);
    }

    /// <summary>
    ///     Re-calculates the max points of the Int numeric
    /// </summary>
    /// <param name="sender"></param>
    /// <param name="e"></param>
    private void numIncStr_ValueChanged(object sender, EventArgs e)
    {
        numIncInt.Maximum = 3 - numIncStr.Value;

        PlayerConfig.Set("FunSro.Protection.numIncStr", numIncStr.Value);
    }

    private void OnIncreaseStat()
    {
        if (Game.Player.StatPoints < numIncInt.Value + numIncStr.Value)
        {
            buttonRun.Text = "Run";

            _statIncreaseRunning = false;
        }
    }

    private void buttonRun_Click(object sender, EventArgs e)
    {
        if (_statIncreaseRunning)
        {
            buttonRun.Text = "Run";

            _statIncreaseRunning = false;

            StatPointsHandler.CancellationRequested = true;

            return;
        }

        StatPointsHandler.CancellationRequested = false;
        var stepSize = numIncInt.Value + numIncStr.Value;

        if (stepSize == 0)
            return;
        //Only run if at least 3 stat points can be increased
        if (Game.Player.StatPoints < stepSize)
            return;

        var availableSteps = Math.Floor(Game.Player.StatPoints / stepSize);

        if (Game.Player.StatPoints == stepSize)
            availableSteps = 1;

        if (availableSteps == 0)
            return;

        Task.Run(() => StatPointsHandler.IncreaseStatPoints((int)availableSteps));

        _statIncreaseRunning = true;

        buttonRun.Text = "Cancel";
    }

    /// <summary>
    ///     Occurs before Main form is displayed.
    /// </summary>
    /// <param name="sender"></param>
    /// <param name="e"></param>
    private void Main_Load(object sender, EventArgs e)
    {
        _settingsLoaded = false;
        LoadSettings();
        LoadFatigueActionSettings();
        _settingsLoaded = true;
    }

    #region Fields

    private const int RightColumnRightMargin = 33;
    private const int RightColumnMinLeft = 479;
    private const int GroupSpacing = 13;

    private bool _settingsLoaded;
    private bool _skillSettingsLoaded;
    private bool _statIncreaseRunning;
    private bool _fatigueActionLoaded;
    private bool _fatigueActionSyncing;
    private bool _layingOutRightColumn;

    private SDUI.Controls.GroupBox groupFatigueAction;
    private CheckBox checkStopOnFatigueBlack;
    private CheckBox checkSwitchConfigurationOnFatigueBlack;
    private SDUI.Controls.ComboBox comboFatigueBlackTargetConfiguration;

    #endregion Fields
}
