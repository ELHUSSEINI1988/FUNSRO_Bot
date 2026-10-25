using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Windows.Forms;
using TNBot.Core;
using TNBot.Core.Client;
using TNBot.Core.Client.ReferenceObjects;
using TNBot.Core.Components;
using TNBot.Core.Event;
using TNBot.Core.Extensions;
using TNBot.Core.Objects;
using TNBot.Core.Objects.Spawn;
using TNBot.Map.Renderer;
using TNBot.NavMeshApi.Dungeon;
using SDUI.Controls;
using Region = TNBot.Core.Objects.Region;

namespace TNBot.Map.Views;

[ToolboxItem(false)]
public partial class Main : DoubleBufferedControl
{
    /// <summary>
    ///     The grid size
    /// </summary>
    private const int GridSize = 3;

    /// <summary>
    ///     The Sector Image Size
    /// </summary>
    private const int SectorSize = 256;

    /// <summary>
    ///     The cached Images
    /// </summary>
    private readonly Dictionary<string, Image> _cachedImages;

    /// <summary>
    ///     The current sector graphic
    /// </summary>
    private Image _currentSectorGraphic;

    /// <summary>
    ///     The X Sector identifier
    /// </summary>
    private byte _currentXSec;

    /// <summary>
    ///     The Y Sector identifier
    /// </summary>
    private byte _currentYSec;

    /// <summary>
    ///     The map points
    /// </summary>
    private Image[] _mapEntityImages;

    /// <summary>
    ///     The Zoom identifier
    /// </summary>
    private readonly float _scale = SectorSize / 192.0f;

    /// <summary>
    ///     Zoom limits and step for the minimap tab.
    /// </summary>
    private const float MinZoom = 0.75f;

    private const float MaxZoom = 3f;
    private const float ZoomStep = 0.1f;

    /// <summary>
    ///     Current minimap zoom multiplier.
    /// </summary>
    private float _zoom = 1f;

    private System.Windows.Forms.Panel _zoomPanel;
    private System.Windows.Forms.Label _zoomLabel;
    private System.Windows.Forms.Button _zoomOutButton;
    private System.Windows.Forms.Button _zoomInButton;
    private System.Windows.Forms.Button _zoomResetButton;
    private MapZoomWheelFilter _zoomWheelFilter;

    /// <summary>
    ///     <inheritdoc />
    /// </summary>
    private BufferedGraphics bufferedGraphics;

    /// <summary>
    ///     <inheritdoc />
    /// </summary>
    private readonly BufferedGraphicsContext bufferedGraphicsContext;

    private readonly NavMeshRenderer _navMeshRenderer;

    /// <summary>
    /// The region name
    /// </summary>
    private string _regionName;

    /// <summary>
    ///     Auxiliary variable to auto select unique
    /// </summary>
    private bool _autoSelectUnqiue = false;

    /// <summary>
    ///     Auxiliary variable, so sound is only played once if unique is spotted.
    /// </summary>
    private bool _isUniqueSpotted = false;

    /// <summary>
    ///     Initializes a new instance of the <see cref="Main" /> class.
    /// </summary>
    public Main()
    {
        InitializeComponent();
        if (DesignMode)
            return;

        _cachedImages ??= new();

        InitializeMapZoomControls();

        EventManager.SubscribeEvent("OnEnterGame", OnEnterGame);

        bufferedGraphicsContext = BufferedGraphicsManager.Current;
        bufferedGraphicsContext.MaximumBuffer = new Size(mapCanvas.Width + 1, mapCanvas.Height + 1);
        bufferedGraphics = bufferedGraphicsContext.Allocate(mapCanvas.CreateGraphics(), mapCanvas.ClientRectangle);

        // All
        comboViewType.SelectedIndex = 6;
        checkEnableCollisions.Checked = Kernel.EnableCollisionDetection;
        tabNavMeshViewer.Visible = Kernel.Debug;

        if (Kernel.Debug)
        {
            _navMeshRenderer = new NavMeshRenderer() { Dock = DockStyle.Fill };

            panelNavMeshRendererCanvas.Controls.Add(_navMeshRenderer);
            labelSectorInfo.Visible = true;
        }
    }

    #region Zoom controls

    /// <summary>
    ///     Builds the zoom bar without touching the designer file.
    /// </summary>
    private void InitializeMapZoomControls()
    {
        _zoom = Math.Clamp(PlayerConfig.Get("TNBot.Map.Zoom", 1f), MinZoom, MaxZoom);

        _zoomPanel = new System.Windows.Forms.Panel
        {
            Dock = DockStyle.Bottom,
            Height = 30,
            BackColor = Color.FromArgb(32, 32, 32),
        };

        _zoomOutButton = CreateZoomButton("-", 4, 28);
        _zoomLabel = new System.Windows.Forms.Label
        {
            AutoSize = false,
            Location = new Point(36, 4),
            Size = new Size(70, 22),
            TextAlign = ContentAlignment.MiddleCenter,
            ForeColor = Color.White,
            BackColor = Color.Transparent,
        };
        _zoomInButton = CreateZoomButton("+", 110, 28);
        _zoomResetButton = CreateZoomButton("100%", 142, 54);

        _zoomOutButton.Click += ZoomOut_Click;
        _zoomInButton.Click += ZoomIn_Click;
        _zoomResetButton.Click += ZoomReset_Click;

        _zoomPanel.Controls.Add(_zoomOutButton);
        _zoomPanel.Controls.Add(_zoomLabel);
        _zoomPanel.Controls.Add(_zoomInButton);
        _zoomPanel.Controls.Add(_zoomResetButton);

        mapCanvas.Controls.Add(_zoomPanel);
        mapCanvas.MouseWheel += MapCanvas_MouseWheel;

        _zoomWheelFilter = new MapZoomWheelFilter(
            mapCanvas,
            delta => SetZoom(_zoom + Math.Sign(delta) * ZoomStep)
        );
        Application.AddMessageFilter(_zoomWheelFilter);
        Disposed += (_, _) => Application.RemoveMessageFilter(_zoomWheelFilter);

        UpdateZoomLabel();
    }

    private static System.Windows.Forms.Button CreateZoomButton(string text, int x, int width)
    {
        return new System.Windows.Forms.Button
        {
            Text = text,
            Location = new Point(x, 4),
            Size = new Size(width, 22),
            FlatStyle = FlatStyle.Flat,
            FlatAppearance = { BorderSize = 0 },
            BackColor = Color.FromArgb(60, 60, 60),
            ForeColor = Color.White,
            TabStop = false,
            Cursor = Cursors.Hand,
        };
    }

    private void ZoomOut_Click(object sender, EventArgs e)
    {
        SetZoom(_zoom - ZoomStep);
    }

    private void ZoomIn_Click(object sender, EventArgs e)
    {
        SetZoom(_zoom + ZoomStep);
    }

    private void ZoomReset_Click(object sender, EventArgs e)
    {
        SetZoom(1f);
    }

    private void MapCanvas_MouseWheel(object sender, MouseEventArgs e)
    {
        if (e.Delta == 0)
            return;

        SetZoom(_zoom + Math.Sign(e.Delta) * ZoomStep);

        if (e is HandledMouseEventArgs handled)
            handled.Handled = true;
    }

    private void SetZoom(float zoom)
    {
        zoom = Math.Clamp(zoom, MinZoom, MaxZoom);
        if (Math.Abs(_zoom - zoom) < 0.001f)
            return;

        _zoom = zoom;
        UpdateZoomLabel();
        PlayerConfig.Set("TNBot.Map.Zoom", _zoom);
        mapCanvas.Invalidate();
    }

    private void UpdateZoomLabel()
    {
        if (_zoomLabel != null)
            _zoomLabel.Text = $"Zoom {_zoom * 100f:0}%";
    }

    #endregion Zoom controls

    #region Core Handlers

    private void OnEnterGame()
    {
        _cachedImages.Clear();

        _zoom = Math.Clamp(PlayerConfig.Get("TNBot.Map.Zoom", 1f), MinZoom, MaxZoom);
        UpdateZoomLabel();

        if (_mapEntityImages == null)
            _mapEntityImages = new[]
            {
                Game.MediaPk2.GetFile("interface\\minimap\\mm_sign_character.ddj").ToImage(),
                Game.MediaPk2.GetFile("interface\\minimap\\mm_sign_animal.ddj").ToImage(),
                Game.MediaPk2.GetFile("interface\\minimap\\mm_sign_npc.ddj").ToImage(),
                Game.MediaPk2.GetFile("interface\\minimap\\mm_sign_otherplayer.ddj").ToImage(),
                Game.MediaPk2.GetFile("interface\\minimap\\mm_sign_monster.ddj").ToImage(),
                Game.MediaPk2.GetFile("interface\\minimap\\mm_sign_unique.ddj").ToImage(),
                Game.MediaPk2.GetFile("interface\\minimap\\mm_sign_party.ddj").ToImage(),
                Game.MediaPk2.GetFile("interface\\minimap\\mm_sign_unique.ddj").ToImage(),
            };
    }

    #endregion Core Handlers

    /// <summary>
    ///     Adds the grid item.
    /// </summary>
    /// <param name="name">The name.</param>
    /// <param name="type">The type.</param>
    /// <param name="level">The level.</param>
    /// <param name="position"></param>
    private void AddGridItem(string name, string type, byte level, Position position)
    {
        if (lvMonster.InvokeRequired)
        {
            lvMonster.Invoke(() => AddGridItem(name, type, level, position));
            return;
        }

        if (string.IsNullOrWhiteSpace(name))
            name = LanguageManager.GetLang("NoName");

        var item = new ListViewItem(name);
        item.SubItems.Add(type);
        item.SubItems.Add(level.ToString());
        item.SubItems.Add(position.ToString());
        lvMonster.Items.Add(item);
    }

    /// <summary>
    ///     Draws the point at.
    /// </summary>
    private void DrawPointAt(Graphics gfx, Position position, int entityIndex)
    {
        var distanceToPosition = position.DistanceToPlayer();
        if (distanceToPosition > 150)
            return;

        try
        {
            var x = GetMapX(position);
            var y = GetMapY(position);

            using var img = (Image)_mapEntityImages[entityIndex].Clone();

            if (entityIndex == 0)
                gfx.DrawImage(
                    RotateImage(img, Geometry.RadianToDegree(Game.Player.Movement.Angle)),
                    x - img.Width / 2,
                    y - img.Height / 2
                );
            else
                gfx.DrawImage(img, x - img.Width / 2, y - img.Height / 2);
        }
        catch { }
    }

    private void DrawRectangleAt(Graphics gfx, Position position, Brush brush, Size size, string label = "")
    {
        var distanceToPosition = position.DistanceToPlayer();
        if (distanceToPosition > 150)
            return;

        try
        {
            var x = GetMapX(position);
            var y = GetMapY(position);

            if (!string.IsNullOrEmpty(label))
                gfx.DrawString(label, Font, brush, x + size.Width, y - size.Width / 2);

            gfx.FillRectangle(brush, new RectangleF(new PointF(x, y), size));
        }
        catch { }
    }

    private void DrawLineAt(Graphics gfx, Position source, Position destination, Pen color)
    {
        var distanceToPositionA = source.DistanceToPlayer();
        var distanceToPositionB = destination.DistanceToPlayer();
        if (distanceToPositionA > 150 || distanceToPositionB > 150)
            return;

        var srcX = GetMapX(source);
        var srcY = GetMapY(source);
        var destinationX = GetMapX(destination);
        var destinationY = GetMapY(destination);

        gfx.DrawLine(color, srcX, srcY, destinationX, destinationY);
    }

    private void DrawCircleAt(Graphics gfx, Position position, Color color, int diameter)
    {
        var distanceToPosition = position.DistanceToPlayer();
        if (distanceToPosition > 150)
            return;

        try
        {
            var x = GetMapX(position);
            var y = GetMapY(position);

            using var brush = new SolidBrush(color);

            var diameterF = diameter * _scale * _zoom;
            var point = new PointF(x - diameterF / 2, y - diameterF / 2);

            gfx.FillEllipse(brush, new RectangleF(point, new SizeF(diameterF, diameterF)));
            gfx.DrawEllipse(new Pen(color), new RectangleF(point, new SizeF(diameterF, diameterF)));
        }
        catch { }
    }

    /// <summary>
    ///     Fills the grid.
    /// </summary>
    private void PopulateMapAndGrid(Graphics graphics)
    {
        int topIndex = lvMonster.TopItem?.Index ?? 0;
        int selectedIndex = lvMonster.SelectedIndices.Count > 0 ? lvMonster.SelectedIndices[0] : -1;

        lvMonster.BeginUpdate();
        lvMonster.Items.Clear();

        try
        {
            if (Game.Player.Movement.HasDestination)
            {
                graphics.SmoothingMode = SmoothingMode.HighQuality;
                using var pen = new Pen(Color.BlanchedAlmond, 1);
                pen.DashStyle = DashStyle.Dot;
                DrawLineAt(graphics, Game.Player.Movement.Source, Game.Player.Movement.Destination, pen);

                DrawCircleAt(graphics, Game.Player.Movement.Destination, Color.PaleGreen, 4);
                graphics.SmoothingMode = SmoothingMode.HighSpeed;
            }

            //Draw walk script
            if (ScriptManager.Running)
            {
                var walkScript = ScriptManager.GetWalkScript();
                for (var i = 0; i < walkScript.Count; i++)
                {
                    var nextPosition = walkScript[i];

                    DrawLineAt(graphics, i != 0 ? walkScript[i - 1] : nextPosition, nextPosition, Pens.LightBlue);
                    DrawCircleAt(graphics, nextPosition, Color.CornflowerBlue.Alpha(150), 4);
                }
            }

            if (Kernel.Bot.Running)
            {
                var position = Kernel.Bot.Botbase.Area.Position;
                var radius = Kernel.Bot.Botbase.Area.Radius;

                DrawCircleAt(graphics, position, Color.DarkRed.Alpha(100), radius * 2);
                DrawCircleAt(graphics, position, Color.LawnGreen.Alpha(50), radius);
            }

            if (comboViewType.SelectedIndex == 0 || comboViewType.SelectedIndex == 6)
                if (SpawnManager.TryGetEntities<SpawnedMonster>(out var monsters))
                    foreach (var entry in monsters)
                    {
                        AddGridItem(
                            entry.Record.GetRealName(),
                            entry.Rarity.GetName(),
                            entry.Record.Level,
                            entry.Movement.Source
                        );

                        if (Game.SelectedEntity?.UniqueId == entry.UniqueId)
                            DrawCircleAt(graphics, entry.Position, Color.Wheat.Alpha(100), 6);

                        if (entry.Rarity == MonsterRarity.Unique || entry.Rarity == MonsterRarity.Unique2)
                            DrawPointAt(graphics, entry.Position, 5);
                        else
                            DrawPointAt(graphics, entry.Position, 4);
                    }

            if (comboViewType.SelectedIndex == 4 || comboViewType.SelectedIndex == 6)
                if (SpawnManager.TryGetEntities<SpawnedCos>(out var coses))
                    foreach (var entry in coses)
                        // Avoid painting vehicles from main player
                        if (Game.Player.Vehicle?.UniqueId != entry.UniqueId)
                        {
                            AddGridItem(entry.Name, entry.Record?.GetRealName(), entry.Record.Level, entry.Movement.Source);
                            DrawPointAt(graphics, entry.Movement.Source, 1);
                        }

            if (comboViewType.SelectedIndex == 2 || comboViewType.SelectedIndex == 6)
                if (Game.Party != null && Game.Party.Members != null)
                    foreach (var member in Game.Party.Members.ToArray())
                    {
                        if (Game.Player.Position.DistanceTo(member.Position) > 50)
                            continue;

                        if (member.Name == Game.Player.Name)
                            continue;

                        DrawPointAt(graphics, member.Position, 6);
                        AddGridItem(member.Name, "Party Member", member.Level, member.Position);
                    }

            if (comboViewType.SelectedIndex == 1 || comboViewType.SelectedIndex == 6)
                if (SpawnManager.TryGetEntities<SpawnedPlayer>(out var players))
                    foreach (var entry in players)
                    {
                        if (
                            Game.Party != null
                            && Game.Party.Members != null
                            && Game.Party.GetMemberByName(entry.Name) != null
                        )
                            continue;

                        AddGridItem(entry.Name, "Player", 0, entry.Movement.Source);
                        DrawPointAt(graphics, entry.Movement.Source, 3);
                    }

            if (comboViewType.SelectedIndex == 3 || comboViewType.SelectedIndex == 6)
                if (SpawnManager.TryGetEntities<SpawnedNpcNpc>(out var npcs))
                    foreach (var entry in npcs)
                    {
                        AddGridItem(
                            entry.Record.GetRealName(),
                            entry.UniqueId.ToString(),
                            entry.Record.Level,
                            entry.Movement.Source
                        );
                        DrawPointAt(graphics, entry.Movement.Source, 2);
                    }

            if (comboViewType.SelectedIndex == 5 || comboViewType.SelectedIndex == 6)
                if (SpawnManager.TryGetEntities<SpawnedPortal>(out var portals))
                    foreach (var entry in portals)
                    {
                        AddGridItem(entry.Record.GetRealName(), "Teleport", 0, entry.Movement.Source);
                        DrawPointAt(graphics, entry.Movement.Source, 7);
                    }
        }
        catch (Exception ex)
        {
            Log.Debug($"[Map] Render error: {ex.Message}");
        }

        lvMonster.EndUpdate();

        if (lvMonster.Items.Count > 0)
        {
            if (topIndex < lvMonster.Items.Count)
                lvMonster.TopItem = lvMonster.Items[topIndex];

            if (selectedIndex >= 0 && selectedIndex < lvMonster.Items.Count)
                lvMonster.Items[selectedIndex].Selected = true;
        }
    }

    private Image LoadSectorImage(string sectorImgName)
    {
        if (_cachedImages.ContainsKey(sectorImgName))
            return (Image)_cachedImages[sectorImgName].Clone();

        if (Game.MediaPk2.FileExists(sectorImgName) && Game.MediaPk2.TryGetFile(sectorImgName, out var file))
        {
            var img = file.ToImage();
            _cachedImages.Add(sectorImgName, img);

            return (Image)img.Clone();
        }

        return new Bitmap(SectorSize, SectorSize);
    }

    /// <summary>
    ///     Redraw the map image
    /// </summary>
    private void RedrawMap()
    {
        var size = mapCanvas.ClientSize;

        if (
            bufferedGraphicsContext.MaximumBuffer.Width < size.Width
            || bufferedGraphicsContext.MaximumBuffer.Height < size.Height
        )
        {
            bufferedGraphicsContext.MaximumBuffer = new Size(size.Width + 1, size.Height + 1);
        }

        if (
            bufferedGraphics == null
            || bufferedGraphics.Graphics.VisibleClipBounds.Width != size.Width
            || bufferedGraphics.Graphics.VisibleClipBounds.Height != size.Height
        )
        {
            bufferedGraphics?.Dispose();
            bufferedGraphics = bufferedGraphicsContext.Allocate(mapCanvas.CreateGraphics(), mapCanvas.ClientRectangle);
        }

        // Set layer path & sectors
        var p = Game.Player.Movement.Source;

        var tempX = p.Region.X;
        var tempY = p.Region.Y;

        if (p.Region.IsDungeon)
        {
            tempX = p.GetSectorFromOffset(p.XOffset);
            tempY = p.GetSectorFromOffset(p.YOffset);
        }

        if (tempX == _currentXSec && tempY == _currentYSec)
            return;

        _currentXSec = tempX;
        _currentYSec = tempY;

        if (_cachedImages.Count >= 25)
            _cachedImages.Clear();

        try
        {
            _currentSectorGraphic = new Bitmap(SectorSize * 3, SectorSize * 3, PixelFormat.Format32bppArgb);

            using var gfx = Graphics.FromImage(_currentSectorGraphic);
            gfx.InterpolationMode = InterpolationMode.Bicubic;

            var floorName = string.Empty;
            var dungeonName = string.Empty;
            if (p.Region.IsDungeon)
            {
                if (!p.TryGetNavMeshTransform(out var pTransform))
                    return;

                if (pTransform.Instance is not NavMeshInstBlock dungeonBlock)
                    return;

                if (dungeonBlock.Parent is not NavMeshDungeon dungeon)
                    return;

                floorName = dungeon.FloorStringIDs[dungeonBlock.FloorIndex]; //e.g "DH_A01_FLOOR01"
                var roomName = dungeon.RoomStringIDs[dungeonBlock.RoomIndex];
                var roomNameTranslated = Game.ReferenceManager.GetTranslation(roomName);

                _regionName = roomNameTranslated;
                dungeonName = RegionInfoManager.GetDungeonName(p.Region);
            }
            else
                _regionName = Game.ReferenceManager.GetTranslation(Game.Player.Position.Region.ToString());

            for (byte x = 0; x < GridSize; x++)
            {
                for (byte z = 0; z < GridSize; z++)
                {
                    var xSector = (byte)(_currentXSec + x - 1);
                    var ySector = (byte)(_currentYSec + z - 1);

                    var sectorImgName = GetMinimapFileName(new Region(xSector, ySector), dungeonName, floorName);
                    using var bitmap = LoadSectorImage(sectorImgName);
                    var pos = new Point(bitmap.Width * x, bitmap.Height * (GridSize - 1 - z));

                    gfx.DrawImage(bitmap, pos);

                    if (Kernel.Debug)
                    {
                        using var pen = new Pen(Color.Black);
                        pen.DashStyle = DashStyle.Dot;
                        gfx.DrawRectangle(pen, new Rectangle(pos, new Size(SectorSize, SectorSize)));
                    }
                }
            }
        }
        catch (Exception e)
        {
            Log.Warn($"Error in minimap: {e.Message}");
        }
    }

    private string GetMinimapFileName(Region region, string dungeonName, string floorName)
    {
        if (!string.IsNullOrWhiteSpace(dungeonName) && !string.IsNullOrWhiteSpace(floorName))
        {
            return $"minimap_d\\{dungeonName}\\{floorName}_{region.X}x{region.Y}.ddj";
        }

        return $"minimap\\{region.X}x{region.Y}.ddj";
    }

    private Bitmap RotateImage(Image image, float angle)
    {
        var sizedBitmap = new Bitmap(image.Width + 1, image.Height + 1);

        using (var matrix = new Matrix())
        {
            matrix.RotateAt(angle, new PointF(sizedBitmap.Width / 2, sizedBitmap.Height / 2));

            sizedBitmap.SetResolution(image.HorizontalResolution, image.VerticalResolution);

            using (var graphics = Graphics.FromImage(sizedBitmap))
            {
                graphics.Transform = matrix;
                graphics.InterpolationMode = InterpolationMode.Bicubic;
                graphics.DrawImage(image, 1, 1);
            }
        }

        sizedBitmap.RotateFlip(RotateFlipType.RotateNoneFlipY);

        return sizedBitmap;
    }

    private void DrawObjects(Graphics graphics)
    {
        if (_currentSectorGraphic != null)
        {
            graphics.InterpolationMode = InterpolationMode.Bicubic;
            graphics.SmoothingMode = SmoothingMode.HighSpeed;
            graphics.PixelOffsetMode = PixelOffsetMode.HighSpeed;
            graphics.CompositingQuality = CompositingQuality.HighSpeed;

            var source = Game.Player.Movement.Source;
            var playerImageX = SectorSize + source.XSectorOffset / 10f * _scale;
            var playerImageY = SectorSize * 2f - source.YSectorOffset / 10f * _scale;

            var destination = new RectangleF(
                mapCanvas.Width / 2f - playerImageX * _zoom,
                mapCanvas.Height / 2f - playerImageY * _zoom,
                _currentSectorGraphic.Width * _zoom,
                _currentSectorGraphic.Height * _zoom
            );

            graphics.DrawImage(_currentSectorGraphic, destination);

            PopulateMapAndGrid(graphics);
            DrawPointAt(graphics, Game.Player.Movement.Source, 0);
        }
    }

    private void trmInterval_Tick(object sender, EventArgs e)
    {
        if (Game.Player == null)
            return;

        if (!Visible)
            return;

        if (Kernel.Debug)
        {
            labelSectorInfo.Text =
                $"{Game.Player.Movement.Source.Region} ({Game.Player.Movement.Source.Region.X}x{Game.Player.Movement.Source.Region.Y})";

            if (Kernel.EnableCollisionDetection && Game.Player.Position.TryGetNavMeshTransform(out var playerTransform))
                _navMeshRenderer?.Update(playerTransform);
        }

        bufferedGraphics.Graphics.Clear(Color.Black);
        RedrawMap();
        DrawObjects(bufferedGraphics.Graphics);

        using var font = new Font(Font, FontStyle.Bold);

        var text = Game.Player.Position.ToString();
        var measuredText = bufferedGraphics.Graphics.MeasureString(text, font);

        var x = mapCanvas.Width - measuredText.Width;

        bufferedGraphics.Graphics.DrawString(_regionName, font, Brushes.Black, 12, 7);
        bufferedGraphics.Graphics.DrawString(_regionName, font, Brushes.White, 10, 5);

        bufferedGraphics.Graphics.DrawString(text, font, Brushes.Black, x - 8, 21 - measuredText.Height / 2);
        bufferedGraphics.Graphics.DrawString(text, font, Brushes.White, x - 10, 20 - measuredText.Height / 2);

        mapCanvas.Invalidate();
    }

    private float GetMapX(Position gamePosition)
    {
        return mapCanvas.Width / 2f + (gamePosition.X - Game.Player.Movement.Source.X) * _scale * _zoom;
    }

    private float GetMapY(Position gamePosition)
    {
        return mapCanvas.Height / 2f + (gamePosition.Y - Game.Player.Movement.Source.Y) * _scale * _zoom * -1.0f;
    }

    private void mapCanvas_MouseClick(object sender, MouseEventArgs e)
    {
        if (!Game.Ready)
            return;

        var scale = _scale * _zoom;
        var position = Game.Player.Movement.Source;
        position.XOffset =
            Game.Player.Movement.Source.XOffset + (mapCanvas.Width / 2f - e.X) / scale * 10f * -1f;
        position.YOffset = Game.Player.Movement.Source.YOffset + (mapCanvas.Height / 2f - e.Y) / scale * 10f;

        Game.Player.MoveTo(position, false);
    }

    private void checkEnableCollisions_CheckedChanged(object sender, EventArgs e)
    {
        Kernel.EnableCollisionDetection = checkEnableCollisions.Checked;
    }

    /// <summary>
    ///     Occurs before Main form is displayed.
    /// </summary>
    /// <param name="sender"></param>
    /// <param name="e"></param>
    private void Main_Load(object sender, EventArgs e)
    {
        _autoSelectUnqiue = PlayerConfig.Get("TNBot.Map.AutoSelectUnique", false);
        checkBoxAutoSelectUniques.Checked = _autoSelectUnqiue;

        checkBoxAutoSelectUniques.Enabled = Game.Player != null;
        timerUniqueChecker.Enabled = _autoSelectUnqiue && Game.Player != null;
    }

    private void btnNvmResetToPlayer_Click(object sender, EventArgs e)
    {
        if (Game.Player.Position.TryGetNavMeshTransform(out var playerTransform))
            _navMeshRenderer?.Update(playerTransform);
    }

    private void tabMinimap_Paint(object sender, PaintEventArgs e)
    {
        bufferedGraphics.Render();
    }

    /// <summary>
    ///     Initialize all objects for uniques.
    /// </summary>
    public void InitUniqueObjects()
    {
        _autoSelectUnqiue = PlayerConfig.Get("TNBot.Map.AutoSelectUnique", false);

        checkBoxAutoSelectUniques.Enabled = true;
        timerUniqueChecker.Enabled = _autoSelectUnqiue;
    }

    /// <summary>
    /// Auto select uniuqe
    /// </summary>
    private void checkBoxAutoSelectUniques_CheckedChanged(object sender, EventArgs e)
    {
        PlayerConfig.Set("TNBot.Map.AutoSelectUnique", checkBoxAutoSelectUniques.Checked);
        _autoSelectUnqiue = checkBoxAutoSelectUniques.Checked;

        timerUniqueChecker.Enabled = _autoSelectUnqiue;
    }

    /// <summary>
    /// Ticker Event for auto select unique
    /// </summary>
    private void timerUniqueChecker_Tick(object sender, EventArgs e)
    {
        if (Game.Player == null)
            return;

        if (!_autoSelectUnqiue)
            return;

        if (Kernel.Bot.Running)
            return;

        // Check if Unique is on map.
        if (SpawnManager.TryGetEntities<SpawnedMonster>(out var monsters))
        {
            bool atleastOneUnqiueFound = false;

            foreach (var entry in monsters)
            {
                if ((entry.Rarity == MonsterRarity.Unique || entry.Rarity == MonsterRarity.Unique2))
                {
                    // Check if unique was already discovered.
                    // If yes => dont play sound again.
                    if (false == _isUniqueSpotted)
                    {
                        _isUniqueSpotted = true;

                        Game.Player.NotificationSounds?.PlayUniqueInRange();
                    }

                    atleastOneUnqiueFound = true;
                }
            }

            // If no unique was discovered, reset
            // _uniqueSpotted, so sound can play
            // again if unique is in sight again.
            if (!atleastOneUnqiueFound)
            {
                _isUniqueSpotted = false;
            }
        }
        else
        {
            _isUniqueSpotted = false;
        }

        if (
            Game.SelectedEntity?.Record.Rarity == ObjectRarity.ClassD
            || Game.SelectedEntity?.Record.Rarity == ObjectRarity.ClassI
        )
            return;

        if (
            SpawnManager.TryGetEntity<SpawnedMonster>(
                p => p.Record.Rarity == ObjectRarity.ClassD || p.Record.Rarity == ObjectRarity.ClassI,
                out var uniqueEntity
            )
        )
            uniqueEntity.TrySelect();
    }
}

/// <summary>
///     Routes mouse-wheel messages to the minimap zoom even when the TabPage itself does not
///     receive focus.
/// </summary>
internal sealed class MapZoomWheelFilter : IMessageFilter
{
    private const int WmMouseWheel = 0x020A;

    private readonly Control _target;
    private readonly Action<int> _onWheel;

    public MapZoomWheelFilter(Control target, Action<int> onWheel)
    {
        _target = target;
        _onWheel = onWheel;
    }

    public bool PreFilterMessage(ref Message m)
    {
        if (m.Msg != WmMouseWheel || _target == null || !_target.IsHandleCreated || !_target.Visible)
            return false;

        if (!_target.RectangleToScreen(_target.ClientRectangle).Contains(Cursor.Position))
            return false;

        var delta = (short)((long)m.WParam >> 16);
        _onWheel?.Invoke(delta);

        return true;
    }
}
