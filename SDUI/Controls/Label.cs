using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace SDUI.Controls;

public class Label : System.Windows.Forms.Label
{
    public float Angle = 45;
    public bool ApplyGradient { get; set; }

    private bool _gradientAnimation;
    public bool GradientAnimation
    {
        get => _gradientAnimation;
        set
        {
            if (_gradientAnimation == value)
                return;

            _gradientAnimation = value;
            Invalidate();
        }
    }

    /// <summary>
    /// Gradient text colors
    /// </summary>
    private Color[] _gradient = new[] { Color.Gray, Color.Black };
    public Color[] Gradient
    {
        get => _gradient;
        set
        {
            if (_gradient != null && value != null && 
                _gradient.Length == value.Length &&
                _gradient[0] == value[0] && _gradient[1] == value[1])
                return;

            _gradient = value;
            Invalidate();
        }
    }

    public Label()
    {
        SetStyle(
            ControlStyles.UserPaint | ControlStyles.SupportsTransparentBackColor | ControlStyles.OptimizedDoubleBuffer,
            true
        );
    }

    protected override void OnSizeChanged(EventArgs e)
    {
        base.OnSizeChanged(e);
        // base.OnSizeChanged already triggers repaint
    }

    protected override void OnTextChanged(EventArgs e)
    {
        base.OnTextChanged(e);
        // base.OnTextChanged already triggers repaint
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == 0x0014) // WM_ERASEBKGND
        {
            m.Result = (IntPtr)1;
            return;
        }
        base.WndProc(ref m);
    }

    public override Size GetPreferredSize(Size proposedSize)
    {
        if (!AutoSize) return base.GetPreferredSize(proposedSize);
        using var image = new Bitmap(1, 1);
        image.SetResolution(Math.Max(96, DeviceDpi), Math.Max(96, DeviceDpi));
        using var graphics = Graphics.FromImage(image);
        using var format = this.CreateStringFormat(TextAlign, false, UseMnemonic);
        int width = MaximumSize.Width > 0 ? MaximumSize.Width : int.MaxValue;
        var size = graphics.MeasureString(Text, Font, width, format);
        return new Size((int)Math.Ceiling(size.Width) + Padding.Horizontal + 2,
            (int)Math.Ceiling(size.Height) + Padding.Vertical + 2);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        // Only draw parent background if truly transparent
        if (BackColor == Color.Transparent || BackColor.A < 255)
            ButtonRenderer.DrawParentBackground(e.Graphics, e.ClipRectangle, this);

        if (BackColor != Color.Transparent && BackColor.A == 255)
            e.Graphics.FillRectangle(BackColor.Brush(), ClientRectangle);

        if (GradientAnimation)
            Angle = Angle % 360 + 1;

        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        e.Graphics.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAlias;

        using var format = this.CreateStringFormat(TextAlign, AutoEllipsis, UseMnemonic);
        // Native Label sizing and fallback Arabic glyph metrics differ. Never drop the entire
        // first line merely because its font line box is slightly taller than a fixed rectangle.
        format.FormatFlags &= ~StringFormatFlags.LineLimit;
        if (ApplyGradient)
        {
            using var brush = new LinearGradientBrush(
                ClientRectangle,
                _gradient[0],
                _gradient[1],
                Angle /*LinearGradientMode.Horizontal */
            );

            e.Graphics.DrawString(Text, Font, brush, ClientRectangle, format);
        }
        else
        {
            using var brush = new SolidBrush(ColorScheme.ForeColor);
            e.Graphics.DrawString(Text, Font, brush, ClientRectangle, format);
        }
    }
}
