using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Principal;
using System.Text.Json;
using FunSro.Core.Update;
namespace FunSro;
// Explicit local maintenance only. No feed, login, game action or process termination.
internal static class LocalMaintenance
{
    public static int Run(string[] args)
    {
        string resultPath=null;
        try
        {
            string Option(string name)
            {
                var index=Array.IndexOf(args,name);
                if(index<0 || index+1>=args.Length || args.Count(a=>a==name)!=1) throw new ArgumentException("Missing/duplicate maintenance option: "+name);
                return args[index+1];
            }
            resultPath=Path.GetFullPath(Option("--result"));
            using var identity=WindowsIdentity.GetCurrent();
            if(new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator)) throw new InvalidOperationException("Maintenance requires ordinary integrity.");
            var store=new FunSroUpdateStore(Option("--store"),File.ReadAllText(Option("--trusted-key")),Option("--channel"));
            var mode=Option("--mode");
            FunSroUpdatePointer pointer;
            if(mode=="apply") pointer=store.ApplyLocal(File.ReadAllBytes(Option("--manifest")),File.ReadAllBytes(Option("--signature")),Option("--package"),Option("--user-data"),Option("--current-version"));
            else if(mode=="rollback") { store.Rollback(); pointer=store.VerifiedCurrent(); }
            else if(mode=="status" || mode=="launch-offline") pointer=store.VerifiedCurrent();
            else throw new ArgumentException("Unknown maintenance mode.");
            if(mode=="launch-offline")
            {
                // Closed application only; same-instance lease prevents starting over an existing session.
                var exe=Path.Combine(pointer.ApplicationPath,"FunSRO Bot.exe");
                if(!File.Exists(exe)) throw new FileNotFoundException("Product executable missing.");
                var start=new ProcessStartInfo(exe){UseShellExecute=false,WorkingDirectory=pointer.ApplicationPath};
                start.ArgumentList.Add("--offline");start.ArgumentList.Add("--user-dir");start.ArgumentList.Add(pointer.UserDataPath);
                Process.Start(start);
            }
            File.WriteAllText(resultPath,JsonSerializer.Serialize(new { status="PASS",mode,version=pointer.Version,configurationSchema=pointer.ConfigSchema }));
            return 0;
        }
        catch(Exception error)
        {
            if(resultPath!=null) File.WriteAllText(resultPath,JsonSerializer.Serialize(new {status="FAIL",type=error.GetType().Name}));
            return 1;
        }
    }
}
