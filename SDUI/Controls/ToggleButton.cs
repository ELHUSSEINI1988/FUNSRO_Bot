using System;
using System.ComponentModel;
using System.Diagnostics.CodeAnalysis;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;
using SDUI.Animation;

namespace SDUI.Controls;

public class ToggleButton : System.Windows.Forms.CheckBox
{
    private readonly Animation.AnimationEngine animationManager;
    private Point _mouseLocation;

    [Browsable(true)]
    [AllowNull]
    public override string Text
    {
        get { return base.Text; }
        set { }
    }

    public ToggleButton()
    {
        SetStyle(
            ControlStyles.SupportsTransparentBackColor
                | ControlStyles.ResizeRedraw
                | ControlStyles.AllPaintingInWmPaint
                | ControlStyles.UserPaint,
            true
        );

        this.MinimumSize = new Size(46, 22);

        animationManager = new Animation.AnimationEngine()
        {
            AnimationType = AnimationType.EaseInOut,
            Increment = 0.10,
            SecondaryIncrement = 0.07,
        };
    }

    protected override void OnCreateControl()
    {
        base.OnCreateControl();
        if (DesignMode)
            return;

        MouseLeave += (sender, args) =>
        {
            _mouseLocation = new Point(-1, -1);
        };
        MouseDown += (sender, args) =>
        {
            if (args.Button == MouseButtons.Left && ClientRectangle.Contains(_mouseLocation))
            {
                animationManager.SecondaryIncrement = 0;
                animationManager.StartNewAnimation(AnimationDirection.InOutIn, new object[] { Checked });
            }
        };
        MouseUp += (sender, args) =>
        {
            animationManager.SecondaryIncrement = 0.08;
        };
        MouseMove += (sender, args) =>
        {
            _mouseLocation = args.Location;
            Cursor = ClientRectangle.Contains(_mouseLocation) ? Cursors.Hand : Cursors.Default;
        };
    }

    private GraphicsPath GetFigurePath()
    {
        int arcSize = this.Height - 1;
        var leftArc = new Rectangle(0, 0, arcSize, arcSize);
        var rightArc = new Rectangle(this.Width - arcSize - 2, 0, arcSize, arcSize);

        var path = new GraphicsPath();
        path.StartFigure();
        path.AddArc(leftArc, 90, 180);
        path.AddArc(rightArc, 270, 180);
        path.CloseFigure();

        return path;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        CheckBoxRenderer.DrawParentBackground(e.Graphics, e.ClipRectangle, this);
        int toggleSize = this.Height - 5;

        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;

        using var path = GetFigurePath();

        e.Graphics.FillPath(new SolidBrush(ColorScheme.BackColor2), path);
        e.Graphics.DrawPath(new Pen(ColorScheme.BorderColor, 1), path);

        using var solidBrush = new SolidBrush(ColorScheme.BorderColor.Alpha(50));
        var progress = (float)animationManager.GetProgress();

        if (this.Checked)
            e.Graphics.FillEllipse(
                solidBrush,
                new RectangleF(this.Width - this.Height + 1 * progress, 2, toggleSize, toggleSize)
            );
        else
            e.Graphics.FillEllipse(solidBrush, new Rectangle(2, 2, toggleSize, toggleSize));
    }
}
