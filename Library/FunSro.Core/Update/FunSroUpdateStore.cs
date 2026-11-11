using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text.Json;

namespace FunSro.Core.Update;

// Offline foundation. No network, elevated launch, executable execution or upstream feed.
public sealed class FunSroUpdateManifest
{
    public int Schema { get; set; } = 1;
    public string Product { get; set; } = "FunSRO Bot";
    public string Version { get; set; } = "";
    public string Channel { get; set; } = "Stable";
    public string CoreApi { get; set; } = "2.11";
    public string PackageSha256 { get; set; } = "";
    public long PackageBytes { get; set; }
    public int ConfigSchema { get; set; } = 1;
    public Dictionary<string, string> Files { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public string[] RequiredFiles { get; set; } = Array.Empty<string>();
}

public sealed class FunSroUpdatePointer
{
    public string Version { get; set; } = "";
    public string ApplicationPath { get; set; } = "";
    public string UserDataPath { get; set; } = "";
    public int ConfigSchema { get; set; } = 1;
}

public sealed class FunSroUpdateStore
{
    public const string Product = "FunSRO Bot";
    public const string CoreApi = "2.11";
    public const int SupportedConfigSchema = 1;
    private readonly string _root;
    private readonly string _trustedPublicKey;
    public string FeedUrl { get; } = ""; // Not configured. A network UI is intentionally not connected.
    public bool NetworkEnabled => false;
    public string Channel { get; }

    public FunSroUpdateStore(string root, string trustedPublicKey, string channel = "Stable")
    {
        _root = Path.GetFullPath(root);
        _trustedPublicKey = trustedPublicKey;
        if (channel != "Stable" && channel != "Beta") throw new ArgumentException("Invalid release channel.");
        Channel = channel;
    }

    private static string Child(string parent, string relative)
    {
        if (string.IsNullOrWhiteSpace(relative) || Path.IsPathRooted(relative) || relative.Contains(':'))
            throw new InvalidDataException("Invalid package path.");
        var parts = relative.Replace('\\', '/').Split('/');
        if (parts.Any(p => p == "." || p == ".." || p.Length == 0 || p.TrimEnd(' ', '.') != p))
            throw new InvalidDataException("Unsafe package path.");
        var path = Path.GetFullPath(Path.Combine(parent, Path.Combine(parts)));
        if (!path.StartsWith(Path.GetFullPath(parent).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Path escapes update root.");
        NoLink(path);
        return path;
    }

    private static void NoLink(string path)
    {
        for (var current = new DirectoryInfo(Path.GetFullPath(path)); current != null; current = current.Parent)
            if (current.Exists && (current.Attributes & FileAttributes.ReparsePoint) != 0)
                throw new InvalidDataException("Update paths must not contain links.");
        if (File.Exists(path) && (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
            throw new InvalidDataException("Linked update file rejected.");
    }

    public FunSroUpdatePointer Current()
    {
        NoLink(_root);
        var path = Path.Combine(_root, "active.json"); NoLink(path);
        return File.Exists(path) ? JsonSerializer.Deserialize<FunSroUpdatePointer>(File.ReadAllBytes(path))
            ?? throw new InvalidDataException("Invalid active update pointer.") : null;
    }

    private static void RequireStopped(string userData)
    {
        using var identity = WindowsIdentity.GetCurrent();
        if (new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator)) throw new InvalidOperationException("Run maintenance at ordinary user integrity; no elevated updates.");
        if (Game.Ready || Kernel.Bot?.Running == true) throw new InvalidOperationException("Disconnect and close FunSRO before updating.");
        NoLink(userData);
        if (!Directory.Exists(userData)) return;
        foreach (var file in Directory.EnumerateFiles(userData, ".instance.lock", new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint, IgnoreInaccessible = false }))
        {
            NoLink(file);
            using var exclusive = new FileStream(file, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        }
    }

    private static void CopyData(string source, string destination)
    {
        Directory.CreateDirectory(destination);
        if (!Directory.Exists(source)) return;
        foreach (var entry in new DirectoryInfo(source).EnumerateFileSystemInfos())
        {
            if ((entry.Attributes & FileAttributes.ReparsePoint) != 0) throw new InvalidDataException("Linked configuration rejected.");
            if (entry.Name == ".instance.lock" || entry.Name == ".sessions.lock") continue;
            var target = Child(destination, entry.Name);
            if (entry is DirectoryInfo) CopyData(entry.FullName, target);
            else File.Copy(entry.FullName, target, false);
        }
    }

    private void WritePointer(FunSroUpdatePointer pointer)
    {
        var current = Path.Combine(_root, "active.json");
        var next = Path.Combine(_root, "active.next.json");
        NoLink(current); NoLink(next);
        File.WriteAllBytes(next, JsonSerializer.SerializeToUtf8Bytes(pointer));
        NoLink(Path.Combine(_root, "active.previous.json"));
        if (File.Exists(current)) File.Replace(next, current, Path.Combine(_root, "active.previous.json"), true);
        else File.Move(next, current);
    }

    // Only a separately run, non-elevated maintenance process may call this while app/instances are closed.
    // The selected user directory lock is held for the entire transaction, preventing a new instance using it.
    public FunSroUpdatePointer ApplyLocal(byte[] signedManifest, byte[] signature, string package, string userData,
        string currentVersion, Action<string, int, int> migrate = null)
    {
        NoLink(_root); NoLink(package); RequireStopped(userData);
        if (_root.Equals(Path.GetFullPath(userData), StringComparison.OrdinalIgnoreCase) ||
            _root.StartsWith(Path.GetFullPath(userData).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Update store must not be inside the source user directory.");
        Directory.CreateDirectory(_root);
        using var maintenance = new FileStream(Path.Combine(_root, ".update.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        Directory.CreateDirectory(userData);
        NoLink(Path.Combine(userData, ".sessions.lock"));
        using var sessions = new FileStream(Path.Combine(userData, ".sessions.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        RequireStopped(userData);
        NoLink(Path.Combine(userData, ".instance.lock"));
        using var instanceLock = new FileStream(Path.Combine(userData, ".instance.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        using var rsa = RSA.Create();
        if (string.IsNullOrWhiteSpace(_trustedPublicKey)) throw new CryptographicException("No trusted FunSRO signing key configured.");
        rsa.ImportFromPem(_trustedPublicKey);
        if (!rsa.VerifyData(signedManifest, signature, HashAlgorithmName.SHA256, RSASignaturePadding.Pss))
            throw new CryptographicException("Manifest signature verification failed.");
        var manifest = JsonSerializer.Deserialize<FunSroUpdateManifest>(signedManifest) ?? throw new InvalidDataException("Missing manifest.");
        if (manifest.Schema != 1 || manifest.Product != Product || manifest.Channel != Channel || manifest.CoreApi != CoreApi || manifest.ConfigSchema != SupportedConfigSchema)
            throw new InvalidDataException("Incompatible product, channel, Core API or configuration schema.");
        var version = new ProductReleaseVersion(manifest.Version);
        var current = new ProductReleaseVersion(currentVersion);
        if (version.CompareTo(current) <= 0) throw new InvalidDataException("Update must be a newer product version.");
        var installed = Current();
        if (installed != null && version.CompareTo(new ProductReleaseVersion(installed.Version)) <= 0)
            throw new InvalidDataException("Replay or downgrade of installed version rejected.");
        var info = new FileInfo(package);
        if (info.Length != manifest.PackageBytes || info.Length <= 0 || info.Length > 256L * 1024 * 1024)
            throw new InvalidDataException("Package size mismatch.");
        using (var input = File.OpenRead(package))
            if (!Convert.ToHexString(SHA256.HashData(input)).Equals(manifest.PackageSha256, StringComparison.OrdinalIgnoreCase))
                throw new CryptographicException("Package SHA256 mismatch.");
        var id = manifest.Version + "-" + Guid.NewGuid().ToString("N");
        var transaction = Child(_root, "transactions/" + id);
        var application = Child(transaction, "App");
        var migratedData = Child(transaction, "User");
        var backup = Child(transaction, "Backup");
        Directory.CreateDirectory(application);
        try
        {
            using var archive = ZipFile.OpenRead(package);
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            long expanded = 0;
            foreach (var entry in archive.Entries)
            {
                var name = entry.FullName.Replace('\\', '/').TrimEnd('/');
                if (name.Length == 0) continue;
                var target = Child(application, name);
                var category = name.Split('/')[0];
                if (new[] { "User", "Instances", "Logs", "Diagnostics", "update" }.Contains(category, StringComparer.OrdinalIgnoreCase) ||
                    (entry.ExternalAttributes >> 16 & 0xF000) == 0xA000)
                    throw new InvalidDataException("Private data or symbolic link in update package.");
                if (entry.FullName.EndsWith('/')) { Directory.CreateDirectory(target); continue; }
                if (!seen.Add(name) || !manifest.Files.TryGetValue(name, out var hash)) throw new InvalidDataException("Unlisted or duplicate package file.");
                expanded += entry.Length;
                if (expanded > 512L * 1024 * 1024 || seen.Count > 10000) throw new InvalidDataException("Package expansion limit exceeded.");
                Directory.CreateDirectory(Path.GetDirectoryName(target));
                entry.ExtractToFile(target, false);
                using var input = File.OpenRead(target);
                if (!Convert.ToHexString(SHA256.HashData(input)).Equals(hash, StringComparison.OrdinalIgnoreCase)) throw new CryptographicException("Dependency/file checksum mismatch.");
            }
            if (seen.Count != manifest.Files.Count || manifest.RequiredFiles.Length == 0 || manifest.RequiredFiles.Any(f => !seen.Contains(f)))
                throw new InvalidDataException("Missing declared dependency.");
            CopyData(userData, backup);
            CopyData(backup, migratedData);
            var old = Current();
            migrate?.Invoke(migratedData, old?.ConfigSchema ?? 1, manifest.ConfigSchema);
            File.WriteAllText(Child(transaction, "migration.json"), JsonSerializer.Serialize(new { from = old?.ConfigSchema ?? 1, to = manifest.ConfigSchema, result = "PASS" }));
            File.WriteAllBytes(Child(transaction, "signed-manifest.json"), signedManifest);
            File.WriteAllBytes(Child(transaction, "manifest.signature"), signature);
            var pointer = new FunSroUpdatePointer { Version = manifest.Version, ApplicationPath = application, UserDataPath = migratedData, ConfigSchema = manifest.ConfigSchema };
            File.AppendAllText(Path.Combine(_root, "history.jsonl"), JsonSerializer.Serialize(new { utc = DateTimeOffset.UtcNow, version = manifest.Version, result = "ACTIVATION_PREPARED" }) + Environment.NewLine);
            WritePointer(pointer); // Last fallible commit operation: atomically selects BOTH application and matching data.
            return pointer;
        }
        catch (Exception error)
        {
            // Leave old installation/data intact. Retain failed staging for deliberate inspection; do not execute it.
            File.WriteAllText(Child(transaction, "failure.json"), JsonSerializer.Serialize(new { type = error.GetType().Name, result = "NOT_ACTIVATED" }));
            throw;
        }
    }

    public FunSroUpdatePointer VerifiedCurrent() => VerifyPointer(Current() ?? throw new InvalidOperationException("No installed product version."));

    private FunSroUpdatePointer VerifyPointer(FunSroUpdatePointer pointer)
    {
        var app = Path.GetFullPath(pointer.ApplicationPath);
        var transactions = Path.GetFullPath(Path.Combine(_root, "transactions")) + Path.DirectorySeparatorChar;
        if (!app.StartsWith(transactions, StringComparison.OrdinalIgnoreCase) || Path.GetFileName(app) != "App") throw new InvalidDataException("Invalid active application path.");
        var transaction = Path.GetDirectoryName(app);
        if (Path.GetFullPath(pointer.UserDataPath) != Path.Combine(transaction, "User")) throw new InvalidDataException("Invalid active data path.");
        NoLink(app); NoLink(pointer.UserDataPath);
        var manifestPath=Child(transaction,"signed-manifest.json"); var signaturePath=Child(transaction,"manifest.signature");
        var bytes=File.ReadAllBytes(manifestPath);
        using var rsa=RSA.Create(); rsa.ImportFromPem(_trustedPublicKey);
        if(!rsa.VerifyData(bytes,File.ReadAllBytes(signaturePath),HashAlgorithmName.SHA256,RSASignaturePadding.Pss)) throw new CryptographicException("Installed manifest signature invalid.");
        var manifest=JsonSerializer.Deserialize<FunSroUpdateManifest>(bytes);
        if(manifest == null || manifest.Version!=pointer.Version || manifest.Product!=Product || manifest.CoreApi!=CoreApi || manifest.Channel!=Channel || manifest.ConfigSchema!=pointer.ConfigSchema || pointer.ConfigSchema!=SupportedConfigSchema) throw new InvalidDataException("Installed metadata mismatch.");
        var actualFiles=Directory.GetFiles(app,"*",SearchOption.AllDirectories);
        if(actualFiles.Length!=manifest.Files.Count || actualFiles.Any(f=>!manifest.Files.ContainsKey(Path.GetRelativePath(app,f).Replace('\\','/')))) throw new InvalidDataException("Unlisted installed file.");
        foreach(var file in manifest.Files)
        {
            using var input=File.OpenRead(Child(app,file.Key));
            if(!Convert.ToHexString(SHA256.HashData(input)).Equals(file.Value,StringComparison.OrdinalIgnoreCase)) throw new CryptographicException("Installed file changed.");
        }
        return pointer;
    }

    public void Rollback()
    {
        NoLink(_root);
        using var maintenance = new FileStream(Path.Combine(_root, ".update.lock"), FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        var active = Current() ?? throw new InvalidOperationException("No active update.");
        RequireStopped(active.UserDataPath);
        NoLink(Path.Combine(active.UserDataPath, ".sessions.lock"));
        using var activeLease = new FileStream(Path.Combine(active.UserDataPath, ".sessions.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        var previousFile = Path.Combine(_root, "active.previous.json"); NoLink(previousFile);
        var previous = JsonSerializer.Deserialize<FunSroUpdatePointer>(File.ReadAllBytes(previousFile)) ?? throw new InvalidDataException("No valid rollback pointer.");
        VerifyPointer(previous); // Reject damaged rollback targets before changing the active pointer.
        if (!Directory.Exists(previous.ApplicationPath) || !Directory.Exists(previous.UserDataPath)) throw new InvalidDataException("Rollback snapshot missing.");
        RequireStopped(previous.UserDataPath);
        NoLink(Path.Combine(previous.UserDataPath, ".sessions.lock"));
        using var previousLease = string.Equals(active.UserDataPath, previous.UserDataPath, StringComparison.OrdinalIgnoreCase) ? null : new FileStream(Path.Combine(previous.UserDataPath, ".sessions.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        File.AppendAllText(Path.Combine(_root, "history.jsonl"), JsonSerializer.Serialize(new { utc = DateTimeOffset.UtcNow, version = previous.Version, result = "ROLLBACK_PREPARED" }) + Environment.NewLine);
        WritePointer(previous);
    }
}
