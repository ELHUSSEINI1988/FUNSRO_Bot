using System;
using FunSro.Core;
using System.Drawing;
using System.Windows.Forms;
using FunSro.Core.Components;
using FunSro.Core.Event;
using FunSro.Core.Extensions;
using FunSro.Core.Objects.Spawn;
using SDUI.Controls;

namespace FunSro.Views.Controls;

public partial class Entity : DoubleBufferedControl
{
    private PictureBox _targetIcon;
    public Entity()
    {
        CheckForIllegalCrossThreadCalls = false;
        InitializeComponent();
        SubscribeEvents();
        _targetIcon = new PictureBox { Name = "targetIcon", SizeMode = PictureBoxSizeMode.Zoom };
        Controls.Add(_targetIcon);
        Disposed += (_, _) => _targetIcon.Image?.Dispose();
        MinimumSize = new Size(0, LogicalToDeviceUnits(104));
        Height = LogicalToDeviceUnits(104);
        foreach (var label in new[] { lblEntityName, lblType, label1 })
        { label.AutoSize = false; label.Dock = DockStyle.None; label.BackColor = SDUI.ColorScheme.BackColor; }
        lblEntityName.AutoEllipsis = false;
        Resize += (_, _) => LayoutTarget();
        LayoutTarget(); Clear();
    }

    private void LayoutTarget()
    {
        int P(int value) => LogicalToDeviceUnits(value);
        int width = Math.Max(P(80), ClientSize.Width - P(16));
        _targetIcon?.SetBounds(P(8), P(5), P(32), P(32));
        lblEntityName.SetBounds(P(48), P(4), Math.Max(P(32), width - P(40)), P(38));
        label1.SetBounds(P(8), P(48), P(32), P(22));
        progressHP.SetBounds(P(44), P(48), Math.Max(P(36), ClientSize.Width - P(52)), P(22));
        lblType.SetBounds(P(8), P(76), width, P(20));
    }

    /// <summary>
    ///     Subscribes the events.
    /// </summary>
    private void SubscribeEvents()
    {
        EventManager.SubscribeEvent("OnSelectEntity", new Action<SpawnedBionic>(OnSelectEntity));
        EventManager.SubscribeEvent("OnDeselectEntity", OnDeselectEntity);
        EventManager.SubscribeEvent("OnUpdateEntityHp", new Action<SpawnedBionic>(OnUpdateEntityHp));
        EventManager.SubscribeEvent("OnKillSelectedEnemy", OnKillSelectedEnemy);
        EventManager.SubscribeEvent("OnAgentServerDisconnected", OnAgentServerDisconnected);
        EventManager.SubscribeEvent("OnInitialized", OnInitialized);
    }

    private void OnInitialized()
    {
        Clear();
    }

    /// <summary>
    ///     Fired when an entity was selected
    /// </summary>
    private void OnSelectEntity(SpawnedBionic entity)
    {
        if (entity == null) { Clear(); return; }
        var priorIcon = _targetIcon.Image;
        _targetIcon.Image = entity.Record?.GetIcon();
        priorIcon?.Dispose();
        lblType.Text = string.Empty;
        if (entity is SpawnedPlayer player)
            lblEntityName.Text = player.Name;
        else
            lblEntityName.Text = entity.Record?.GetRealName() ?? LanguageManager.GetLangOrDefault("LabelEntityName", "No target");

        if (entity is SpawnedMonster monster)
        {
            progressHP.Maximum = Math.Max(1, monster.MaxHealth);
            progressHP.Value = Math.Clamp(monster.Health, 0, Math.Max(1, monster.MaxHealth));

            lblType.Text = monster.Rarity.GetName();
        }
        else
        {
            progressHP.Value = 100;
            progressHP.Maximum = 100;

            if (Game.Player?.State.DialogState is { IsInDialog: true })
                lblType.Text = "<in conversation>";
        }
    }

    /// <summary>
    ///     Core_s the on update selected entity hp.
    /// </summary>
    private void OnUpdateEntityHp(SpawnedBionic entity)
    {
        if (Game.SelectedEntity?.UniqueId != entity.UniqueId)
            return;

        if (entity is SpawnedMonster monster)
        {
            progressHP.Maximum = Math.Max(1, monster.MaxHealth);
            progressHP.Value = Math.Clamp(monster.Health, 0, Math.Max(1, monster.MaxHealth));
        }
    }

    /// <summary>
    ///     Fired when an entity was deselected
    /// </summary>
    private void OnDeselectEntity()
    {
        Clear();
    }

    /// <summary>
    ///     Fired when the selected entity was killed
    /// </summary>
    private void OnKillSelectedEnemy()
    {
        Clear();
    }

    /// <summary>
    ///     Reset UI after character disconnect
    /// </summary>
    private void OnAgentServerDisconnected()
    {
        Clear();
    }

    /// <summary>
    ///     Clear the control
    /// </summary>
    private void Clear()
    {
        if (_targetIcon != null) { var icon = _targetIcon.Image; _targetIcon.Image = null; icon?.Dispose(); }
        lblEntityName.Text = LanguageManager.GetLangOrDefault("LabelEntityName", "No target");
        progressHP.Value = 0;
        progressHP.Maximum = 100;
        lblType.Text = "";
    }
}
