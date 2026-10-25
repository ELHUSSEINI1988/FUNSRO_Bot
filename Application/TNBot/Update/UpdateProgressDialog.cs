using System;
using System.Drawing;
using System.Threading.Tasks;
using System.Windows.Forms;
using TNBot.Core;

namespace TNBot.Update;

/// <summary>
///     Code-built progress dialog that downloads, verifies and stages an update package.
/// </summary>
public sealed class UpdateProgressDialog : Form
{
    private readonly BotUpdateSettings _settings;
    private readonly UpdateManifest _manifest;
    private readonly Uri _packageUri;
    private readonly Label _status;
    private readonly ProgressBar _progress;

    /// <summary>
    ///     Initializes a new instance of the <see cref="UpdateProgressDialog" /> class.
    /// </summary>
    public UpdateProgressDialog(UpdateManifest manifest, BotUpdateSettings settings, Uri packageUri)
    {
        _manifest = manifest;
        _settings = settings;
        _packageUri = packageUri;

        Text = "TNBot update";
        ClientSize = new Size(480, 112);
        FormBorderStyle = FormBorderStyle.FixedDialog;
        StartPosition = FormStartPosition.CenterScreen;
        ControlBox = false;
        ShowIcon = false;
        ShowInTaskbar = true;
        Font = new Font("Segoe UI", 9f, FontStyle.Regular, GraphicsUnit.Point, 0);
        BackColor = Color.White;

        _status = new Label
        {
            Left = 20,
            Top = 20,
            Width = 440,
            Height = 25,
            Text = "Downloading and verifying the update...",
        };

        _progress = new ProgressBar
        {
            Left = 20,
            Top = 55,
            Width = 440,
            Height = 24,
            Minimum = 0,
            Maximum = 100,
        };

        Controls.AddRange(new Control[] { _status, _progress });

        Shown += UpdateProgressDialog_Shown;
    }

    /// <summary>
    ///     Gets a value indicating whether the package was staged and the apply script started.
    /// </summary>
    public bool Applied { get; private set; }

    private async void UpdateProgressDialog_Shown(object sender, EventArgs e)
    {
        try
        {
            var progress = new Progress<int>(value => _progress.Value = Math.Clamp(value, 0, 100));

            await UpdatePackageInstaller.ApplyAsync(_manifest, _settings, _packageUri, progress);

            _progress.Value = 100;
            _status.Text = "The update is ready. TNBot will restart.";
            Applied = true;

            DialogResult = DialogResult.OK;
            Close();
        }
        catch (Exception ex)
        {
            Log.Warn($"[Updater] Update failed: {ex.Message}");

            MessageBox.Show(
                this,
                "The update could not be installed: " + ex.Message + Environment.NewLine + Environment.NewLine
                    + "TNBot keeps running the current version.",
                "TNBot update",
                MessageBoxButtons.OK,
                MessageBoxIcon.Warning
            );

            DialogResult = DialogResult.Abort;
            Close();
        }
    }
}
