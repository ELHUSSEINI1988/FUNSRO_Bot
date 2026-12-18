using FunSro.Core.Event;
using FunSro.Core.Extensions;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using static FunSro.Core.Extensions.NativeExtensions;

namespace FunSro.Core.Components;

public partial class ClientManager
{
    private static Process _process;

    /// <summary>
    /// The signatures the patch has always shipped with, kept in source so a client start never
    /// downloads code that decides which bytes are written into the game process.
    /// </summary>
    private static readonly string[] DefaultSignatures =
    [
        "Turkey = \"6A 00 68 78 18 43 01 68 8C 18 43 01\"",
        "VTC_Game = \"6A 00 68 F8 91 3F 01 68 0C 92 3F 01\"",
        "Taiwan = \"6A 00 68 30 58 43 01 68 44 58 43 01\""
    ];

    /// <summary>
    /// Get, has client exited <c>true</c> otherwise; <c>false</c>
    /// </summary>
    public static bool IsRunning => _process?.HasExited == false;

    /// <summary>
    /// Loads the client signatures from <c>client-signatures.cfg</c> next to the executable,
    /// falling back to the reviewed built-in list.
    /// </summary>
    /// <remarks>
    /// The previous implementation fetched this file from a third-party GitHub repository on every
    /// start. That made an external repository control which bytes are patched into the game
    /// process, and it broke offline starts. The local file is optional and only overrides the
    /// built-in entries.
    /// </remarks>
    private static Dictionary<GameClientType, string> LoadSignatures()
    {
        var signatures = new Dictionary<GameClientType, string>();
        var path = Path.Combine(Kernel.BasePath, "client-signatures.cfg");
        var lines = DefaultSignatures;

        if (File.Exists(path))
        {
            try
            {
                lines = File.ReadAllLines(path);
                Log.Debug($"Loading client signatures from {path}");
            }
            catch (Exception ex)
            {
                Log.Warn($"Could not read '{path}', using the built-in signatures: {ex.Message}");
                lines = DefaultSignatures;
            }
        }

        foreach (var line in lines)
        {
            var trimmedLine = line.Trim();

            // Skip empty lines and comments
            if (string.IsNullOrWhiteSpace(trimmedLine) ||
                trimmedLine.StartsWith("#", StringComparison.Ordinal) ||
                trimmedLine.StartsWith("//", StringComparison.Ordinal))
                continue;

            var parts = trimmedLine.Split('=', 2);
            if (parts.Length != 2)
                continue;

            var clientTypeName = parts[0].Trim();
            var signature = parts[1].Replace('"', ' ').Trim();
            if (signature.Length == 0)
                continue;

            if (Enum.TryParse<GameClientType>(clientTypeName, true, out var clientType))
            {
                signatures[clientType] = signature;
            }
            else
            {
                Log.Warn($"Unknown client type in signatures: {clientTypeName}");
            }
        }

        Log.Notify($"Loaded {signatures.Count} client signatures.");
        return signatures;
    }

    /// <summary>
    /// Gets the signature for the specified client type
    /// </summary>
    private static async Task<string> GetSignature(GameClientType type, Dictionary<GameClientType, string> signatures)
    {
        if (signatures.TryGetValue(type, out var signature))
            return signature;

        throw new ArgumentOutOfRangeException(nameof(type),
            $"No signature found for client type: {type}");
    }

    /// <summary>
    /// Start the game client
    /// </summary>
    /// <returns>Has successfully started <c>true</c>; otherwise <c>false</c></returns>
    private static async Task<bool> StartCore()
    {
        if (Kernel.OfflineMode)
            return false;
        var silkroadDirectory = GlobalConfig.Get<string>("FunSro.SilkroadDirectory");
        var executable = GlobalConfig.Get<string>("FunSro.SilkroadExecutable");
        var path = Path.Combine(silkroadDirectory, executable);

        if (!File.Exists(path))
        {
            Log.Error($"Silkroad executable not found: {path}");
            return false;
        }

        var libraryDllName = "Client.Library.dll";
        var fullPath = Path.Combine(Kernel.BasePath, libraryDllName);

        if (!File.Exists(fullPath))
        {
            Log.Error($"Client library not found: {fullPath}");
            return false;
        }

        var buffer = Encoding.Unicode.GetBytes(fullPath + "\0");
        var pathLen = (uint)buffer.Length;

        var gatewayIndex = GlobalConfig.Get<byte>("FunSro.GatewayIndex");
        var divisionIndex = GlobalConfig.Get<byte>("FunSro.DivisionIndex");
        var contentId = Game.ReferenceManager.DivisionInfo.Locale;

        var args = BuildCommandLineArguments(contentId, divisionIndex, gatewayIndex);

        var si = new STARTUPINFO();

        CreateMutex(0, false, "Silkroad Online Launcher");
        CreateMutex(0, false, "Ready");

        // Create suspended process
        if (!CreateProcess(
            null,
            $"\"{path}\" {args}",
            IntPtr.Zero,
            IntPtr.Zero,
            false,
            CREATE_SUSPENDED,
            IntPtr.Zero,
            silkroadDirectory,
            ref si,
            out var pi))
        {
            Log.Error("Failed to create game process");
            return false;
        }

        var semaphore = new Semaphore(0, 1, pi.dwProcessId.ToString());

        try
        {
            PrepareTempConfigFile(pi.dwProcessId, divisionIndex);

            var sroProcess = Process.GetProcessById((int)pi.dwProcessId);

            if (RequiresXigncodePatch(Game.ClientType) && !await ApplyXigncodePatch(sroProcess, pi))
                return false;

            _process = sroProcess;
            _ownedIdentity = IdentityOf(sroProcess);

            if (!InjectClientLibrary(pi, buffer, pathLen))
            {
                CleanupProcess(pi);
                return false;
            }

            var startupVisibility = CaptureStartupVisibility(sroProcess);
            ResumeThread(pi.hThread);
            if (startupVisibility.Hide)
                _ = ApplyStartupVisibilityAsync(startupVisibility, 120000);

            _process.Refresh();
            if (_process.HasExited)
            {
                Log.Error($"Process exited immediately after start (exit code: 0x{_process.ExitCode:X})");
                return false;
            }

            _process.EnableRaisingEvents = true;
            _process.Exited += ClientProcess_Exited;

            EventManager.FireEvent("OnStartClient");
            return true;
        }
        catch (Exception ex)
        {
            Log.Error($"Failed to start client: {ex.Message}");
            // No command line, credentials or packet contents in startup diagnostics.
            var nativeError = ex is System.ComponentModel.Win32Exception native ? native.NativeErrorCode.ToString(CultureInfo.InvariantCulture) : "n/a";
            Log.Error($"[Login] Startup exception={ex.GetType().FullName}; HResult=0x{ex.HResult:X8}; nativeError={nativeError}; stack={ex.StackTrace}");
            CleanupProcess(pi);
            return false;
        }
    }

    /// <summary>
    /// Builds command line arguments based on client type
    /// </summary>
    private static string BuildCommandLineArguments(byte contentId, byte divisionIndex, byte gatewayIndex)
    {
        if (Game.ClientType == GameClientType.RuSro)
        {
            var login = GlobalConfig.Get<string>("FunSro.RuSro.login");
            var password = GlobalConfig.Get<string>("FunSro.RuSro.password");
            return $"-LOGIN:{login} -PASSWORD:{password}";
        }

        return $"/{contentId} {divisionIndex} {gatewayIndex} 0";
    }

    /// <summary>
    /// Checks if the client type requires XIGNCODE patching
    /// </summary>
    private static bool RequiresXigncodePatch(GameClientType clientType)
    {
        return clientType == GameClientType.VTC_Game
            || clientType == GameClientType.Turkey
            || clientType == GameClientType.Taiwan;
    }

    /// <summary>
    /// Injects the client library into the target process
    /// </summary>
    private static bool InjectClientLibrary(PROCESS_INFORMATION pi, byte[] buffer, uint pathLen)
    {
        var handle = pi.hProcess;
        if (handle == IntPtr.Zero)
        {
            Log.Error("Process handle is invalid");
            return false;
        }

        try
        {
            var kernelHandle = GetModuleHandleW("kernel32.dll");
            if (kernelHandle == IntPtr.Zero)
            {
                Log.Error("Failed to get kernel32.dll handle");
                return false;
            }

            var loadLibAddr = GetProcAddress(kernelHandle, "LoadLibraryW");
            if (loadLibAddr == IntPtr.Zero)
            {
                Log.Error("Failed to get LoadLibraryW address");
                return false;
            }

            var remotePath = VirtualAllocEx(
                handle,
                IntPtr.Zero,
                pathLen,
                MEM_COMMIT | MEM_RESERVE,
                PAGE_READWRITE);

            if (remotePath == IntPtr.Zero)
            {
                Log.Error("Failed to allocate remote memory");
                return false;
            }

            try
            {
                if (!WriteProcessMemory(handle, remotePath, buffer, pathLen, out _))
                {
                    Log.Error("Failed to write library path to remote process");
                    return false;
                }

                var remoteThread = CreateRemoteThread(
                    handle,
                    IntPtr.Zero,
                    0,
                    loadLibAddr,
                    remotePath,
                    0,
                    IntPtr.Zero);

                if (remoteThread == IntPtr.Zero)
                {
                    Log.Error("Failed to create remote thread");
                    return false;
                }

                try
                {
                    Log.Debug("Waiting for LoadLibraryW to complete (10s timeout)...");
                    var waitResult = WaitForSingleObject(remoteThread, 10000);
                    if (waitResult != 0)
                    {
                        Log.Error("LoadLibraryW timed out after 10 seconds. The DLL injection may have deadlocked.");
                        return false;
                    }

                    if (!GetExitCodeThread(remoteThread, out var exitCode))
                    {
                        Log.Error("Failed to get remote thread exit code");
                        return false;
                    }

                    if (exitCode == 0)
                    {
                        Log.Error("LoadLibraryW failed: DLL could not be loaded. Verify the library exists and is compatible with the target process.");
                        return false;
                    }

                    // NTSTATUS error codes have the high two bits set (0xC0000000+)
                    if (exitCode >= 0xC0000000)
                    {
                        Log.Error($"LoadLibraryW crashed with NTSTATUS 0x{exitCode:X}. The DLL may be incompatible with the target process.");
                        return false;
                    }

                    Log.Notify($"Client library injected successfully (module handle: 0x{exitCode:X})");
                    return true;
                }
                finally
                {
                    CloseHandle(remoteThread);
                }
            }
            finally
            {
                VirtualFreeEx(handle, remotePath, 0, MEM_RELEASE);
            }
        }
        catch (Exception ex) {
            Log.Error($"DLL injection failed: {ex.Message}");
            return false;
        }
    }

    /// <summary>
    /// Applies an in-memory patch to the XIGNCODE module of the specified process
    /// </summary>
    private static async Task<bool> ApplyXigncodePatch(Process process, PROCESS_INFORMATION pi)
    {
        try
        {
            var signatures = LoadSignatures();
            if (signatures.Count == 0)
            {
                Log.Error("No client signatures loaded. Cannot start client.");
                return false;
            }

            ResumeThread(pi.hThread);
            await Task.Delay(250);
            SuspendThread(pi.hThread);

            var moduleMemory = new byte[process.MainModule.ModuleMemorySize];
            if (!ReadProcessMemory(
                process.Handle,
                process.MainModule.BaseAddress,
                moduleMemory,
                process.MainModule.ModuleMemorySize,
                out _))
            {
                Log.Error("Failed to read process memory for XIGNCODE patch");
                return false;
            }

            var signature = await GetSignature(Game.ClientType, signatures);
            var baseAddress = process.MainModule.BaseAddress.ToInt32();
            var address = FindPattern(signature, moduleMemory, baseAddress);

            if (address == IntPtr.Zero)
            {
                Log.Error("XIGNCODE patching failed! Signature not found.");
                Log.Error($"Please check if the signature for {Game.ClientType} is correct in client-signatures.cfg.");
                return false;
            }

            // Apply patches
            var patchJmp = new byte[] { 0xEB };
            var patchNop2 = new byte[] { 0x90, 0x90, 0x90, 0x90, 0x90 };

            WriteProcessMemory(pi.hProcess, address - 0x6F, patchJmp, 1, out _);
            WriteProcessMemory(pi.hProcess, address + 0x13, patchJmp, 1, out _);
            WriteProcessMemory(pi.hProcess, address + 0xC, patchNop2, 5, out _);
            WriteProcessMemory(pi.hProcess, address + 0x95, patchJmp, 1, out _);

            Log.Notify("XIGNCODE patch applied successfully");
        }
        catch (Exception ex)
        {
            Log.Error($"XIGNCODE patching exception: {ex.Message}");
        }
        finally
        {
            GC.Collect();
        }

        return true;
    }

    /// <summary>
    /// Kill the game client process
    /// </summary>
    public static void Kill()
    {
        if (!IsRunning)
            return;

        try
        {
            if (_process != null && _process.MainWindowHandle != IntPtr.Zero)
                _process.Kill();
        }
        catch (Exception ex)
        {
            Log.Error($"Failed to kill client process: {ex.Message}");
        }
    }

    /// <summary>
    /// Change client process title
    /// </summary>
    public static void SetTitle(string title)
    {
        if (_process != null && _process.MainWindowHandle != IntPtr.Zero)
            SetWindowText(_process.MainWindowHandle, title);
    }

    /// <summary>
    /// Change client visibility
    /// </summary>
    private static readonly object VisibilityGate = new();
    private static OwnedClientIdentity _visibilityOwner;
    private static IntPtr _clientWindow;
    private static (IntPtr Window, bool Visible)? _visibilityReported;
    private static bool _visibilityFailureReported;
    private sealed record StartupVisibility(Process Process, OwnedClientIdentity Identity, bool Hide);
    private static StartupVisibility _startupVisibility;
    private static bool _visibilityOverridden;

    private static StartupVisibility CaptureStartupVisibility(Process process)
    {
        lock (VisibilityGate)
        {
            _visibilityOverridden = false;
            var hide = GlobalConfig.Get<bool>("FunSro.General.HideOnStartClient");
            _startupVisibility = new StartupVisibility(process, _ownedIdentity, hide);
            Log.Notify($"[ClientVisibility] Startup PID={process.Id}; autoHide={hide}; profile={ProfileManager.SelectedProfile}.");
            return _startupVisibility;
        }
    }

    public static bool StartupHidesClient
    {
        get { lock (VisibilityGate) return _startupVisibility?.Hide == true; }
    }

    public static void RecheckStartupVisibility()
    {
        lock (VisibilityGate)
            if (_startupVisibility?.Hide == true && !_visibilityOverridden)
                _ = ApplyStartupVisibilityAsync(_startupVisibility, 10000);
    }

    private static async Task ApplyStartupVisibilityAsync(StartupVisibility request, int durationMs)
    {
        var deadline = Environment.TickCount64 + durationMs;
        bool applied = false;
        while (Environment.TickCount64 < deadline)
        {
            await Task.Delay(500).ConfigureAwait(false);
            lock (VisibilityGate)
            {
                if (_visibilityOverridden || !ReferenceEquals(_startupVisibility, request)
                    || !ReferenceEquals(_process, request.Process) || !Equals(_ownedIdentity, request.Identity)
                    || request.Process.HasExited)
                    return;
                applied = ApplyOwnedVisibility(false);
            }
        }
        if (!applied)
        {
            lock (VisibilityGate)
                if (ReferenceEquals(_startupVisibility, request) && !_visibilityOverridden)
                    ReportVisibilityFailure($"PID={request.Identity.ProcessId}; no hidden owned HWND confirmed before deadline");
        }
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr window, out uint processId);

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool IsWindowVisible(IntPtr window);

    [System.Runtime.InteropServices.DllImport("user32.dll", SetLastError = true)]
    private static extern bool ShowWindowAsync(IntPtr window, uint command);

    private static bool IsOwnedWindow(IntPtr window, int processId)
        => window != IntPtr.Zero && GetWindowThreadProcessId(window, out var owner) != 0 && owner == processId;

    public static void SetVisible(bool visible) => TrySetVisible(visible);

    public static bool TrySetVisible(bool visible)
    {
        lock (VisibilityGate)
        {
            _visibilityOverridden = true;
            return ApplyOwnedVisibility(visible);
        }
    }

    private static bool ApplyOwnedVisibility(bool visible)
    {
        lock (VisibilityGate)
        {
            var process = _process;
            var identity = _ownedIdentity;
            if (process == null || identity == null) return false;
            try
            {
                if (process.HasExited || process.Id != identity.ProcessId
                    || !ClientRecoveryOwnership.Matches(identity, IdentityOf(process), _clientOwner, false))
                    return false;
                if (!Equals(_visibilityOwner, identity))
                {
                    _visibilityOwner = identity;
                    _clientWindow = IntPtr.Zero;
                    _visibilityReported = null;
                    _visibilityFailureReported = false;
                }
                process.Refresh();
                var current = process.MainWindowHandle;
                if (IsOwnedWindow(current, identity.ProcessId))
                    _clientWindow = current;
                var window = _clientWindow;
                if (!IsOwnedWindow(window, identity.ProcessId) || !ReferenceEquals(process, _process)
                    || !Equals(identity, _ownedIdentity))
                    return false;
                if (IsWindowVisible(window) != visible)
                {
                    if (!ShowWindowAsync(window, visible ? SW_SHOW : SW_HIDE))
                    {
                        ReportVisibilityFailure($"PID={identity.ProcessId}; HWND=0x{window:X}; error={System.Runtime.InteropServices.Marshal.GetLastWin32Error()}");
                        return false;
                    }
                    if (IsWindowVisible(window) != visible) return false;
                }
                if (_visibilityReported != (window, visible))
                    Log.Notify($"[ClientVisibility] PID={identity.ProcessId}; HWND=0x{window:X}; visible={visible}.");
                _visibilityReported = (window, visible);
                _visibilityFailureReported = false;
                return true;
            }
            catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
            {
                ReportVisibilityFailure($"PID={identity.ProcessId}; {ex.Message}");
                return false;
            }
        }
    }

    private static void ReportVisibilityFailure(string detail)
    {
        if (_visibilityFailureReported) return;
        _visibilityFailureReported = true;
        Log.Warn($"[ClientVisibility] Request could not be applied; {detail}.");
    }


    /// <summary>
    /// Handles client process exit event
    /// </summary>
    private static void ClientProcess_Exited(object sender, EventArgs e)
    {
        if (sender is not Process process || !ReferenceEquals(process, _process)) return;
        Log.Warn($"Client process exited; pid={process.Id}; exitCode=0x{process.ExitCode:X8}.");
        EventManager.FireEvent("OnExitClient", process);
    }

    public static bool IsCurrentClientProcess(Process process) => process != null && ReferenceEquals(process, _process);

    /// <summary>
    /// Prepare the config file for loader
    /// </summary>
    private static void PrepareTempConfigFile(uint processId, int divisionIndex)
    {
        try
        {
            var tmpConfigFile = $"FunSro_{processId}.tmp";
            var division = Game.ReferenceManager.DivisionInfo.Divisions[divisionIndex];
            var gatewayPort = Game.ReferenceManager.GatewayInfo.Port;
            var redirectIp = "127.0.0.1";

            using var writer = new BinaryWriter(
                new FileStream(
                    Path.Combine(Path.GetTempPath(), tmpConfigFile),
                    FileMode.Create));

            writer.Write(GlobalConfig.Get<bool>("FunSro.Loader.DebugMode"));
            writer.WriteAscii(redirectIp);
            writer.Write(Kernel.Proxy.Port);
            writer.Write(division.GatewayServers.Count);

            foreach (var gatewayServer in division.GatewayServers)
                writer.WriteAscii(gatewayServer);

            writer.Write(gatewayPort);
        }
        catch (Exception ex)
        {
            Log.Error($"Failed to prepare temp config file: {ex.Message}");
        }
    }

    /// <summary>
    /// Searches the specified buffer for the first occurrence of a byte pattern
    /// </summary>
    private static IntPtr FindPattern(string stringPattern, byte[] buffer, int baseAddress)
    {
        try
        {
            var pattern = stringPattern
                .Split(' ', StringSplitOptions.RemoveEmptyEntries)
                .Select(p => byte.Parse(p, NumberStyles.AllowHexSpecifier))
                .ToArray();

            var patternLength = pattern.Length;
            var searchLength = buffer.Length - patternLength;

            for (var i = 0; i < searchLength; i++)
            {
                var found = true;
                for (var j = 0; j < patternLength; j++)
                {
                    if (buffer[i + j] != pattern[j])
                    {
                        found = false;
                        break;
                    }
                }

                if (found)
                    return (IntPtr)(baseAddress + i);
            }
        }
        catch (Exception ex)
        {
            Log.Error($"Pattern search failed: {ex.Message}");
        }

        return IntPtr.Zero;
    }

    /// <summary>
    /// Cleanup process handles
    /// </summary>
    private static void CleanupProcess(PROCESS_INFORMATION pi)
    {
        try
        {
            if (pi.hThread != IntPtr.Zero)
                CloseHandle(pi.hThread);

            if (pi.hProcess != IntPtr.Zero)
            {
                try
                {
                    var process = Process.GetProcessById((int)pi.dwProcessId);
                    process?.Kill();
                }
                catch (ArgumentException)
                {
                    // Process has already exited
                }

                CloseHandle(pi.hProcess);
            }
        }
        catch (Exception ex)
        {
            Log.Error($"Failed to cleanup process: {ex.Message}");
        }
    }
}
