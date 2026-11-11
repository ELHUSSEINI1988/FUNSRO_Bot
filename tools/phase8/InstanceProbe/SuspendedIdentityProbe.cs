using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using FunSro.Core.Components;
using static FunSro.Core.Extensions.NativeExtensions;

namespace InstanceProbe;

internal static class SuspendedIdentityProbe
{
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool CreateProcessW(string app, StringBuilder command, IntPtr pa, IntPtr ta,
        bool inherit, uint flags, IntPtr environment, string directory, ref STARTUPINFO startup, out PROCESS_INFORMATION process);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool TerminateProcess(IntPtr process, uint code);
    [DllImport("kernel32.dll")]
    private static extern uint WaitForSingleObject(IntPtr handle, uint timeout);
    [DllImport("kernel32.dll")]
    private static extern bool CloseHandle(IntPtr handle);

    public static int Run(string[] args)
    {
        // An owned, suspended Windows cmd fixture: no game, network, credentials or injection.
        var path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "SysWOW64", "cmd.exe");
        var startup = new STARTUPINFO { cb = (uint)Marshal.SizeOf<STARTUPINFO>() };
        if (!CreateProcessW(path, new StringBuilder("\"" + path + "\" /d /c exit 0"), IntPtr.Zero, IntPtr.Zero,
                false, CREATE_SUSPENDED | 0x08000000, IntPtr.Zero, Path.GetDirectoryName(path), ref startup, out var pi))
            throw new Win32Exception(Marshal.GetLastWin32Error());
        var checks = 0;
        void Check(bool ok, string message) { if (!ok) throw new Exception(message); checks++; Console.WriteLine("PASS " + message); }
        try
        {
            using var process = Process.GetProcessById((int)pi.dwProcessId);
            var method = typeof(ClientManager).GetMethod("IdentityOf", BindingFlags.NonPublic | BindingFlags.Static);
            OwnedClientIdentity identity = null;
            Exception failure = null;
            try { identity = (OwnedClientIdentity)method.Invoke(null, new object[] { process }); }
            catch (TargetInvocationException ex) { failure = ex.InnerException; }
            if (args.Length > 0 && args[0] == "expect-defect")
            {
                Check(failure is Win32Exception error && error.NativeErrorCode == 299, "Original suspended-process identity reproduces ERROR_PARTIAL_COPY 299");
                Console.WriteLine(failure.ToString());
                Console.WriteLine("HResult=" + failure.HResult);
            }
            else
            {
                if (failure != null) throw failure;
                Check(identity.ProcessId == process.Id, "Suspended PID matches owned fixture");
                Check(identity.StartTimeUtcTicks == process.StartTime.ToUniversalTime().Ticks, "Suspended start time retained");
                Check(string.Equals(identity.Executable, path, StringComparison.OrdinalIgnoreCase), "Suspended image path resolved without module enumeration");
                Check(ClientRecoveryOwnership.Matches(identity, identity, identity.Owner, false), "Exact owned identity accepted");
                Check(!ClientRecoveryOwnership.Matches(identity, identity with { ProcessId = identity.ProcessId + 1 }, identity.Owner, false), "Wrong PID rejected");
                Check(!ClientRecoveryOwnership.Matches(identity, identity with { StartTimeUtcTicks = identity.StartTimeUtcTicks + 1 }, identity.Owner, false), "PID reuse rejected");
                Check(!ClientRecoveryOwnership.Matches(identity, identity with { Executable = "different.exe" }, identity.Owner, false), "Wrong path rejected");
                Check(!ClientRecoveryOwnership.Matches(identity, identity, Guid.NewGuid(), false), "Wrong owner rejected");
                Check(!ClientRecoveryOwnership.Matches(identity, identity, identity.Owner, true), "Ready session recovery rejected");
            }
        }
        finally
        {
            // Close only our CREATE_SUSPENDED fixture using its original kernel handle.
            try
            {
                if (!TerminateProcess(pi.hProcess, 0)) throw new Win32Exception(Marshal.GetLastWin32Error());
                Check(WaitForSingleObject(pi.hProcess, 5000) == 0, "Owned fixture exited; no suspended child left behind");
            }
            finally { CloseHandle(pi.hThread); CloseHandle(pi.hProcess); }
        }
        Console.WriteLine("TOTAL " + checks);
        return 0;
    }
}
