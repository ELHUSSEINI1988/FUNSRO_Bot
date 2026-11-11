using System;
using System.IO;
using System.Security.AccessControl;
using System.Security.Principal;

namespace FunSro.Core.Components;

/// <summary>
///     Restricts a configuration directory to the account that runs the bot.
/// </summary>
/// <remarks>
///     <para>
///         The user directory holds profiles, the selected server, the account store and the logs.
///         With the default inherited permissions every local account of the machine can read them.
///     </para>
///     <para>
///         <see cref="Harden" /> removes the inherited permissions once and grants full control to
///         the current account, <c>SYSTEM</c> and the local administrators. It is idempotent and
///         best effort: a directory the owner already restricted by hand, a network share or a file
///         system without ACL support is left untouched and only reported.
///     </para>
///     <para>
///         The permissions are set on the target machine, never inside a release package: an ACL
///         shipped in a zip would carry a foreign account identifier and lock the real user out.
///     </para>
/// </remarks>
public static class UserDirectorySecurity
{
    /// <summary>
    ///     Protects <paramref name="directory" /> when it still inherits its permissions.
    /// </summary>
    public static void Harden(string directory)
    {
        if (string.IsNullOrWhiteSpace(directory) || !OperatingSystem.IsWindows())
            return;

        try
        {
            var info = new DirectoryInfo(directory);

            if (!info.Exists || IsRemote(directory))
                return;

            var security = info.GetAccessControl(AccessControlSections.Access);

            // Already protected, either by an earlier start or by the owner on purpose.
            if (security.AreAccessRulesProtected)
                return;

            security.SetAccessRuleProtection(true, false);
            Allow(security, WindowsIdentity.GetCurrent().User);
            Allow(security, new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null));
            Allow(security, new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null));
            info.SetAccessControl(security);

            Log.Debug("[FunSRO Security] Configuration directory restricted to the current account. Directory=" + directory);
        }
        catch (Exception exception) when (
            exception is UnauthorizedAccessException ||
            exception is IOException ||
            exception is NotSupportedException ||
            exception is PlatformNotSupportedException ||
            exception is InvalidOperationException ||
            exception is ArgumentException ||
            exception is IdentityNotMappedException)
        {
            // Never block the start: the directory stays usable with its inherited permissions.
            Log.Warn("[FunSRO Security] Configuration directory keeps its inherited permissions. Directory=" +
                     directory + " Reason=" + exception.GetType().Name);
        }
    }

    private static void Allow(DirectorySecurity security, IdentityReference identity)
    {
        if (identity == null)
            return;

        security.AddAccessRule(new FileSystemAccessRule(
            identity,
            FileSystemRights.FullControl,
            InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit,
            PropagationFlags.None,
            AccessControlType.Allow));
    }

    private static bool IsRemote(string path)
    {
        if (path.StartsWith(@"\\", StringComparison.Ordinal))
            return true;

        try
        {
            var root = Path.GetPathRoot(Path.GetFullPath(path));

            return string.IsNullOrEmpty(root) || new DriveInfo(root).DriveType == DriveType.Network;
        }
        catch (Exception exception) when (
            exception is ArgumentException ||
            exception is IOException ||
            exception is UnauthorizedAccessException)
        {
            return true;
        }
    }
}
