using System;
using System.Diagnostics;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;
using System.Threading;
using System.Threading.Tasks;

namespace FunSro.Core.Components;

public sealed record OwnedClientIdentity(int ProcessId, long StartTimeUtcTicks, string Executable, Guid Owner);

public static class ClientRecoveryOwnership
{
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern SafeProcessHandle OpenProcess(uint access, bool inherit, int processId);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool QueryFullProcessImageNameW(SafeProcessHandle process, uint flags, StringBuilder path, ref uint size);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetProcessTimes(SafeProcessHandle process, out long creation, out long exit, out long kernel, out long user);

    internal static OwnedClientIdentity Capture(int processId, Guid owner)
    {
        // The loader has not run while CREATE_SUSPENDED is active. MainModule enumerates
        // loader memory and fails with ERROR_PARTIAL_COPY there. Query kernel metadata
        // instead; path and creation time come from the same limited-query handle.
        using var handle = OpenProcess(0x1000 /* PROCESS_QUERY_LIMITED_INFORMATION */, false, processId);
        if (handle.IsInvalid) throw new Win32Exception(Marshal.GetLastWin32Error());
        return Capture(handle, processId, owner);
    }

    internal static OwnedClientIdentity Capture(SafeProcessHandle handle, int processId, Guid owner)
    {
        var path = new StringBuilder(32768);
        uint size = (uint)path.Capacity;
        if (!QueryFullProcessImageNameW(handle, 0, path, ref size)) throw new Win32Exception(Marshal.GetLastWin32Error());
        if (!GetProcessTimes(handle, out var creation, out _, out _, out _)) throw new Win32Exception(Marshal.GetLastWin32Error());
        return new OwnedClientIdentity(processId, DateTime.FromFileTimeUtc(creation).Ticks, path.ToString(), owner);
    }

    public static bool Matches(OwnedClientIdentity expected, OwnedClientIdentity actual, Guid owner, bool ready)
        => !ready && expected != null && actual != null && expected.Owner == owner && actual.Owner == owner
            && expected.ProcessId == actual.ProcessId && expected.StartTimeUtcTicks == actual.StartTimeUtcTicks
            && string.Equals(expected.Executable, actual.Executable, StringComparison.OrdinalIgnoreCase);
}

// Used only by the owning ClientManager, never a process-name lookup or a public IPC command.
internal static class OwnedClientShutdown
{
    private static readonly SemaphoreSlim Gate = new(1, 1);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern SafeProcessHandle OpenProcess(uint access, bool inherit, int processId);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool TerminateProcess(SafeProcessHandle process, uint exitCode);
    [DllImport("kernel32.dll")]
    private static extern uint WaitForSingleObject(SafeProcessHandle process, uint milliseconds);

    internal static async Task<bool> Close(Process process, OwnedClientIdentity expected, Guid owner,
        Func<bool> current, Func<bool> connected, Func<bool> forceAuthorized, CancellationToken cancellation, int graceMilliseconds = 5000)
    {
        if (!await Gate.WaitAsync(0)) return false;
        try
        {
            if (expected == null || process == null || process.Id != expected.ProcessId || !current() || connected() || cancellation.IsCancellationRequested) return false;
            if (process.HasExited) { Log.Notify($"[Recovery] Process Exited pid={expected.ProcessId}; alreadyExited=true"); return true; }
            // Pin the kernel object for validation, termination and exit confirmation. Never reopen
            // a PID for termination after validating a different process lifetime.
            using var handle = OpenProcess(0x1000 | 0x100000 | 0x0001, false, expected.ProcessId);
            if (handle.IsInvalid) throw new Win32Exception(Marshal.GetLastWin32Error());
            bool Exited() => WaitForSingleObject(handle, 0) == 0;
            // Identity belongs to this pinned kernel object for its whole lifetime.
            // Re-querying image metadata after WM_CLOSE races process teardown and
            // can fail before the exit handle signals, wrongly blocking recovery.
            var pinnedIdentity = ClientRecoveryOwnership.Capture(handle, process.Id, owner);
            bool Safe() => !cancellation.IsCancellationRequested && current() && !connected()
                && ClientRecoveryOwnership.Matches(expected, pinnedIdentity, owner, false);
            if (!Safe()) return false;
            Log.Notify($"[Recovery] Client Closing pid={expected.ProcessId}; method=CloseMainWindow");
            var requested = process.CloseMainWindow();
            var deadline = Environment.TickCount64 + Math.Clamp(graceMilliseconds, 20, 10000);
            while (!Exited() && Environment.TickCount64 < deadline)
            { if (!Safe()) return false; await Task.Delay(20, cancellation); }
            if (!Exited())
            {
                if (!Safe() || !forceAuthorized())
                { Log.Warn($"[Recovery] Client close not confirmed pid={expected.ProcessId}; gracefulRequest={requested}; forceRefused=true"); return false; }
                // Responding only describes the window message pump. A disconnected client's
                // confirmation screen can pump messages forever while refusing WM_CLOSE.
                Log.Warn($"[Recovery] Client Closing pid={expected.ProcessId}; method=TerminateOwnedAfterCloseTimeout; gracefulRequest={requested}");
                if (!Safe() || !forceAuthorized()) return false;
                if (!TerminateProcess(handle, 0)) throw new Win32Exception(Marshal.GetLastWin32Error());
                deadline = Environment.TickCount64 + 5000;
                while (!Exited() && Environment.TickCount64 < deadline) await Task.Delay(20);
            }
            var exited = Exited();
            if (exited) Log.Notify($"[Recovery] Process Exited pid={expected.ProcessId}; confirmed=true");
            else Log.Warn($"[Recovery] Process exit timeout pid={expected.ProcessId}; restartBlocked=true");
            return exited;
        }
        catch (OperationCanceledException) { Log.Notify("[Recovery] Client close cancelled; restart blocked."); return false; }
        catch (Exception ex) { Log.Warn("[Recovery] Client close refused: " + ex.GetType().Name + "; hresult=" + ex.HResult + (ex is Win32Exception win32 ? "; nativeError=" + win32.NativeErrorCode : "")); return false; }
        finally { Gate.Release(); }
    }
}

public partial class ClientManager
{
    private static readonly SemaphoreSlim _startGate = new(1, 1);
    private static readonly Guid _clientOwner = Guid.NewGuid();
    private static OwnedClientIdentity _ownedIdentity;
    public static bool StartInProgress => _startGate.CurrentCount == 0;
    public static OwnedClientIdentity OwnedIdentity => _ownedIdentity;

    private static OwnedClientIdentity IdentityOf(Process process) => ClientRecoveryOwnership.Capture(process.Id, _clientOwner);

    public static async Task<bool> Start()
    {
        if (Kernel.OfflineMode || Game.Ready || !await _startGate.WaitAsync(0)) return false;
        try
        {
            if (IsRunning) { Log.Warn("[Login] Existing client retained; duplicate start blocked."); return false; }
            return await StartCore();
        }
        finally { _startGate.Release(); }
    }

    public static Task<bool> CloseOwnedForRecovery(OwnedClientIdentity expected, bool forceAllowed, CancellationToken cancellation, Func<bool> current)
        => CloseOwnedForRecovery(expected, forceAllowed, cancellation, current, () => false);

    public static async Task<bool> CloseOwnedForRecovery(OwnedClientIdentity expected, bool forceAllowed, CancellationToken cancellation, Func<bool> current, Func<bool> confirmedDisconnect)
    {
        if (Kernel.OfflineMode || !current() || cancellation.IsCancellationRequested || Game.Ready || StartInProgress) return false;
        var process = _process;
        if (process == null || process.HasExited) return true;
        return await OwnedClientShutdown.Close(process, expected, _clientOwner,
            () => current() && ReferenceEquals(process, _process),
            () => Game.Ready || Kernel.Proxy?.IsConnectedToAgentserver == true || Kernel.Proxy?.IsConnectedToGatewayserver == true,
            () => CanForceClose(forceAllowed, confirmedDisconnect, () => process.Responding), cancellation);
    }

    internal static bool CanForceClose(bool forceAllowed, Func<bool> confirmedDisconnect, Func<bool> responding)
        => forceAllowed && (confirmedDisconnect() || !responding());
}
