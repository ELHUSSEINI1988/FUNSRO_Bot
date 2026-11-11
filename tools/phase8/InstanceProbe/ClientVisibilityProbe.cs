using System;
using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using FunSro.Core.Components;

namespace InstanceProbe;

internal static class ClientVisibilityProbe
{
    [DllImport("user32.dll")]
    private static extern IntPtr GetDesktopWindow();

    public static int Run()
    {
        const BindingFlags hidden = BindingFlags.Static | BindingFlags.NonPublic;
        var manager = typeof(ClientManager);
        using var process = Process.GetCurrentProcess();
        var identity = manager.GetMethod("IdentityOf", hidden).Invoke(null, new object[] { process });
        manager.GetField("_process", hidden).SetValue(null, process);
        manager.GetField("_ownedIdentity", hidden).SetValue(null, identity);
        var ownsWindow = manager.GetMethod("IsOwnedWindow", hidden);
        var cache = manager.GetField("_clientWindow", hidden);
        int count = 0;
        void Check(bool passed, string message)
        {
            if (!passed) throw new InvalidOperationException(message);
            Console.WriteLine("PASS " + message);
            count++;
        }
        bool Apply(Form form, bool visible)
        {
            for (int i = 0; i < 30; i++)
            {
                if (ClientManager.TrySetVisible(visible) && form.Visible == visible
                    && (IntPtr)cache.GetValue(null) == form.Handle) return true;
                Application.DoEvents();
                Thread.Sleep(20);
            }
            return false;
        }
        Check(!ClientManager.TrySetVisible(false), "Hide defers while the owned window is absent");
        using (var first = new Form { Text = "FunSRO owned window fixture", ShowInTaskbar = true })
        {
            first.Show();
            Check(Apply(first, true), "OFF leaves the startup window visible");
            Check(Apply(first, false), "ON hides the actual window");
            Check(Apply(first, true), "OFF restores the hidden HWND even when MainWindowHandle was cleared");
        }
        using (var replacement = new Form { Text = "FunSRO replacement window fixture", ShowInTaskbar = true })
        {
            replacement.Show();
            Check(Apply(replacement, false), "A recreated window is discovered and hidden");
            Check(Apply(replacement, true), "The replacement window is restored");
        }
        Check(!(bool)ownsWindow.Invoke(null, new object[] { GetDesktopWindow(), process.Id }),
            "A foreign window cannot pass PID validation");
        Console.WriteLine($"CLIENT_VISIBILITY {count}/{count}");
        return 0;
    }
}
