using System;
using System.Diagnostics;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using FunSro.Core;
using FunSro.Core.Components;
namespace InstanceProbe;
internal static class OwnedShutdownProbe
{
    public static int Fixture(string[] args)
    {
        using var form = new Form { Text = "FunSRO synthetic shutdown fixture", Width = 300, Height = 100 };
        if (args[0] == "ignore") form.FormClosing += (_, e) => e.Cancel = true;
        using var timer = new System.Windows.Forms.Timer { Interval = 100 };
        if (args[0] == "hung") { timer.Tick += (_, _) => Thread.Sleep(Timeout.Infinite); timer.Start(); }
        Application.Run(form); return 0;
    }
    public static int Run()
    {
        Kernel.OfflineMode = true;
        FunSro.Core.Event.EventManager.SubscribeEvent("OnAddLog", new Action<string, LogLevel>((message, _) => Console.WriteLine(message)));
        int checks = 0;
        void Check(bool value, string text) { if (!value) throw new Exception(text); checks++; Console.WriteLine("PASS " + text); }
        var owner = Guid.NewGuid();
        var capture = typeof(ClientRecoveryOwnership).GetMethod("Capture", BindingFlags.NonPublic | BindingFlags.Static, null, new[] { typeof(int), typeof(Guid) }, null);
        var close = typeof(ClientManager).Assembly.GetType("FunSro.Core.Components.OwnedClientShutdown", true).GetMethod("Close", BindingFlags.NonPublic | BindingFlags.Static);
        foreach (var mode in new[] { "graceful", "ignore", "hung" })
        {
            var start = new ProcessStartInfo(Environment.ProcessPath) { UseShellExecute = false, CreateNoWindow = true };
            start.ArgumentList.Add("shutdown-fixture"); start.ArgumentList.Add(mode);
            using var process = Process.Start(start);
            try
            {
                var deadline = Environment.TickCount64 + 10000;
                while (process.MainWindowHandle == IntPtr.Zero && Environment.TickCount64 < deadline) { Thread.Sleep(20); process.Refresh(); }
                Check(process.MainWindowHandle != IntPtr.Zero, mode + ": fixture window ready");
                if (mode == "hung") Thread.Sleep(200);
                var identity = (OwnedClientIdentity)capture.Invoke(null, new object[] { process.Id, owner });
                Task<bool> Close(OwnedClientIdentity expected, Func<bool> current, Func<bool> connected, Func<bool> force, CancellationToken token, int grace = 1500)
                    => (Task<bool>)close.Invoke(null, new object[] { process, expected, owner, current, connected, force, token, grace });
                Check(!Close(identity, () => true, () => true, () => true, default).GetAwaiter().GetResult() && !process.HasExited, mode + ": connected session rejected");
                Check(!Close(identity with { StartTimeUtcTicks = identity.StartTimeUtcTicks + 1 }, () => true, () => false, () => true, default).GetAwaiter().GetResult() && !process.HasExited, mode + ": wrong lifetime rejected");
                Check(!Close(identity with { Owner = Guid.NewGuid() }, () => true, () => false, () => true, default).GetAwaiter().GetResult() && !process.HasExited, mode + ": wrong owner rejected");
                Check(!Close(identity, () => false, () => false, () => true, default).GetAwaiter().GetResult() && !process.HasExited, mode + ": superseded session rejected");
                using var cancelled = new CancellationTokenSource(); cancelled.Cancel();
                Check(!Close(identity, () => true, () => false, () => true, cancelled.Token).GetAwaiter().GetResult() && !process.HasExited, mode + ": Stop before close rejected");
                if (mode == "ignore")
                {
                    Check(!Close(identity, () => true, () => false, () => false, default).GetAwaiter().GetResult() && !process.HasExited, "Graceful close failure cannot imply process exit");
                    using var stop = new CancellationTokenSource(60);
                    Check(!Close(identity, () => true, () => false, () => true, stop.Token, 500).GetAwaiter().GetResult() && !process.HasExited, "Stop during grace prevents force/restart");
                    bool connected = false;
                    var reconnect = Task.Run(async () => { await Task.Delay(40); connected = true; });
                    Check(!Close(identity, () => true, () => connected, () => true, default, 300).GetAwaiter().GetResult() && !process.HasExited, "Recovered connection during close grace prevents termination");
                    reconnect.GetAwaiter().GetResult();
                }
                Check(Close(identity, () => true, () => false, () => mode != "graceful", default).GetAwaiter().GetResult(), mode + ": original process exit confirmed");
                Check(process.WaitForExit(1000), mode + ": no owned fixture remains");
            }
            finally { if (!process.HasExited) { process.Kill(); process.WaitForExit(5000); } }
        }
        Console.WriteLine("OWNED_SHUTDOWN_PASS checks=" + checks + "; owned synthetic children only, no game processes"); return 0;
    }
}


