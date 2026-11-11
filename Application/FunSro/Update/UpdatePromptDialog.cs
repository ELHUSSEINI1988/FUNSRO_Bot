using System;
using System.Drawing;
using System.Windows.Forms;

namespace FunSro.Update;

/// <summary>
///     The choice the user made in <see cref="UpdatePromptDialog" />.
/// </summary>
public enum UpdatePromptChoice
{
    /// <summary>Ask again on the next start.</summary>
    Later,

    /// <summary>Download and install the update now.</summary>
    UpdateNow,

    /// <summary>Do not offer this build again.</summary>
    SkipBuild,
}

/// <summary>
///     Code-built prompt for an available update. There is no designer file, so the layout cannot be
///     overwritten by the WinForms designer.
/// </summary>
public sealed class UpdatePromptDialog : Form
{
    private readonly Label _header;
    private readonly Label _description;
    private readonly TextBox _notes;
    private readonly Button _updateButton;
    private readonly Button _laterButton;
    private readonly Button _skipButton;

    /// <summary>
    ///     Initializes a new instance of the <see cref="UpdatePromptDialog" /> class.
    /// </summary>
    /// <param name="displayVersion">Version that is offered.</param>
    /// <param name="notes">Release notes (may be empty).</param>
    /// <param name="sizeBytes">Download size in bytes (0 when unknown).</param>
    public UpdatePromptDialog(string displayVersion, string[] notes, long sizeBytes)
    {
        Text = "FunSRO Bot update";
        ClientSize = new Size(540, 330);
        FormBorderStyle = FormBorderStyle.FixedDialog;
        StartPosition = FormStartPosition.CenterScreen;
        MaximizeBox = false;
        MinimizeBox = false;
        ShowIcon = false;
        ShowInTaskbar = true;
        Font = new Font("Segoe UI", 9f, FontStyle.Regular, GraphicsUnit.Point, 0);
        BackColor = Color.White;

        if (string.IsNullOrWhiteSpace(displayVersion))
            displayVersion = "unknown";

        var sizeText = sizeBytes > 0
            ? Environment.NewLine + "Download size: " + (sizeBytes / 1024d / 1024d).ToString("N1") + " MB."
            : string.Empty;

        _header = new Label
        {
            Left = 20,
            Top = 17,
            Width = 500,
            Height = 30,
            Font = new Font("Segoe UI", 13f, FontStyle.Bold),
            Text = $"A new FunSRO Bot build is available ({displayVersion})",
        };

        _description = new Label
        {
            Left = 20,
            Top = 52,
            Width = 500,
            Height = 40,
            Text = "Install it now, be asked again on the next start, or skip this version." + sizeText,
        };

        _notes = new TextBox
        {
            Left = 20,
            Top = 96,
            Width = 500,
            Height = 180,
            ReadOnly = true,
            Multiline = true,
            ScrollBars = ScrollBars.Vertical,
            BackColor = Color.FromArgb(248, 248, 248),
            Text = string.Join(Environment.NewLine, notes ?? Array.Empty<string>()),
        };

        _updateButton = new Button
        {
            Left = 385,
            Top = 288,
            Width = 135,
            Height = 30,
            Text = "Update now",
        };
        _updateButton.Click += (_, _) => Close(UpdatePromptChoice.UpdateNow);

        _laterButton = new Button
        {
            Left = 255,
            Top = 288,
            Width = 120,
            Height = 30,
            Text = "Later",
        };
        _laterButton.Click += (_, _) => Close(UpdatePromptChoice.Later);

        _skipButton = new Button
        {
            Left = 20,
            Top = 288,
            Width = 155,
            Height = 30,
            Text = "Skip this build",
        };
        _skipButton.Click += (_, _) => Close(UpdatePromptChoice.SkipBuild);

        Controls.AddRange(new Control[] { _header, _description, _notes, _updateButton, _laterButton, _skipButton });

        AcceptButton = _updateButton;
        CancelButton = _laterButton;
    }

    /// <summary>
    ///     Gets the choice of the user.
    /// </summary>
    public UpdatePromptChoice Choice { get; private set; } = UpdatePromptChoice.Later;

    /// <summary>
    ///     Shows the dialog and returns the choice of the user.
    /// </summary>
    public UpdatePromptChoice Ask()
    {
        ShowDialog();

        return Choice;
    }

    private void Close(UpdatePromptChoice choice)
    {
        Choice = choice;

        DialogResult = choice == UpdatePromptChoice.UpdateNow ? DialogResult.Yes : DialogResult.No;
        Close();
    }
}
