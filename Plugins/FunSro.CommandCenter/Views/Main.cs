using System;
using System.ComponentModel;
using System.Windows.Forms;
using FunSro.CommandCenter.Components;
using FunSro.CommandCenter.Views.Controls;
using FunSro.Core;
using FunSro.Core.Components;
using SDUI;
using SDUI.Controls;

namespace FunSro.CommandCenter.Views;

[ToolboxItem(false)]
public partial class Main : DoubleBufferedControl
{
    public Main()
    {
        InitializeComponent();
        RefreshView();
    }

    private void RefreshView()
    {
        checkEnable.Checked = PlayerConfig.Get("FunSro.CommandCenter.Enabled", true);

        panelActions.Hide();
        panelActions.Controls.Clear();

        lblChatCommandDescriptions.BackColor = ColorScheme.BackColor;
        lblChatCommandDescriptions.ForeColor = ColorScheme.ForeColor;

        PopulateEmoticonActions();
        PopulateChatCommandPage();

        panelActions.Show();
    }

    private void PopulateEmoticonActions()
    {
        foreach (var emoticon in Emoticons.Items)
        {
            var selectedName = PluginConfig.GetAssignedEmoteCommand(emoticon.Name);

            panelActions.Controls.Add(new EmoticonActionElement(emoticon, selectedName) { Dock = DockStyle.Top });
        }
    }

    private void PopulateChatCommandPage()
    {
        lblChatCommandDescriptions.Text = string.Empty;

        foreach (var commandDescription in CommandManager.GetCommandDescriptions())
        {
            if (commandDescription.Key == "none")
                continue;

            var description = LocalizeCommandDescription(commandDescription.Key, commandDescription.Value);

            lblChatCommandDescriptions.Text += $"\\{commandDescription.Key}\t{description}{Environment.NewLine}";
        }
    }

    /// <summary>
    ///     Returns the localized description of a chat command, falling back to the default one.
    /// </summary>
    internal static string LocalizeCommandDescription(string commandName, string fallback)
    {
        return LanguageManager.GetLangBySpecificKey("FunSro.CommandCenter", "Command." + commandName, fallback);
    }

    private void btnResetToDefaults_Click(object sender, EventArgs e)
    {
        if (
            MessageBox.Show(
                @"Do you really want to reset all settings to default?",
                @"Reset",
                MessageBoxButtons.OKCancel,
                MessageBoxIcon.Warning
            ) != DialogResult.OK
        )
            return;

        foreach (var emoticon in Emoticons.Items)
            PlayerConfig.Set(
                $"FunSro.CommandCenter.MappedEmotes.{emoticon.Name}",
                Emoticons.GetEmoticonDefaultCommand(emoticon.Name)
            );

        RefreshView();
    }

    private void checkEnable_CheckedChanged(object sender, EventArgs e)
    {
        PlayerConfig.Set("FunSro.CommandCenter.Enabled", checkEnable.Checked);
    }

    private void btnSave_Click(object sender, EventArgs e)
    {
        PlayerConfig.Save();
    }
}
