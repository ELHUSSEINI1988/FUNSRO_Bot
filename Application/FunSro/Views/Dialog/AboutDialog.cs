using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;
using WinForms = System.Windows.Forms;
using FunSro.Core.Components;
using SDUI.Controls;

namespace FunSro.Views.Dialog;

internal partial class AboutDialog : UIWindowBase
{
    private readonly Color _primaryGold = Color.FromArgb(218, 185, 108);
    private readonly Color _primaryDarkGold = Color.FromArgb(180, 150, 80);
    private readonly Color _bgDark = Color.FromArgb(22, 22, 32);
    private readonly Color _bgDarker = Color.FromArgb(18, 18, 26);
    private readonly Color _textPrimary = Color.FromArgb(230, 230, 240);
    private readonly Color _textSecondary = Color.FromArgb(180, 180, 195);
    private readonly Color _textMuted = Color.FromArgb(130, 130, 150);
    private readonly Color _accentBronze = Color.FromArgb(160, 130, 60);
    private readonly Color _borderSubtle = Color.FromArgb(60, 60, 80);

    private PictureBox pictureBox1;
    private System.Windows.Forms.Button buttonOk;
    private RichTextBox richTextBox;
    private SDUI.Controls.Label labelName;
    private SDUI.Controls.Label labelDescription;
    private SDUI.Controls.Label labelVersion;
    private SDUI.Controls.Label labelMaintenance;

    public AboutDialog()
    {
        InitializeComponent();
        ReleaseInfo.Initialize();

        Icon = ProductStyle.Icon();
        Text = "About FunSRO Bot";
        BackColor = _bgDarker;

        ConfigureLayout();
        PopulateContent();
    }

    private void InitializeComponent()
    {
        pictureBox1 = new PictureBox();
        buttonOk = new System.Windows.Forms.Button();
        richTextBox = new RichTextBox();
        labelName = new SDUI.Controls.Label();
        labelDescription = new SDUI.Controls.Label();
        labelVersion = new SDUI.Controls.Label();
        labelMaintenance = new SDUI.Controls.Label();
    }

    private void ConfigureLayout()
    {
        SuspendLayout();

        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            Padding = new Padding(28),
            ColumnCount = 1,
            RowCount = 7,
            BackColor = _bgDarker
        };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 120)); // Logo + decorative line
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 48));  // Product name
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 32));  // Version badge
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 28));  // Maintenance/Engine info
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 56));  // Description
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));  // Details panel
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 60));  // Buttons

        // ===== LOGO SECTION =====
        var logoPanel = new WinForms.Panel
        {
            Dock = DockStyle.Fill,
            BackColor = Color.Transparent
        };
        logoPanel.Paint += LogoPanel_Paint;

        pictureBox1.Image = ProductStyle.Image("logo.png");
        pictureBox1.SizeMode = PictureBoxSizeMode.Zoom;
        pictureBox1.Dock = DockStyle.Left;
        pictureBox1.Width = 100;
        pictureBox1.BackColor = Color.Transparent;
        logoPanel.Controls.Add(pictureBox1);

        // ===== PRODUCT NAME =====
        labelName.Font = new Font("Segoe UI", 22F, FontStyle.Bold);
        labelName.ForeColor = _textPrimary;
        labelName.AutoSize = true;
        labelName.BackColor = Color.Transparent;
        labelName.TextAlign = ContentAlignment.MiddleLeft;

        // ===== VERSION BADGE =====
        var versionBadge = new WinForms.Panel
        {
            Dock = DockStyle.Fill,
            BackColor = Color.Transparent,
            Height = 28
        };
        versionBadge.Paint += (s, e) => DrawRoundedBadge(e.Graphics, versionBadge.ClientRectangle, $"v{ReleaseInfo.Version}", _primaryGold, _bgDarker);

        labelVersion.Font = new Font("Segoe UI", 10F, FontStyle.Bold);
        labelVersion.ForeColor = _bgDarker;
        labelVersion.AutoSize = true;
        labelVersion.BackColor = Color.Transparent;
        labelVersion.TextAlign = ContentAlignment.MiddleCenter;

        versionBadge.Controls.Add(labelVersion);
        labelVersion.Location = new Point((versionBadge.Width - labelVersion.Width) / 2, (versionBadge.Height - labelVersion.Height) / 2);
        versionBadge.Resize += (s, e) => labelVersion.Location = new Point((versionBadge.Width - labelVersion.Width) / 2, (versionBadge.Height - labelVersion.Height) / 2);

        // ===== MAINTENANCE/ENGINE INFO =====
        labelMaintenance.Font = new Font("Segoe UI", 9F);
        labelMaintenance.ForeColor = _textMuted;
        labelMaintenance.AutoSize = true;
        labelMaintenance.BackColor = Color.Transparent;
        labelMaintenance.TextAlign = ContentAlignment.MiddleLeft;

        // ===== DESCRIPTION =====
        var descPanel = new WinForms.Panel
        {
            Dock = DockStyle.Fill,
            BackColor = Color.Transparent,
            Padding = new Padding(0, 8, 0, 4)
        };
        labelDescription.Font = new Font("Segoe UI", 10F);
        labelDescription.ForeColor = _textSecondary;
        labelDescription.AutoSize = false;
        labelDescription.Dock = DockStyle.Fill;
        labelDescription.TextAlign = ContentAlignment.MiddleLeft;
        labelDescription.BackColor = Color.Transparent;
        descPanel.Controls.Add(labelDescription);

        // ===== DETAILS PANEL =====
        var detailsPanel = new WinForms.Panel
        {
            Dock = DockStyle.Fill,
            BackColor = _bgDark,
            Padding = new Padding(16)
        };
        detailsPanel.Paint += DetailsPanel_Paint;

        richTextBox.BorderStyle = BorderStyle.None;
        richTextBox.BackColor = _bgDark;
        richTextBox.ForeColor = _textSecondary;
        richTextBox.Font = new Font("Consolas", 8.5F);
        richTextBox.Dock = DockStyle.Fill;
        richTextBox.ReadOnly = true;
        richTextBox.ScrollBars = RichTextBoxScrollBars.Vertical;
        richTextBox.DetectUrls = true;
        richTextBox.LinkClicked += RichTextBox_LinkClicked;

        detailsPanel.Controls.Add(richTextBox);

        // ===== BUTTONS =====
        var buttonPanel = new WinForms.FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.RightToLeft,
            BackColor = Color.Transparent,
            Padding = new Padding(0, 8, 0, 0)
        };

        buttonOk.Text = "Close";
        buttonOk.Font = new Font("Segoe UI Semibold", 10F);
        buttonOk.ForeColor = _textPrimary;
        buttonOk.BackColor = _primaryGold;
        buttonOk.FlatStyle = FlatStyle.Flat;
        buttonOk.FlatAppearance.BorderColor = _primaryDarkGold;
        buttonOk.FlatAppearance.BorderSize = 1;
        buttonOk.FlatAppearance.MouseOverBackColor = _primaryDarkGold;
        buttonOk.FlatAppearance.MouseDownBackColor = Color.FromArgb(140, 110, 50);
        buttonOk.Size = new Size(110, 38);
        buttonOk.Anchor = AnchorStyles.Right;
        buttonOk.Cursor = Cursors.Hand;
        buttonOk.Click += ButtonOk_Click;

        // Copy to clipboard button
        var btnCopy = new WinForms.Button
        {
            Text = "Copy Details",
            Font = new Font("Segoe UI", 9F),
            ForeColor = _textSecondary,
            BackColor = Color.Transparent,
            FlatStyle = FlatStyle.Flat,
            Size = new Size(130, 38),
            Cursor = Cursors.Hand
        };
        btnCopy.FlatAppearance.BorderColor = _borderSubtle;
        btnCopy.FlatAppearance.BorderSize = 1;
        btnCopy.FlatAppearance.MouseOverBackColor = Color.FromArgb(40, 40, 55);
        btnCopy.FlatAppearance.MouseDownBackColor = Color.FromArgb(50, 50, 70);
        btnCopy.Click += (s, e) => CopyDetailsToClipboard();

        buttonPanel.Controls.Add(buttonOk);
        buttonPanel.Controls.Add(btnCopy);

        // Add all to layout
        layout.Controls.Add(logoPanel, 0, 0);
        layout.Controls.Add(labelName, 0, 1);
        layout.Controls.Add(versionBadge, 0, 2);
        layout.Controls.Add(labelMaintenance, 0, 3);
        layout.Controls.Add(descPanel, 0, 4);
        layout.Controls.Add(detailsPanel, 0, 5);
        layout.Controls.Add(buttonPanel, 0, 6);

        Controls.Clear();
        Controls.Add(layout);
        layout.BringToFront();

        ClientSize = new Size(680, 600);
        MinimumSize = new Size(620, 540);
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        ShowIcon = false;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.CenterParent;

        ResumeLayout(true);
    }

    private void LogoPanel_Paint(object sender, PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var rect = ((WinForms.Panel)sender).ClientRectangle;

        // Draw subtle gradient background
        using var brush = new LinearGradientBrush(rect, _bgDarker, Color.FromArgb(30, 30, 42), LinearGradientMode.Vertical);
        g.FillRectangle(brush, rect);

        // Draw bottom accent line
        using var pen = new Pen(_primaryGold, 2);
        g.DrawLine(pen, 0, rect.Bottom - 1, rect.Width, rect.Bottom - 1);

        // Draw corner accent
        using var pen2 = new Pen(_accentBronze, 1);
        g.DrawLine(pen2, 0, rect.Bottom - 1, 60, rect.Bottom - 1);
        g.DrawLine(pen2, rect.Width - 60, rect.Bottom - 1, rect.Width, rect.Bottom - 1);
    }

    private void DetailsPanel_Paint(object sender, PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var rect = ((WinForms.Panel)sender).ClientRectangle;

        // Draw rounded border
        using var path = new GraphicsPath();
        int radius = 6;
        path.AddArc(0, 0, radius * 2, radius * 2, 180, 90);
        path.AddArc(rect.Width - radius * 2, 0, radius * 2, radius * 2, 270, 90);
        path.AddArc(rect.Width - radius * 2, rect.Height - radius * 2, radius * 2, radius * 2, 0, 90);
        path.AddArc(0, rect.Height - radius * 2, radius * 2, radius * 2, 90, 90);
        path.CloseFigure();

        using var pen = new Pen(_borderSubtle, 1);
        g.DrawPath(pen, path);
    }

    private void DrawRoundedBadge(Graphics g, Rectangle rect, string text, Color badgeColor, Color textColor)
    {
        g.SmoothingMode = SmoothingMode.AntiAlias;
        int radius = 14;
        int padding = 16;

        using var font = new Font("Segoe UI", 9F, FontStyle.Bold);
        var textSize = g.MeasureString(text, font);
        int badgeWidth = (int)Math.Ceiling(textSize.Width) + padding * 2;
        int badgeHeight = (int)Math.Ceiling(textSize.Height) + 4;

        int x = (rect.Width - badgeWidth) / 2;
        int y = (rect.Height - badgeHeight) / 2;
        var badgeRect = new Rectangle(x, y, badgeWidth, badgeHeight);

        using var path = new GraphicsPath();
        path.AddArc(badgeRect.X, badgeRect.Y, radius * 2, radius * 2, 180, 90);
        path.AddArc(badgeRect.Right - radius * 2, badgeRect.Y, radius * 2, radius * 2, 270, 90);
        path.AddArc(badgeRect.Right - radius * 2, badgeRect.Bottom - radius * 2, radius * 2, radius * 2, 0, 90);
        path.AddArc(badgeRect.X, badgeRect.Bottom - radius * 2, radius * 2, radius * 2, 90, 90);
        path.CloseFigure();

        using var brush = new SolidBrush(badgeColor);
        g.FillPath(brush, path);

        using var textBrush = new SolidBrush(textColor);
        g.DrawString(text, font, textBrush, badgeRect.X + padding, badgeRect.Y + 2);
    }

    private void PopulateContent()
    {
        labelName.Text = ReleaseInfo.ProductName;
        labelVersion.Text = $"v{ReleaseInfo.Version}";
        labelMaintenance.Text = $"Maintenance: {ReleaseInfo.MaintenanceRevision}   •   Engine: {ReleaseInfo.EngineVersion} (Build {ReleaseInfo.BuildVersion})   •   Core API: {ReleaseInfo.CoreApi}   •   Packaged: {ReleaseInfo.PackagedAtUtc} UTC";

        labelDescription.Text = LanguageManager.GetLangBySpecificKey(
            "FunSro",
            "AboutDescription",
            "FunSRO Bot — Independent Silkroad-R bot and automation application. AGPL-3.0 licensed; source and notices included."
        );

        var details = new System.Text.StringBuilder();
        details.AppendLine("╔══════════════════════════════════════════════════════════════╗");
        details.AppendLine("║                    PRODUCT INFORMATION                       ║");
        details.AppendLine("╠══════════════════════════════════════════════════════════════╣");
        details.AppendLine($"║  Product:        {ReleaseInfo.ProductName,-40} ║");
        details.AppendLine($"║  Version:        {ReleaseInfo.Version,-40} ║");
        details.AppendLine($"║  Maintenance:    {ReleaseInfo.MaintenanceRevision,-40} ║");
        details.AppendLine($"║  Engine:         {ReleaseInfo.EngineVersion} (Build {ReleaseInfo.BuildVersion}),{{-35}} ║");
        details.AppendLine($"║  Core API:       {ReleaseInfo.CoreApi,-40} ║");
        details.AppendLine($"║  Packaged:       {ReleaseInfo.PackagedAtUtc} UTC,{{-26}} ║");
        details.AppendLine($"║  Source SHA256:  {ReleaseInfo.SourceArchiveSha256,-40} ║");
        details.AppendLine("╠══════════════════════════════════════════════════════════════╣");
        details.AppendLine("║                    RUNTIME ENVIRONMENT                       ║");
        details.AppendLine("╠══════════════════════════════════════════════════════════════╣");
        details.AppendLine($"║  .NET Runtime:   {Environment.Version,-40} ║");
        details.AppendLine($"║  OS:             {Environment.OSVersion,-40} ║");
        details.AppendLine($"║  Process Arch:   {(Environment.Is64BitProcess ? "x64" : "x86"),-40} ║");
        details.AppendLine($"║  Base Directory: {AppDomain.CurrentDomain.BaseDirectory,-40} ║");
        details.AppendLine("╠══════════════════════════════════════════════════════════════╣");
        details.AppendLine("║                    LICENSING & ATTRIBUTION                   ║");
        details.AppendLine("╠══════════════════════════════════════════════════════════════╣");
        details.AppendLine("║  FunSRO Bot is licensed under the GNU Affero General         ║");
        details.AppendLine("║  Public License v3.0 (AGPL-3.0). Source code and legal       ║");
        details.AppendLine("║  notices are included in the distribution.                   ║");
        details.AppendLine("║                                                              ║");
        details.AppendLine("║  This software is a fork of the original FunSro/RSBot        ║");
        details.AppendLine("║  project. Original copyright (C) RSBot Team —                ║");
        details.AppendLine("║  https://github.com/SDClowen/RSBot                           ║");
        details.AppendLine("╠══════════════════════════════════════════════════════════════╣");
        details.AppendLine("║                    THIRD-PARTY LICENSES                      ║");
        details.AppendLine("╠══════════════════════════════════════════════════════════════╣");
        details.AppendLine("║  • CommandLineParser (MIT) — github.com/commandlineparser    ║");
        details.AppendLine("║  • Newtonsoft.Json (MIT) — github.com/JamesNK/Newtonsoft.Json║");
        details.AppendLine("║  • System.IdentityModel.Tokens.Jwt (MIT) — Microsoft         ║");
        details.AppendLine("║  • SDUI (Internal) — Custom UI library                       ║");
        details.AppendLine("║                                                              ║");
        details.AppendLine("║  All third-party licenses are available in the Licenses/     ║");
        details.AppendLine("║  directory and in the CorrespondingSource.zip archive.       ║");
        details.AppendLine("╚══════════════════════════════════════════════════════════════╝");

        richTextBox.Text = details.ToString();

        // Apply syntax highlighting
        HighlightDetails();
    }

    private void HighlightDetails()
    {
        richTextBox.SelectAll();
        richTextBox.SelectionColor = _textSecondary;
        richTextBox.SelectionFont = new Font("Consolas", 8.5F);

        // Highlight section headers (box drawing chars)
        HighlightPattern("╔", _primaryGold, FontStyle.Bold);
        HighlightPattern("╚", _primaryGold, FontStyle.Bold);
        HighlightPattern("╠", _primaryGold, FontStyle.Bold);
        HighlightPattern("╣", _primaryGold, FontStyle.Bold);
        HighlightPattern("║", _accentBronze, FontStyle.Regular);

        // Highlight labels
        HighlightKeywords(new[] { "Product:", "Version:", "Maintenance:", "Engine:", "Core API:", "Packaged:", "Source SHA256:", ".NET Runtime:", "OS:", "Process Arch:", "Base Directory:" }, _primaryGold);
        HighlightKeywords(new[] { "PRODUCT INFORMATION", "RUNTIME ENVIRONMENT", "LICENSING & ATTRIBUTION", "THIRD-PARTY LICENSES" }, _primaryGold, FontStyle.Bold);

        richTextBox.SelectionStart = 0;
        richTextBox.SelectionLength = 0;
        richTextBox.ScrollToCaret();
    }

    private void HighlightPattern(string pattern, Color color, FontStyle style = FontStyle.Regular)
    {
        int index = 0;
        while ((index = richTextBox.Text.IndexOf(pattern, index, StringComparison.Ordinal)) >= 0)
        {
            richTextBox.Select(index, pattern.Length);
            richTextBox.SelectionColor = color;
            richTextBox.SelectionFont = new Font("Consolas", 8.5F, style);
            index += pattern.Length;
        }
    }

    private void HighlightKeywords(string[] keywords, Color color, FontStyle style = FontStyle.Bold)
    {
        foreach (var kw in keywords)
        {
            int index = 0;
            while ((index = richTextBox.Text.IndexOf(kw, index, StringComparison.Ordinal)) >= 0)
            {
                richTextBox.Select(index, kw.Length);
                richTextBox.SelectionColor = color;
                richTextBox.SelectionFont = new Font("Consolas", 8.5F, style);
                index += kw.Length;
            }
        }
    }

    private void RichTextBox_LinkClicked(object sender, LinkClickedEventArgs e)
    {
        try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(e.LinkText) { UseShellExecute = true }); } catch { }
    }

    private void CopyDetailsToClipboard()
    {
        try
        {
            Clipboard.SetText(richTextBox.Text);
            buttonOk.Text = "Copied!";
            buttonOk.BackColor = Color.FromArgb(60, 160, 90);
            var timer = new Timer { Interval = 1500 };
            timer.Tick += (s, e) => { buttonOk.Text = "Close"; buttonOk.BackColor = _primaryGold; timer.Stop(); timer.Dispose(); };
            timer.Start();
        }
        catch { }
    }

    private void ButtonOk_Click(object sender, EventArgs e)
    {
        Close();
    }
}