using System;
using System.Drawing;
using System.Windows.Forms;

namespace TNBot.Update;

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
    public UpdatePromptDialog(UpdateManifest manifest)
    {
        Text = "TNBot update";
        ClientSize = new Size(540, 330);
        FormBorderStyle = FormBorderStyle.FixedDialog;
        StartPosition = FormStartPosition.CenterScreen;
        MaximizeBox = false;
        MinimizeBox = false;
        ShowIcon = false;
        ShowInTaskbar = true;
        Font = new Font("Segoe UI", 9f, FontStyle.Regular, GraphicsUnit.Point, 0);
        BackColor = Color.White;

        var displayVersion = string.IsNullOrWhiteSpace(manifest.DisplayVersion)
            ? manifest.TargetBuildId
            : manifest.DisplayVersion;

        _header = new Label
        {
            Left = 20,
            Top = 17,
            Width = 500,
            Height = 30,
            Font = new Font("Segoe UI", 13f, FontStyle.Bold),
            Text = $"A new TNBot build is available ({displayVersion})",
        };

        _description = new Label
        {
            Left = 20,
            Top = 52,
            Width = 500,
            Height = 40,
            Text = "Install it now, be asked again on the next start, or skip this build.",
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
            Text = string.Join(Environment.NewLine, manifest.Notes ?? Array.Empty<string>()),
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
