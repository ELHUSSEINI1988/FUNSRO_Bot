using System;
using System.Reflection;
using System.Threading.Tasks;
using FunSro.Core;
using FunSro.Core.Client;
using FunSro.Core.Objects;
using FunSro.Core.Objects.Spawn;
using FunSro.Core.Network;

namespace InstanceProbe;
internal static class NpcCloseProbe
{
    public static int Run()
    {
        Kernel.OfflineMode = true;
        Game.ReferenceManager = new ReferenceManager();
        var player = new Player(0);
        typeof(Game).GetProperty("Player").SetValue(null, player);
        var npc = new SpawnedNpc(0) { UniqueId = 123 };
        var pending = typeof(DialogState).GetField("RequestedCloseNpcId", BindingFlags.Instance | BindingFlags.NonPublic);
        var asm = typeof(Game).Assembly;
        var request = (IPacketHandler)Activator.CreateInstance(asm.GetType("FunSro.Core.Network.Handler.Agent.Action.ActionDeselectRequest", true));
        var response = (IPacketHandler)Activator.CreateInstance(asm.GetType("FunSro.Core.Network.Handler.Agent.Action.ActionDeselectResponse", true));
        int checks = 0;
        void Check(bool ok, string message) { if (!ok) throw new Exception(message); checks++; Console.WriteLine("PASS " + message); }
        DialogState Open() { var d = new DialogState { Npc = npc }; player.State.DialogState = d; return d; }
        void Request(uint id) { var p = new Packet(0x704B); p.WriteUInt(id); p.Lock(); request.Invoke(p); }
        void Response(byte result) { var p = new Packet(0xB04B); p.WriteByte(result); p.Lock(); response.Invoke(p); }
        var dialog = Open(); Request(999);
        Check((uint)pending.GetValue(dialog) == 0, "Wrong NPC cannot mark the active dialog for closing");
        Response(1); Check(ReferenceEquals(dialog, player.State.DialogState), "Unsolicited success cannot clear an unrelated dialog");
        Request(123); Check((uint)pending.GetValue(dialog) == 123, "Native client request marks the matching dialog even when NPC despawned");
        Response(2); Check(ReferenceEquals(dialog, player.State.DialogState), "Rejected close leaves dialog intact");
        Response(1); Check(player.State.DialogState == null, "Confirmed matching close clears dialog");
        dialog = Open(); Request(123); var replacement = Open(); Response(1);
        Check(ReferenceEquals(replacement, player.State.DialogState), "Old request does not close a replacement dialog");
        dialog = Open();
        var task = Task.Run(() => npc.TryDeselect());
        Check(System.Threading.SpinWait.SpinUntil(() => (uint)pending.GetValue(dialog) == 123, 2000), "Direct bot TryDeselect marks the same pending close before sending");
        Response(1); Check(player.State.DialogState == null, "Actual response handler clears direct bot dialog on success");
        Check(task.Wait(7000) && !task.Result, "Offline unsent request times out without claiming successful network close");
        Console.WriteLine("NPC_CLOSE_PASS checks=" + checks + "; Offline only; no live NPC closure claim");
        return 0;
    }
}
