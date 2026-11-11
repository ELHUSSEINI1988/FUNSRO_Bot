using System;
using System.Drawing;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using FunSro.Core.Update;

namespace FunSro.Update;

/// <summary>
///     Shows the download progress and applies the update. There is no designer file, so the layout
///     cannot be overwritten by the WinForms designer.
/// </summary>
public sealed class UpdateDownloadDialog : Form
{
    private readonly UpdateService _service;
    private readonly ReleaseManifest _manifest;
    private readonly CancellationTokenSource _cancellation = new();
    private readonly ProgressBar _progress;
    private readonly Label _status;
    private readonly Label _header;
    private readonly Button _cancel;
    private bool _started;

    /// <summary>
    ///     Initializes a new instance of the <see cref="UpdateDownloadDialog" /> class.
    /// </summary>
    public UpdateDownloadDialog(UpdateService service, ReleaseManifest manifest)
    {
        _service = service;
        _manifest = manifest;

        Text = "FunSRO Bot update";
        ClientSize = new Size(480, 150);
        FormBorderStyle = FormBorderStyle.FixedDialog;
        StartPosition = FormStartPosition.CenterParent;
        MaximizeBox = false;
        MinimizeBox = false;
        ControlBox = false;
        ShowIcon = false;
        ShowInTaskbar = false;
        Font = new Font("Segoe UI", 9f, FontStyle.Regular, GraphicsUnit.Point, 0);
        BackColor = Color.White;

        _header = new Label
        {
            Left = 18,
            Top = 16,
            Width = 440,
            Height = 24,
            Font = new Font("Segoe UI", 11f, FontStyle.Bold),
            Text = "Downloading FunSRO Bot " + manifest.Version + "…",
        };

        _progress = new ProgressBar
        {
            Left = 18,
            Top = 50,
            Width = 440,
            Height = 20,
            Style = ProgressBarStyle.Marquee,
            MarqueeAnimationSpeed = 30,
        };

        _status = new Label
        {
            Left = 18,
            Top = 76,
            Width = 300,
            Height = 20,
            Text = "Contacting the update server…",
        };

        _cancel = new Button
        {
            Left = 358,
            Top = 105,
            Width = 100,
            Height = 28,
            Text = "Cancel",
        };
        _cancel.Click += Cancel_Click;

        Controls.AddRange(new Control[] { _header, _progress, _status, _cancel });
    }

    /// <summary>Gets a value indicating whether the update was applied.</summary>
    public bool Applied { get; private set; }

    /// <summary>Gets the launcher that has to be started after the dialog closed.</summary>
    public string LauncherPath { get; private set; } = string.Empty;

    /// <inheritdoc />
    protected override async void OnShown(EventArgs e)
    {
        base.OnShown(e);

        if (_started)
            return;

        _started = true;

        await RunAsync();
    }

    /// <inheritdoc />
    protected override void Dispose(bool disposing)
    {
        if (disposing)
            _cancellation.Dispose();

        base.Dispose(disposing);
    }

    private async Task RunAsync()
    {
        try
        {
            var progress = new Progress<UpdateProgress>(OnProgress);
            var result = await _service.InstallAsync(_manifest, progress, _cancellation.Token);

            Applied = true;
            LauncherPath = result.LauncherPath;

            DialogResult = DialogResult.OK;
            Close();
        }
        catch (OperationCanceledException)
        {
            DialogResult = DialogResult.Cancel;
            Close();
        }
        catch (Exception ex)
        {
            MessageBox.Show(
                this,
                ex.Message,
                "FunSRO Bot update",
                MessageBoxButtons.OK,
                MessageBoxIcon.Error
            );

            DialogResult = DialogResult.Abort;
            Close();
        }
    }

    private void OnProgress(UpdateProgress progress)
    {
        if (progress.Total > 0)
        {
            if (_progress.Style != ProgressBarStyle.Blocks)
                _progress.Style = ProgressBarStyle.Blocks;

            _progress.Value = (int)Math.Round(progress.Fraction * 100);
            _status.Text =
                $"{progress.Received / 1024d / 1024d:N1} / {progress.Total / 1024d / 1024d:N1} MB";
        }
        else
        {
            _status.Text = $"{progress.Received / 1024d / 1024d:N1} MB";
        }
    }

    private void Cancel_Click(object sender, EventArgs e)
    {
        _cancel.Enabled = false;
        _status.Text = "Cancelling…";
        _cancellation.Cancel();
    }
}
