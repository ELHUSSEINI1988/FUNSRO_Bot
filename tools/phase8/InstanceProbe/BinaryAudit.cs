using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Security.Cryptography;
using System.Text.Json;

namespace InstanceProbe;

// Metadata only: installed assemblies are never loaded or executed.
internal static class BinaryAudit
{
    private sealed record Image(string Version, string Mvid, Dictionary<string, string> Methods);
    private static Image Read(string path)
    {
        using var stream = File.OpenRead(path);
        using var pe = new PEReader(stream);
        var md = pe.GetMetadataReader();
        var methods = new Dictionary<string, string>();
        foreach (var handle in md.TypeDefinitions)
        {
            var type = md.GetTypeDefinition(handle);
            var name = md.GetString(type.Namespace) + "." + md.GetString(type.Name);
            foreach (var methodHandle in type.GetMethods())
            {
                var method = md.GetMethodDefinition(methodHandle);
                if (method.RelativeVirtualAddress == 0) continue;
                var key = name + "::" + md.GetString(method.Name) + ":" + Convert.ToHexString(md.GetBlobBytes(method.Signature));
                methods[key] = Convert.ToHexString(SHA256.HashData(pe.GetMethodBody(method.RelativeVirtualAddress).GetILBytes()));
            }
        }
        return new Image(md.GetAssemblyDefinition().Version.ToString(), md.GetGuid(md.GetModuleDefinition().Mvid).ToString(), methods);
    }

    public static int Run(string[] args)
    {
        if (args.Length != 3) throw new ArgumentException("audit <installed-root> <our-build-root> <report-path>");
        var reports = new List<object>();
        foreach (var relative in new[] { "FunSro.dll", "FunSro.Core.dll", "FunSro.FileSystem.dll", "FunSro.NavMeshApi.dll",
            "Data/Bots/FunSro.Training.dll", "Data/Plugins/FunSro.General.dll", "Data/Plugins/FunSro.Skills.dll", "Data/Plugins/FunSro.Protection.dll", "Data/Plugins/FunSro.Inventory.dll" })
        {
            var installedPath = Path.Combine(args[0], relative);
            var builtPath = Path.Combine(args[1], relative);
            if (!File.Exists(installedPath) || !File.Exists(builtPath))
            {
                reports.Add(new { file = relative, comparable = false });
                continue;
            }
            var installed = Read(installedPath);
            var built = Read(builtPath);
            var common = installed.Methods.Keys.Intersect(built.Methods.Keys).ToArray();
            var identical = common.Count(key => installed.Methods[key] == built.Methods[key]);
            reports.Add(new { file = relative, comparable = true,
                installedVersion = installed.Version, builtVersion = built.Version,
                installedFileVersion = FileVersionInfo.GetVersionInfo(installedPath).FileVersion,
                installedMvid = installed.Mvid, builtMvid = built.Mvid,
                installedMethods = installed.Methods.Count, builtMethods = built.Methods.Count,
                commonMethodSignatures = common.Length, identicalRawMethodIL = identical,
                note = "Raw IL/signature tokens and build options can differ; this does not establish full source equivalence." });
            Console.WriteLine($"AUDIT {relative}: installed={installed.Version} built={built.Version} sameIL={identical}/{common.Length}");
        }
        File.WriteAllText(args[2], JsonSerializer.Serialize(reports, new JsonSerializerOptions { WriteIndented = true }));
        return 0;
    }
}
