using System.ComponentModel;
using FunSro.Core;
using FunSro.Core.Components;
using FunSro.Core.Event;

namespace FunSro.Views.Controls.Cos;

[ToolboxItem(false)]
public partial class Ability : CosControlBase
{
    public Ability()
    {
        InitializeComponent();
        labelLevel.Visible = false;
        MiniCosControl.Satiety.Visible = false;
        MiniCosControl.Hgp.Visible = false;
        MiniCosControl.Level.Visible = false;
        progressHP.ShowAsPercent = true;
        SubscribeEvents();
    }

    /// <summary>
    ///     Subscribes the events.
    /// </summary>
    private void SubscribeEvents()
    {
        EventManager.SubscribeEvent("OnAbilityPetNameChange", OnAbilityPetNameChange);
    }

    private void OnAbilityPetNameChange()
    {
        if (Game.Player?.AbilityPet == null)
            return;

        UpdatePetName();
    }

    public override void Initialize()
    {
        base.Initialize();

        if (Game.Player?.AbilityPet == null)
            return;

        progressHP.Value = 100;
        progressHP.Maximum = 100;

        MiniCosControl.Hp.Value = 100;
        MiniCosControl.Hp.Maximum = 100;

        UpdatePetName();

        var icon = Game.Player.AbilityPet.Record?.GetIcon();
        if (icon != null)
            MiniCosControl.Icon.BackgroundImage = icon;
    }

    private void UpdatePetName()
    {
        var pet = Game.Player?.AbilityPet;
        var name = pet?.Name;
        if (string.IsNullOrWhiteSpace(name) || name.Replace(" ", "").Equals("<NoName>", System.StringComparison.OrdinalIgnoreCase))
            name = pet?.Record?.GetRealName() ?? LanguageManager.GetLangBySpecificKey("FunSro", "Pet.Unnamed", "Ability pet");
        lblPetName.Text = name;
    }
}
