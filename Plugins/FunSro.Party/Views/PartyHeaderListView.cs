using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using SDUI.Controls;

namespace FunSro.Party.Views;

/// <summary>
///     ListView with a dark themed header (the native header does not follow the SDUI theme).
/// </summary>
internal sealed class PartyHeaderListView : SDUI.Controls.ListView
{
    private const int WmNotify = 0x4E;
    private const int LvmGetHeader = 0x101F;
    private const int NmCustomDraw = -12;
    private const int CddsPrePaint = 1;
    private const int CddsItemPrePaint = 0x10001;
    private const int CdrfDoDefault = 0;
    private const int CdrfNewFont = 2;
    private const int CdrfNotifyItemDraw = 0x20;
    private const int Opaque = 2;

    protected override void WndProc(ref Message message)
    {
        if (message.Msg == WmNotify && message.LParam != IntPtr.Zero)
        {
            var header = SendMessage(Handle, LvmGetHeader, IntPtr.Zero, IntPtr.Zero);
            var customDraw = Marshal.PtrToStructure<NativeCustomDraw>(message.LParam);

            if (header != IntPtr.Zero && customDraw.Header.WindowFrom == header && customDraw.Header.Code == NmCustomDraw)
            {
                if (customDraw.DrawStage == CddsPrePaint)
                {
                    message.Result = new IntPtr(CdrfNotifyItemDraw);
                    return;
                }

                if (customDraw.DrawStage == CddsItemPrePaint)
                {
                    SetTextColor(customDraw.DeviceContext, ColorTranslator.ToWin32(Color.White));
                    SetBkMode(customDraw.DeviceContext, Opaque);
                    SetBkColor(customDraw.DeviceContext, ColorTranslator.ToWin32(Color.FromArgb(30, 30, 30)));
                    message.Result = new IntPtr(CdrfNewFont);
                    return;
                }

                message.Result = new IntPtr(CdrfDoDefault);
                return;
            }
        }

        base.WndProc(ref message);
    }

    [DllImport("user32.dll")]
    private static extern IntPtr SendMessage(IntPtr window, int message, IntPtr wParam, IntPtr lParam);

    [DllImport("gdi32.dll")]
    private static extern uint SetTextColor(IntPtr deviceContext, int color);

    [DllImport("gdi32.dll")]
    private static extern uint SetBkColor(IntPtr deviceContext, int color);

    [DllImport("gdi32.dll")]
    private static extern int SetBkMode(IntPtr deviceContext, int mode);

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeMessageHeader
    {
        public IntPtr WindowFrom;
        public UIntPtr IdFrom;
        public int Code;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRectangle
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeCustomDraw
    {
        public NativeMessageHeader Header;
        public int DrawStage;
        public IntPtr DeviceContext;
        public NativeRectangle Rectangle;
        public UIntPtr ItemSpecification;
        public uint ItemState;
        public IntPtr ItemParameter;
    }
}
