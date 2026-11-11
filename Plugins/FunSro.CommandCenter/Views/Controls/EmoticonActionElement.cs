using System;
using System.ComponentModel;
using FunSro.CommandCenter.Components;
using FunSro.Core;
using FunSro.Core.Components;
using SDUI.Controls;

namespace FunSro.CommandCenter.Views.Controls;

[ToolboxItem(false)]
internal partial class EmoticonActionElement : DoubleBufferedControl
{
    public EmoticonActionElement(EmoticonItem item, string selectedActionName = null)
    {
        InitializeComponent();

        SelectedActionName = selectedActionName;
        Emoticon = item;
        picIcon.Image = item.GetIconImage();
        lblName.Text = LanguageManager.Text("Emote." + item.Name, item.Label);

        PopulateActions();
    }

    public EmoticonItem Emoticon { get; }

    public string SelectedActionName { get; private set; }

    private void PopulateActions()
    {
        comboAction.BeginUpdate();
        comboAction.Items.Clear();

        foreach (var command in CommandManager.GetCommandDescriptions())
        {
            var description = Main.LocalizeCommandDescription(command.Key, command.Value);
            var index = comboAction.Items.Add(new ActionComboBoxItem(command.Key, description));

            if (SelectedActionName == command.Key)
                comboAction.SelectedIndex = index;
        }

        comboAction.EndUpdate();
    }

    private void comboAction_SelectedIndexChanged(object sender, EventArgs e)
    {
        if (comboAction.SelectedItem is not ActionComboBoxItem actionItem)
            return;

        SelectedActionName = actionItem.ActionName;

        PlayerConfig.Set($"FunSro.CommandCenter.MappedEmotes.{Emoticon.Name}", actionItem.ActionName);
    }

    private record ActionComboBoxItem(string ActionName, string ActionDescription)
    {
        public override string ToString()
        {
            return ActionDescription;
        }
    }
}
