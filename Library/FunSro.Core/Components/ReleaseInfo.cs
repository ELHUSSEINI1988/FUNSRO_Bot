using System;
using System.IO;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace FunSro.Core.Components
{
    public static class ReleaseInfo
    {
        private static ReleaseMetadata _metadata;
        private static readonly object _lock = new();
        private static bool _initialized;

        public static string ProductName => _metadata?.Product ?? GetAssemblyProduct();
        public static string Version => _metadata?.Version ?? GetAssemblyInformationalVersion();
        public static string MaintenanceRevision => _metadata?.MaintenanceRevision ?? "unknown";
        public static string EngineVersion => _metadata?.EngineCompatibilityVersion ?? "unknown";
        public static string BuildVersion => _metadata?.BuildVersion ?? "unknown";
        public static string CoreApi => _metadata?.CoreApi ?? "unknown";
        public static string PackagedAtUtc => _metadata?.PackagedAtUtc ?? "unknown";
        public static string SourceArchiveSha256 => _metadata?.SourceArchiveSha256 ?? "unknown";

        public static void Initialize()
        {
            if (_initialized) return;
            lock (_lock)
            {
                if (_initialized) return;
                try
                {
                    string baseDir = AppDomain.CurrentDomain.BaseDirectory;
                    string releaseJsonPath = Path.Combine(baseDir, "release.json");
                    if (File.Exists(releaseJsonPath))
                    {
                        string json = File.ReadAllText(releaseJsonPath);
                        _metadata = JsonSerializer.Deserialize<ReleaseMetadata>(json, JsonOptions.Default);
                    }
                }
                catch
                {
                }
                _initialized = true;
            }
        }

        private static string GetAssemblyProduct()
        {
            try
            {
                var asm = Assembly.GetExecutingAssembly();
                var attr = asm.GetCustomAttribute<AssemblyProductAttribute>();
                return attr?.Product ?? "FunSRO Bot";
            }
            catch
            {
                return "FunSRO Bot";
            }
        }

        private static string GetAssemblyInformationalVersion()
        {
            try
            {
                var asm = Assembly.GetExecutingAssembly();
                var attr = asm.GetCustomAttribute<AssemblyInformationalVersionAttribute>();
                return attr?.InformationalVersion ?? "unknown";
            }
            catch
            {
                return "unknown";
            }
        }

        public sealed class ReleaseMetadata
        {
            [JsonPropertyName("product")] public string Product { get; set; }
            [JsonPropertyName("version")] public string Version { get; set; }
            [JsonPropertyName("engineCompatibilityVersion")] public string EngineCompatibilityVersion { get; set; }
            [JsonPropertyName("buildVersion")] public string BuildVersion { get; set; }
            [JsonPropertyName("coreApi")] public string CoreApi { get; set; }
            [JsonPropertyName("configSchema")] public int ConfigSchema { get; set; }
            [JsonPropertyName("networkUpdatesEnabled")] public bool NetworkUpdatesEnabled { get; set; }
            [JsonPropertyName("defaultChannel")] public string DefaultChannel { get; set; }
            [JsonPropertyName("sourceBranch")] public string SourceBranch { get; set; }
            [JsonPropertyName("sourceDirty")] public bool SourceDirty { get; set; }
            [JsonPropertyName("packagedAtUtc")] public string PackagedAtUtc { get; set; }
            [JsonPropertyName("maintenanceRevision")] public string MaintenanceRevision { get; set; }
            [JsonPropertyName("modifiedAtUtc")] public string ModifiedAtUtc { get; set; }
            [JsonPropertyName("sourceArchiveSha256")] public string SourceArchiveSha256 { get; set; }
            [JsonPropertyName("sourceBaseCommit")] public string SourceBaseCommit { get; set; }
            [JsonPropertyName("excludedLocalChanges")] public string[] ExcludedLocalChanges { get; set; }
        }

        public static class JsonOptions
        {
            public static readonly JsonSerializerOptions Default = new()
            {
                PropertyNameCaseInsensitive = true,
                ReadCommentHandling = JsonCommentHandling.Skip,
                AllowTrailingCommas = true
            };
        }
    }
}