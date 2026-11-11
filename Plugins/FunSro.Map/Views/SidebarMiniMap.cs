using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Windows.Forms;
using FunSro.Core;
using FunSro.Core.Client;
using FunSro.Core.Components;
using FunSro.Core.Event;
using FunSro.Core.Extensions;
using FunSro.Core.Objects;
using FunSro.Core.Objects.Party;
using FunSro.Core.Objects.Spawn;
using FunSro.FileSystem;
using FunSro.NavMeshApi;
using FunSro.NavMeshApi.Dungeon;
using SDUI.Controls;
using Region = FunSro.Core.Objects.Region;

namespace FunSro.Map.Views;

/// <summary>
///     Compact map pinned in the main window sidebar. Renders the surrounding sectors, the
///     training area, monsters, party members and the player.
/// </summary>
internal sealed class SidebarMiniMap : DoubleBufferedControl
{
    private const int SectorSize = 256;
    private const float PixelsPerMeter = 4f / 3f;

    private readonly Dictionary<string, Image> _sectorImages = new(StringComparer.OrdinalIgnoreCase);
    private readonly Timer _refreshTimer;

    private Bitmap _mapGrid;
    private byte _centerSectorX;
    private byte _centerSectorY;
    private string _mapVariant = string.Empty;
    private string _regionName = string.Empty;

    public SidebarMiniMap()
    {
        DoubleBuffered = true;
        ResizeRedraw = true;
        Tag = "SidebarPinned";
        Cursor = Cursors.Hand;
        MinimumSize = new Size(160, 160);

        _refreshTimer = new Timer { Interval = 750, Enabled = true };
        _refreshTimer.Tick += (_, _) =>
        {
            if (Visible)
                Invalidate();
        };

        EventManager.SubscribeEvent("OnEnterGame", ResetMap);
        EventManager.SubscribeEvent("OnAgentServerDisconnected", ResetMap);

        Click += (_, _) => EventManager.FireEvent("OnSelectPluginTab", "FunSro.Map");
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _refreshTimer.Dispose();
            _mapGrid?.Dispose();
            DisposeSectorImages();
        }

        base.Dispose(disposing);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);

        e.Graphics.Clear(Color.FromArgb(24, 24, 24));

        if (!Game.Ready || Game.Player == null)
        {
            DrawCenteredMessage(e.Graphics, LanguageManager.GetLangBySpecificKey("FunSro.Map", "NotConnected", "Character is not connected"));
            return;
        }

        try
        {
            EnsureMapGrid();
            DrawMap(e.Graphics);
            DrawTrainingArea(e.Graphics);
            DrawEntities(e.Graphics);
            DrawPlayer(e.Graphics);
            DrawHeader(e.Graphics);
        }
        catch (Exception ex)
        {
            Log.Debug("[Sidebar minimap] Render error: " + ex.Message);
        }
    }

    private void EnsureMapGrid()
    {
        var source = Game.Player.Movement.Source;
        var sectorX = source.Region.IsDungeon ? source.GetSectorFromOffset(source.XOffset) : source.Region.X;
        var sectorY = source.Region.IsDungeon ? source.GetSectorFromOffset(source.YOffset) : source.Region.Y;

        var dungeonName = string.Empty;
        var floorName = string.Empty;

        _regionName = Game.ReferenceManager.GetTranslation(source.Region.ToString());

        if (source.Region.IsDungeon && source.TryGetNavMeshTransform(out var transform))
        {
            if (transform.Instance is NavMeshInstBlock instanceBlock)
            {
                if (instanceBlock.Parent is NavMeshDungeon dungeon)
                {
                    floorName = dungeon.FloorStringIDs[instanceBlock.FloorIndex];
                    dungeonName = RegionInfoManager.GetDungeonName(source.Region);
                    _regionName = Game.ReferenceManager.GetTranslation(
                        dungeon.RoomStringIDs[instanceBlock.RoomIndex]
                    );
                }
            }
        }

        var mapVariant = dungeonName + "|" + floorName;

        if (
            _mapGrid != null
            && sectorX == _centerSectorX
            && sectorY == _centerSectorY
            && string.Equals(mapVariant, _mapVariant, StringComparison.Ordinal)
        )
            return;

        _centerSectorX = sectorX;
        _centerSectorY = sectorY;
        _mapVariant = mapVariant;

        _mapGrid?.Dispose();
        _mapGrid = new Bitmap(SectorSize * 3, SectorSize * 3, System.Drawing.Imaging.PixelFormat.Format32bppArgb);

        using var graphics = Graphics.FromImage(_mapGrid);
        graphics.Clear(Color.Black);
        graphics.InterpolationMode = InterpolationMode.Bicubic;

        for (byte x = 0; x < 3; x++)
        for (byte y = 0; y < 3; y++)
        {
            var region = new Region((byte)(sectorX + x - 1), (byte)(sectorY + y - 1));

            var path = !string.IsNullOrWhiteSpace(dungeonName) && !string.IsNullOrWhiteSpace(floorName)
                ? $"minimap_d\\{dungeonName}\\{floorName}_{region.X}x{region.Y}.ddj"
                : $"minimap\\{region.X}x{region.Y}.ddj";

            var sectorImage = GetSectorImage(path);
            graphics.DrawImage(sectorImage, new Point(SectorSize * x, SectorSize * (2 - y)));
        }

        if (_sectorImages.Count > 25)
            DisposeSectorImages();
    }

    private Image GetSectorImage(string path)
    {
        if (_sectorImages.TryGetValue(path, out var image))
            return image;

        var result = (Image)new Bitmap(SectorSize, SectorSize);

        if (Game.MediaPk2.FileExists(path) && Game.MediaPk2.TryGetFile(path, out IFile file))
        {
            result.Dispose();
            result = file.ToImage();
        }

        _sectorImages[path] = result;
        return result;
    }

    private void DrawMap(Graphics graphics)
    {
        if (_mapGrid == null)
            return;

        var source = Game.Player.Movement.Source;
        var offsetX = SectorSize + source.XSectorOffset / 10f * PixelsPerMeter;
        var offsetY = SectorSize * 2 - source.YSectorOffset / 10f * PixelsPerMeter;

        var destination = new RectangleF(
            Width / 2f - offsetX,
            Height / 2f - offsetY,
            _mapGrid.Width,
            _mapGrid.Height
        );

        graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
        graphics.DrawImage(_mapGrid, destination);
    }

    private void DrawTrainingArea(Graphics graphics)
    {
        if (!Kernel.Bot.Running)
            return;

        var area = Kernel.Bot.Botbase.Area;
        var center = ToScreen(area.Position);
        var radius = area.Radius * PixelsPerMeter;

        using var fill = new SolidBrush(Color.FromArgb(70, 180, 25, 25));
        using var border = new Pen(Color.FromArgb(190, 120, 15, 15));
        using var inner = new SolidBrush(Color.FromArgb(65, 225, 190, 20));

        graphics.SmoothingMode = SmoothingMode.AntiAlias;
        graphics.FillEllipse(fill, center.X - radius, center.Y - radius, radius * 2, radius * 2);
        graphics.DrawEllipse(border, center.X - radius, center.Y - radius, radius * 2, radius * 2);
        graphics.FillEllipse(
            inner,
            center.X - radius / 2f,
            center.Y - radius / 2f,
            radius,
            radius
        );
    }

    private void DrawEntities(Graphics graphics)
    {
        graphics.SmoothingMode = SmoothingMode.AntiAlias;

        if (SpawnManager.TryGetEntities<SpawnedMonster>(out var monsters))
        {
            foreach (var monster in monsters.Where(m => m != null && m.State.LifeState == LifeState.Alive))
            {
                var isUnique = monster.Rarity is MonsterRarity.Unique or MonsterRarity.Unique2;
                DrawDot(
                    graphics,
                    monster.Movement.Source,
                    isUnique ? Color.Magenta : Color.OrangeRed,
                    isUnique ? 9 : 7
                );
            }
        }

        var partyMembers = Game.Party?.Members?.ToArray() ?? Array.Empty<PartyMember>();
        var partyNames = new HashSet<string>(
            partyMembers
                .Where(member => !string.IsNullOrWhiteSpace(member?.Name))
                .Select(member => member.Name),
            StringComparer.OrdinalIgnoreCase
        );

        var visiblePartyMembers = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        if (SpawnManager.TryGetEntities<SpawnedPlayer>(out var players))
        {
            foreach (var player in players.Where(player => player != null))
            {
                var isPartyMember = partyNames.Contains(player.Name);
                DrawDot(graphics, player.Movement.Source, isPartyMember ? Color.LimeGreen : Color.Gold, 9);

                if (isPartyMember)
                    visiblePartyMembers.Add(player.Name);
            }
        }

        foreach (var member in partyMembers)
        {
            if (
                member != null
                && !string.Equals(member.Name, Game.Player.Name, StringComparison.OrdinalIgnoreCase)
                && !visiblePartyMembers.Contains(member.Name)
            )
                DrawDot(graphics, member.Position, Color.LimeGreen, 9);
        }
    }

    private void DrawDot(Graphics graphics, Position position, Color color, float size)
    {
        var point = ToScreen(position);

        if (
            point.X < -size
            || point.Y < -size
            || point.X > Width + size
            || point.Y > Height + size
        )
            return;

        using var brush = new SolidBrush(color);
        using var pen = new Pen(Color.FromArgb(210, Color.Black));

        graphics.FillEllipse(brush, point.X - size / 2f, point.Y - size / 2f, size, size);
        graphics.DrawEllipse(pen, point.X - size / 2f, point.Y - size / 2f, size, size);
    }

    private void DrawPlayer(Graphics graphics)
    {
        var center = new PointF(Width / 2f, Height / 2f);
        var angle = Game.Player.Movement.Angle;
        var forward = new PointF(MathF.Cos(angle), -MathF.Sin(angle));
        var side = new PointF(-forward.Y, forward.X);

        var triangle = new[]
        {
            new PointF(center.X + forward.X * 9f, center.Y + forward.Y * 9f),
            new PointF(center.X - forward.X * 6f + side.X * 5f, center.Y - forward.Y * 6f + side.Y * 5f),
            new PointF(center.X - forward.X * 6f - side.X * 5f, center.Y - forward.Y * 6f - side.Y * 5f),
        };

        using var brush = new SolidBrush(Color.Gold);
        using var pen = new Pen(Color.Black, 1.5f);

        graphics.SmoothingMode = SmoothingMode.AntiAlias;
        graphics.FillPolygon(brush, triangle);
        graphics.DrawPolygon(pen, triangle);
    }

    private void DrawHeader(Graphics graphics)
    {
        var position = Game.Player.Position.ToString();
        var header = string.IsNullOrWhiteSpace(_regionName) ? position : $"{_regionName}  •  {position}";

        using var background = new SolidBrush(Color.FromArgb(145, 0, 0, 0));
        using var textBrush = new SolidBrush(Color.White);

        graphics.FillRectangle(background, 0, 0, Width, 21);
        graphics.DrawString(header, Font, textBrush, new RectangleF(6f, 3f, Width - 12, 17f));
    }

    private PointF ToScreen(Position position)
    {
        var source = Game.Player.Movement.Source;

        return new PointF(
            Width / 2f + (position.X - source.X) * PixelsPerMeter,
            Height / 2f - (position.Y - source.Y) * PixelsPerMeter
        );
    }

    private void DrawCenteredMessage(Graphics graphics, string message)
    {
        using var brush = new SolidBrush(Color.Gainsboro);
        using var format = new StringFormat
        {
            Alignment = StringAlignment.Center,
            LineAlignment = StringAlignment.Center,
        };

        graphics.DrawString(message, Font, brush, ClientRectangle, format);
    }

    private void ResetMap()
    {
        _centerSectorX = 0;
        _centerSectorY = 0;
        _mapVariant = string.Empty;
        _regionName = string.Empty;

        _mapGrid?.Dispose();
        _mapGrid = null;

        DisposeSectorImages();
        Invalidate();
    }

    private void DisposeSectorImages()
    {
        foreach (var image in _sectorImages.Values)
            image.Dispose();

        _sectorImages.Clear();
    }
}
