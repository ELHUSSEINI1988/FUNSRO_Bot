using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using FunSro.Core.Components;
using SDUI.Controls;
using Button = System.Windows.Forms.Button;
using CheckBox = SDUI.Controls.CheckBox;
using Label = SDUI.Controls.Label;
using TextBox = System.Windows.Forms.TextBox;

namespace FunSro.Skills.Views;

/// <summary>
///     Dialog that configures automatic resurrection of players outside the party.
/// </summary>
internal sealed class OutsidePartyResurrection : UIWindowBase
{
    private readonly CheckBox _enabled;
    private readonly TextBox _playerName;
    private readonly ListBox _players;

    public OutsidePartyResurrection(bool enabled, IEnumerable<string> playerNames)
    {
        Text = Translate("Title", "Outside-party resurrection");
        ClientSize = new Size(390, 330);
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.CenterParent;

        _enabled = new CheckBox
        {
            AutoSize = true,
            Checked = enabled,
            Location = new Point(14, 12),
            Text = Translate("Enabled", "Auto resurrect players outside party"),
        };

        var description = new Label
        {
            AutoSize = false,
            Location = new Point(14, 47),
            Size = new Size(360, 35),
            Text = Translate(
                "Description",
                "Only listed, visible and dead players in skill range will be targeted. The healer will not move to them."
            ),
        };

        _playerName = new TextBox
        {
            Location = new Point(14, 86),
            Size = new Size(274, 23),
        };
        _playerName.KeyDown += PlayerName_KeyDown;

        var addButton = new Button
        {
            Location = new Point(296, 85),
            Size = new Size(78, 25),
            Text = Translate("Add", "Add"),
        };
        addButton.Click += Add_Click;

        _players = new ListBox
        {
            Location = new Point(14, 118),
            Size = new Size(274, 155),
            SelectionMode = SelectionMode.MultiExtended,
            Sorted = true,
        };

        foreach (var name in NormalizeNames(playerNames))
            _players.Items.Add(name);

        var removeButton = new Button
        {
            Location = new Point(296, 118),
            Size = new Size(78, 25),
            Text = Translate("Remove", "Remove"),
        };
        removeButton.Click += Remove_Click;

        var okButton = new Button
        {
            DialogResult = DialogResult.OK,
            Location = new Point(214, 290),
            Size = new Size(78, 27),
            Text = Translate("OK", "OK"),
        };

        var cancelButton = new Button
        {
            DialogResult = DialogResult.Cancel,
            Location = new Point(296, 290),
            Size = new Size(78, 27),
            Text = Translate("Cancel", "Cancel"),
        };

        AcceptButton = okButton;
        CancelButton = cancelButton;

        Controls.Add(_enabled);
        Controls.Add(description);
        Controls.Add(_playerName);
        Controls.Add(addButton);
        Controls.Add(_players);
        Controls.Add(removeButton);
        Controls.Add(okButton);
        Controls.Add(cancelButton);
    }

    /// <summary>
    ///     Gets a value indicating whether outside-party resurrection is enabled.
    /// </summary>
    public bool ResurrectionEnabled => _enabled.Checked;

    /// <summary>
    ///     Gets the configured player names.
    /// </summary>
    public string[] PlayerNames => _players.Items.Cast<string>().ToArray();

    private static string Translate(string key, string fallback)
    {
        return LanguageManager.GetLangBySpecificKey("FunSro.Skills", "OutsidePartyResurrection." + key, fallback);
    }

    private static IEnumerable<string> NormalizeNames(IEnumerable<string> playerNames)
    {
        return (playerNames ?? Array.Empty<string>())
            .Select(name => name?.Trim())
            .Where(name => !string.IsNullOrWhiteSpace(name))
            .Distinct(StringComparer.OrdinalIgnoreCase);
    }

    private void PlayerName_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.KeyCode != Keys.Enter)
            return;

        AddPlayerName();
        e.Handled = true;
        e.SuppressKeyPress = true;
    }

    private void Add_Click(object sender, EventArgs e)
    {
        AddPlayerName();
    }

    private void AddPlayerName()
    {
        var name = _playerName.Text.Trim();
        if (string.IsNullOrWhiteSpace(name))
            return;

        if (_players.Items.Cast<string>().Any(item => string.Equals(item, name, StringComparison.OrdinalIgnoreCase)))
        {
            _playerName.SelectAll();
            return;
        }

        _players.Items.Add(name);
        _playerName.Clear();
        _playerName.Focus();
    }

    private void Remove_Click(object sender, EventArgs e)
    {
        foreach (var name in _players.SelectedItems.Cast<string>().ToArray())
            _players.Items.Remove(name);
    }
}
