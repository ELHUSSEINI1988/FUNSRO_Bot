#if !LITE
// The Item Mall (F10) feature is compiled out in the Lite edition (see Directory.Build.props).
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using SynchronizationContext = System.Threading.SynchronizationContext;
using FunSro.Core;
using FunSro.Core.Components;
using Button = SDUI.Controls.Button;
using CheckBox = SDUI.Controls.CheckBox;
using Label = SDUI.Controls.Label;
using ListViewExtensions = FunSro.Core.Extensions.ListViewExtensions;
using NumUpDown = SDUI.Controls.NumUpDown;

namespace FunSro.Items.Views;

/// <summary>
///     Item Mall (F10) view: lists the products that the mall of the current server sells, selects the
///     ones <see cref="VipRepairMall" /> buys automatically and shows the live state of the component.
///     The view is created in code so the generated designer files stay untouched.
/// </summary>
[ToolboxItem(false)]
public class VipMallView : UserControl
{
    private const string AllTabs = "Tất cả"; // Stable internal filter value; Format controls its displayed language.
    private const int RefreshInterval = 700;

    private readonly List<ProductRow> _rows = new();
    private readonly TableLayoutPanel _rowsPanel;
    private readonly ComboBox _tabFilter;
    private readonly TextBox _searchBox;
    private readonly Label _countLabel;
    private readonly Label _statusLabel;
    private readonly Button _armButton;
    private readonly ToolTip _toolTip = new();
    private readonly Timer _refreshTimer;
    private readonly SynchronizationContext _uiContext;

    private bool _loading;
    private bool _syncing;
    private int _catalogVersion;

    /// <summary>
    ///     Initializes a new instance of the <see cref="VipMallView" /> class.
    /// </summary>
    public VipMallView()
    {
        _uiContext = SynchronizationContext.Current;

        Dock = DockStyle.Fill;

        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 4,
            Padding = new Padding(12),
        };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 44f));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        layout.Controls.Add(
            new Label
            {
                Dock = DockStyle.Fill,
                Name = "labelMallDescription",
                Text = FunSro.Core.Components.LanguageManager.Text("Mall.Description", "Products come from the current client's Item Mall (F10). Select items and packages per batch (1\u201310). Purchase only when depleted and Training is running."),
            },
            0,
            0
        );

        var filterPanel = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false,
            AutoSize = true,
            Padding = new Padding(0, 2, 0, 6),
        };

        filterPanel.Controls.Add(
            new Label
            {
                Text = FunSro.Core.Components.LanguageManager.Text("Mall.TabCaption", "Tab:"),
                AutoSize = true,
                Anchor = AnchorStyles.Left,
                Margin = new Padding(0, 6, 4, 0),
            }
        );

        _tabFilter = new ComboBox
        {
            DropDownStyle = ComboBoxStyle.DropDownList,
            Width = 230,
            Anchor = AnchorStyles.Left,
            Margin = new Padding(0, 2, 12, 0),
        };
        _tabFilter.FormattingEnabled = true;
        _tabFilter.Format += (_, e) => { if (e.ListItem as string == AllTabs) e.Value = FunSro.Core.Components.LanguageManager.Text("Mall.All", "All"); };
        _tabFilter.SelectedIndexChanged += (_, _) => RebuildRows();
        filterPanel.Controls.Add(_tabFilter);

        filterPanel.Controls.Add(
            new Label
            {
                Text = FunSro.Core.Components.LanguageManager.Text("Mall.Search", "Search:"),
                AutoSize = true,
                Anchor = AnchorStyles.Left,
                Margin = new Padding(0, 6, 4, 0),
            }
        );

        _searchBox = new TextBox
        {
            Width = 200,
            Anchor = AnchorStyles.Left,
            Margin = new Padding(0, 2, 12, 0),
        };
        _searchBox.TextChanged += (_, _) => RebuildRows();
        filterPanel.Controls.Add(_searchBox);

        _countLabel = new Label
        {
            AutoSize = true,
            Anchor = AnchorStyles.Left,
            Margin = new Padding(0, 6, 0, 0),
        };
        filterPanel.Controls.Add(_countLabel);

        layout.Controls.Add(filterPanel, 0, 1);

        var scroll = new Panel { Dock = DockStyle.Fill, AutoScroll = true };
        _rowsPanel = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            ColumnCount = 7,
            RowCount = 1,
        };
        _rowsPanel.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 40f));
        _rowsPanel.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 36f));
        _rowsPanel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
        _rowsPanel.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 150f));
        _rowsPanel.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 72f));
        _rowsPanel.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 104f));
        _rowsPanel.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 64f));
        scroll.Controls.Add(_rowsPanel);
        layout.Controls.Add(scroll, 0, 2);

        var footer = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = true,
            AutoSize = true,
        };

        _armButton = new Button
        {
            AutoSize = true,
            Text = FunSro.Core.Components.LanguageManager.Text("Legacy.VipMallView.86abfccfcd", "Enable auto purchase"),
            Enabled = false,
        };
        _armButton.Click += OnArmClick;

        var stopButton = new Button { AutoSize = true, Text = FunSro.Core.Components.LanguageManager.Text("Legacy.VipMallView.f1a0b4c800", "Stop") };
        stopButton.Click += OnStopClick;

        var reloadButton = new Button { AutoSize = true, Text = FunSro.Core.Components.LanguageManager.Text("Legacy.VipMallView.51a5bf4ff0", "Reload F10") };
        reloadButton.Click += (_, _) => ReloadProducts();

        _statusLabel = new Label
        {
            AutoSize = true,
            MaximumSize = new Size(620, 0),
            Name = "labelMallStatus",
            Text = FunSro.Core.Components.LanguageManager.TranslateRenderedText(VipRepairMall.Status),
        };

        footer.Controls.Add(_armButton);
        footer.Controls.Add(stopButton);
        footer.Controls.Add(reloadButton);
        footer.SetFlowBreak(reloadButton, true);
        footer.Controls.Add(_statusLabel);
        layout.Controls.Add(footer, 0, 3);

        Controls.Add(layout);

        _refreshTimer = new Timer { Interval = RefreshInterval };
        _refreshTimer.Tick += (_, _) => UpdateState();
        _refreshTimer.Start();

        ReloadProducts();
    }

    /// <summary>
    ///     Reloads the product data from the game files and rebuilds the product rows.
    /// </summary>
    public void ReloadProducts()
    {
        if (IsDisposed)
            return;

        VipRepairMall.LoadProducts();
        RebuildFromCatalog();
    }

    /// <summary>
    ///     Rebuilds the rows from the catalogue that is already loaded. Must run on the UI thread.
    /// </summary>
    private void RebuildFromCatalog()
    {
        if (IsDisposed)
            return;

        _catalogVersion = VipRepairMall.CatalogVersion;
        RebuildTabFilter();
        RebuildRows();
    }

    /// <summary>
    ///     Reloads the view from any thread. The game data is loaded by a background worker, so the
    ///     control tree must only be rebuilt on the UI thread.
    /// </summary>
    public void RequestReload()
    {
        if (IsDisposed)
            return;

        // Control.InvokeRequired is false while the handle is not created yet, which would rebuild
        // the control tree on the loader thread. The captured UI context is always reliable.
        if (_uiContext == null || ReferenceEquals(SynchronizationContext.Current, _uiContext))
        {
            RebuildFromCatalog();

            return;
        }

        _uiContext.Post(
            _ =>
            {
                if (!IsDisposed)
                    RebuildFromCatalog();
            },
            null
        );
    }

    /// <inheritdoc />
    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _refreshTimer.Stop();
            _refreshTimer.Dispose();
            _toolTip.Dispose();
        }

        base.Dispose(disposing);
    }

    /// <summary>
    ///     Fills the tab filter with the tabs of the current Item Mall and keeps the selection when
    ///     the tab still exists.
    /// </summary>
    private void RebuildTabFilter()
    {
        var selected = _tabFilter.SelectedItem as string ?? AllTabs;

        _loading = true;

        try
        {
            _tabFilter.Items.Clear();
            _tabFilter.Items.Add(AllTabs);

            foreach (
                var tab in VipRepairMall
                    .Products.Select(product => product.TabName)
                    .Where(tab => !string.IsNullOrWhiteSpace(tab))
                    .Distinct()
                    .OrderBy(tab => tab)
            )
            {
                _tabFilter.Items.Add(tab);
            }

            _tabFilter.SelectedItem = _tabFilter.Items.Contains(selected) ? selected : AllTabs;
        }
        finally
        {
            _loading = false;
        }
    }

    private IEnumerable<VipRepairMall.Product> GetFilteredProducts()
    {
        IEnumerable<VipRepairMall.Product> products = VipRepairMall.Products;

        if (_tabFilter.SelectedItem is string tab && tab != AllTabs)
            products = products.Where(product => product.TabName == tab);

        var search = _searchBox.Text?.Trim();

        if (!string.IsNullOrEmpty(search))
        {
            products = products.Where(
                product =>
                    (product.Name ?? string.Empty).IndexOf(search, StringComparison.CurrentCultureIgnoreCase) >= 0
                    || (product.ItemCode ?? string.Empty).IndexOf(search, StringComparison.OrdinalIgnoreCase) >= 0
            );
        }

        return products;
    }

    private void RebuildRows()
    {
        if (_loading || IsDisposed)
            return;

        _loading = true;

        try
        {
            _rowsPanel.SuspendLayout();

            // Dispose the previous row controls: Controls.Clear() only detaches them, and every
            // control owns a native window handle.
            foreach (Control control in _rowsPanel.Controls)
                control.Dispose();

            _rowsPanel.Controls.Clear();
            _rowsPanel.RowStyles.Clear();
            _rowsPanel.RowCount = 1;
            _rowsPanel.RowStyles.Add(new RowStyle(SizeType.Absolute, 26f));
            _rows.Clear();

            AddHeader(FunSro.Core.Components.LanguageManager.Text("Legacy.VipMallView.26b507287e", "Select"), 0);
            AddHeader(string.Empty, 1);
            AddHeader(FunSro.Core.Components.LanguageManager.Text("Legacy.VipMallView.a62825ae69", "Item name"), 2);
            AddHeader(FunSro.Core.Components.LanguageManager.Text("Mall.Tab", "Tab"), 3);
            AddHeader(FunSro.Core.Components.LanguageManager.Text("Legacy.VipMallView.e031e170d9", "Packages"), 4);
            AddHeader(FunSro.Core.Components.LanguageManager.Text("Mall.Owned", "Owned"), 5);
            AddHeader(FunSro.Core.Components.LanguageManager.Text("Mall.Premium", "x2HH ticket"), 6);

            foreach (var product in GetFilteredProducts())
            {
                var premium = VipRepairMall.IsPremium(product);
                var selected = VipRepairMall.IsSelected(product);
                var packages = premium ? 1 : VipRepairMall.GetSelectedPackages(product);

                var row = new ProductRow(
                    product,
                    new CheckBox { AutoSize = true, Anchor = AnchorStyles.None, Checked = selected },
                    new NumUpDown
                    {
                        Minimum = 1,
                        Maximum = 10,
                        Value = packages,
                        Width = 62,
                        Anchor = AnchorStyles.None,
                    },
                    new Label
                    {
                        Text = product.Name,
                        AutoEllipsis = true,
                        Dock = DockStyle.Fill,
                        TextAlign = ContentAlignment.MiddleLeft,
                    },
                    new Label
                    {
                        Text = product.TabName,
                        AutoEllipsis = true,
                        Dock = DockStyle.Fill,
                        TextAlign = ContentAlignment.MiddleLeft,
                        ForeColor = SystemColors.GrayText,
                    },
                    new Label { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft },
                    new PictureBox
                    {
                        Size = new Size(24, 24),
                        Anchor = AnchorStyles.None,
                        SizeMode = PictureBoxSizeMode.Zoom,
                    },
                    new CheckBox
                    {
                        AutoSize = true,
                        Anchor = AnchorStyles.None,
                        Checked = premium,
                        Enabled = CanBePremiumTicket(product),
                    }
                );

                _rows.Add(row);

                var index = _rowsPanel.RowCount++;
                _rowsPanel.RowStyles.Add(new RowStyle(SizeType.Absolute, 35f));
                _rowsPanel.Controls.Add(row.Selected, 0, index);
                _rowsPanel.Controls.Add(row.Icon, 1, index);
                _rowsPanel.Controls.Add(row.NameLabel, 2, index);
                _rowsPanel.Controls.Add(row.TabLabel, 3, index);
                _rowsPanel.Controls.Add(row.Packages, 4, index);
                _rowsPanel.Controls.Add(row.StateLabel, 5, index);
                _rowsPanel.Controls.Add(row.Premium, 6, index);

                LoadIcon(row);

                var description = DescribeProduct(product);
                _toolTip.SetToolTip(row.NameLabel, description);
                _toolTip.SetToolTip(row.Icon, description);
                _toolTip.SetToolTip(row.TabLabel, description);
                _toolTip.SetToolTip(
                    row.Premium,
                    FunSro.Core.Components.LanguageManager.Text("Legacy.VipMallView.3dff4a537f", "Mark as the server's premium ticket (x2HH); select one only.")
                );

                // The whole row is a hit target: a user that clicks the name or the icon toggles the
                // selection instead of having to hit the small check box.
                row.NameLabel.Cursor = Cursors.Hand;
                row.NameLabel.Click += (_, _) => ToggleSelection(row);
                row.Icon.Cursor = Cursors.Hand;
                row.Icon.Click += (_, _) => ToggleSelection(row);

                row.Selected.CheckedChanged += (_, _) => OnSelectionChanged(row);
                row.Packages.ValueChanged += (_, _) => OnSelectionChanged(row);
                row.Premium.CheckedChanged += (_, _) => OnPremiumChanged(row);
            }
        }
        finally
        {
            _rowsPanel.ResumeLayout();
            _loading = false;
        }

        Log.Debug(
            $"[ItemMall] View reloaded: {_rows.Count} product row(s) of {VipRepairMall.Products.Count}, "
                + $"{_rows.Count(row => !row.Product.Available)} unavailable."
        );

        UpdateState();
    }

    private void AddHeader(string text, int column)
    {
        _rowsPanel.Controls.Add(
            new Label
            {
                Text = text,
                AutoSize = true,
                Font = new Font(Font, FontStyle.Bold),
                Anchor = AnchorStyles.Left,
            },
            column,
            0
        );
    }

    private static void LoadIcon(ProductRow row)
    {
        if (row.Product.Item == null)
            return;

        try
        {
            var imageList = ListViewExtensions.StaticItemsImageList;

            if (!imageList.Images.ContainsKey(row.Product.ItemCode))
                imageList.Images.Add(row.Product.ItemCode, row.Product.Item.GetIcon());

            row.Icon.Image = imageList.Images[row.Product.ItemCode];
        }
        catch
        {
            // The icon is decorative; a missing image must not break the view.
        }
    }

    private static string DescribeProduct(VipRepairMall.Product product)
    {
        var text = product.Available
            ? FunSro.Core.Components.LanguageManager.Text("Legacy.VipMallView.70797456ca", "{0}: {1} items per package.", product.Name, product.BundleSize)
            : product.Error ?? string.Empty;

        text += Environment.NewLine + "Tab: " + product.TabName;
        text += Environment.NewLine + FunSro.Core.Components.LanguageManager.Text("Mall.Code", "Code: ") + product.PackageCode;

        if (VipRepairMall.IsPremium(product))
            text += Environment.NewLine + FunSro.Core.Components.LanguageManager.Text("Legacy.VipMallView.8bc6d77503", "Premium ticket (x2HH): use first; buy one package per batch.");

        return text;
    }

    /// <summary>
    ///     Only single-use mall items (time service tickets, extensions) can be the x2HH ticket.
    /// </summary>
    private static bool CanBePremiumTicket(VipRepairMall.Product product)
    {
        return product.Item != null && product.CanAutoBuy && product.Item.MaxStack == 1;
    }

    /// <summary>
    ///     Toggles the selection of a row when the player clicks anywhere on it.
    /// </summary>
    private static void ToggleSelection(ProductRow row)
    {
        if (!row.Selected.Enabled)
            return;

        row.Selected.Checked = !row.Selected.Checked;
    }

    private void OnSelectionChanged(ProductRow row)
    {
        if (_loading || _syncing)
            return;

        var packages = VipRepairMall.IsPremium(row.Product) ? 1 : (int)row.Packages.Value;

        VipRepairMall.SetSelection(row.Product, row.Selected.Checked, packages);

        if (!Game.Ready)
        {
            UpdateState();

            return;
        }

        VipRepairMall.Stop(FunSro.Core.Components.LanguageManager.Text("Legacy.VipMallView.e47f0bb148", "Item Mall selection updated; auto purchase resumes with Training."));

        if (Kernel.Bot.Running)
            VipRepairMall.RestoreSelections();

        UpdateState();
    }

    private void OnPremiumChanged(ProductRow row)
    {
        if (_loading || _syncing)
            return;

        VipRepairMall.SetPremiumPackage(row.Premium.Checked ? row.Product : null);

        if (Game.Ready)
        {
            VipRepairMall.Stop(FunSro.Core.Components.LanguageManager.Text("Legacy.VipMallView.45eb34e1f7", "Premium ticket changed; auto purchase resumes with Training."));

            if (Kernel.Bot.Running)
                VipRepairMall.RestoreSelections();
        }

        UpdateState();
    }

    private void OnArmClick(object sender, EventArgs e)
    {
        // Arm everything that is selected in the configuration, not only the rows that are visible
        // through the current tab filter.
        var selected = VipRepairMall
            .Products.Where(product => product.Available && VipRepairMall.IsSelected(product))
            .ToArray();

        if (selected.Length == 0)
        {
            MessageBox.Show(
                this,
                FunSro.Core.Components.LanguageManager.Text("Legacy.VipMallView.ba06baa5d2", "Select at least one item for auto purchase."),
                "Item Mall",
                MessageBoxButtons.OK,
                MessageBoxIcon.Information
            );

            return;
        }

        var summary = string.Join(
            Environment.NewLine,
            selected.Select(
                product =>
                    $"- {product.Name} x{(
                        VipRepairMall.IsPremium(product) ? 1 : VipRepairMall.GetSelectedPackages(product)
                    )}"
            )
        );

        var answer = MessageBox.Show(
            this,
            FunSro.Core.Components.LanguageManager.Text("Legacy.VipMallView.d86fa58c33", "Enable auto purchase for these items?{0}{1}{2}", Environment.NewLine, Environment.NewLine, summary)
                + FunSro.Core.Components.LanguageManager.Text("Legacy.VipMallView.c7912f7856", "{0}{1}Purchase only when depleted and Training is running.", Environment.NewLine, Environment.NewLine),
            "Item Mall",
            MessageBoxButtons.YesNo,
            MessageBoxIcon.Question
        );

        if (answer != DialogResult.Yes)
            return;

        var selections = selected.ToDictionary(
            product => product.PackageCode,
            product => VipRepairMall.IsPremium(product) ? 1 : VipRepairMall.GetSelectedPackages(product)
        );

        if (!VipRepairMall.Arm(selections))
        {
            MessageBox.Show(
                this,
                FunSro.Core.Components.LanguageManager.Text("Legacy.VipMallView.56b8c4af04", "Cannot enable auto purchase.{0}{1}{2}", Environment.NewLine, Environment.NewLine, VipRepairMall.Status),
                "Item Mall",
                MessageBoxButtons.OK,
                MessageBoxIcon.Warning
            );
        }

        UpdateState();
    }

    private void OnStopClick(object sender, EventArgs e)
    {
        VipRepairMall.Stop(FunSro.Core.Components.LanguageManager.Text("Legacy.VipMallView.2d012ee312", "Auto purchase stopped by request."));
        UpdateState();
    }

    private void UpdateState()
    {
        if (IsDisposed)
            return;

        try
        {
            // The game data is loaded in the background after the plugins were created: pick the
            // catalogue up as soon as it is available.
            if (_catalogVersion != VipRepairMall.CatalogVersion)
            {
                RebuildFromCatalog();

                return;
            }

            var canConfigure = Game.Ready && !VipRepairMall.Busy;
            var armed = VipRepairMall.Armed;

            _armButton.Enabled =
                canConfigure
                && !armed
                && VipRepairMall.Products.Any(
                    product => product.Available && VipRepairMall.IsSelected(product)
                );

            _countLabel.Text =
                FunSro.Core.Components.LanguageManager.Text("Mall.CountWithTabs", "{0}/{1} items · {2} tabs", _rows.Count, VipRepairMall.Products.Count, _tabFilter.Items.Count - 1);

            // A client whose reference data could not be resolved would otherwise show an empty
            // list without telling the player why nothing can be selected.
            _statusLabel.Text =
                Game.Ready && _rows.Count == 0 && VipRepairMall.Products.Count == 0
                    ? FunSro.Core.Components.LanguageManager.Text("Legacy.VipMallView.ce91a8560e", "Cannot read Item Mall data; see [ItemMall] log.")
                    : FunSro.Core.Components.LanguageManager.TranslateRenderedText(VipRepairMall.Status);

            _syncing = true;

            try
            {
                foreach (var row in _rows)
                {
                    var product = row.Product;
                    var buyable = product.Available && VipRepairMall.CanBuy(product);
                    var premium = VipRepairMall.IsPremium(product);

                    if (row.Premium.Checked != premium)
                        row.Premium.Checked = premium;

                    row.Selected.Enabled = canConfigure && (buyable || row.Selected.Checked);
                    row.Premium.Enabled = canConfigure && CanBePremiumTicket(product);
                    row.Packages.Enabled = canConfigure && buyable && !premium;

                    // The premium ticket is always bought one package at a time.
                    if (premium && row.Packages.Value != 1)
                        row.Packages.Value = 1;

                    row.NameLabel.ForeColor = buyable ? SystemColors.ControlText : SystemColors.GrayText;
                    row.StateLabel.Text = GetStateText(product, buyable);
                }
            }
            finally
            {
                _syncing = false;
            }
        }
        catch
        {
            // The view is refreshed by a timer; a transient read error must not crash the UI.
        }
    }

    private static string GetStateText(VipRepairMall.Product product, bool buyable)
    {
        if (!product.Available)
            return FunSro.Core.Components.LanguageManager.Text("Legacy.VipMallView.a276ce6360", "Unavailable");

        if (!Game.Ready)
            return "—";

        if (!buyable)
            return FunSro.Core.Components.LanguageManager.Text("Legacy.VipMallView.418786bb12", "Incompatible");

        if (VipRepairMall.IsPremium(product) && VipRepairMall.HasPremiumBuff())
            return FunSro.Core.Components.LanguageManager.Text("Legacy.VipMallView.b4bd82ce7c", "Enabled");

        return VipRepairMall.Count(product).ToString("N0");
    }

    /// <summary>
    ///     Controls of a single product row.
    /// </summary>
    private sealed class ProductRow
    {
        public ProductRow(
            VipRepairMall.Product product,
            CheckBox selected,
            NumUpDown packages,
            Label nameLabel,
            Label tabLabel,
            Label stateLabel,
            PictureBox icon,
            CheckBox premium
        )
        {
            Product = product;
            Selected = selected;
            Packages = packages;
            NameLabel = nameLabel;
            TabLabel = tabLabel;
            StateLabel = stateLabel;
            Icon = icon;
            Premium = premium;
        }

        public VipRepairMall.Product Product { get; }

        public CheckBox Selected { get; }

        public NumUpDown Packages { get; }

        public Label NameLabel { get; }

        public Label TabLabel { get; }

        public Label StateLabel { get; }

        public PictureBox Icon { get; }

        public CheckBox Premium { get; }
    }
}
#endif
