using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using FunSro.Core.Components;

namespace FunSro.Core.Event;

public class EventManager
{
    private static readonly List<(string name, Delegate handler)> _listeners = new();
    private static readonly object _listenerGate = new();

    /// <summary>
    ///     Registers the event.
    /// </summary>
    /// <param name="name">The name.</param>
    /// <param name="handler">The handler.</param>
    public static void SubscribeEvent(string name, Delegate handler)
    {
        if (handler == null)
            return;

        lock (_listenerGate) _listeners.Add((name, handler));
    }

    /// <summary>
    ///     Registers the event.
    /// </summary>
    /// <param name="name">The name.</param>
    /// <param name="handler">The handler.</param>
    public static void SubscribeEvent(string name, Action handler)
    {
        if (handler == null)
            return;

        lock (_listenerGate) _listeners.Add((name, handler));
    }

    /// <summary>
    ///     Fires the event.
    /// </summary>
    /// <param name="name">The name.</param>
    /// <param name="parameters">The parameters.</param>
    public static void FireEvent(string name, params object[] parameters)
    {
        try
        {
            Delegate[] targets;
            lock (_listenerGate) targets = (
                from o in _listeners
                where o.name == name && o.handler.Method.GetParameters().Length == parameters.Length
                select o.handler
            ).ToArray();

            foreach (var target in targets)
                if (target.Target is Control view)
                {
                    if (view.IsDisposed || view.Disposing) continue;
                    if (!view.InvokeRequired) { target.DynamicInvoke(parameters); continue; }
                    var proxy = Kernel.Proxy;
                    var player = Game.Player;
                    var profile = ProfileManager.SelectedProfile;
                    bool characterEvent = name is "OnLoadCharacter" or "OnInventoryUpdate" or "OnWithdrawSkill" or "OnLearnSkillMastery" or "OnExpSpUpdate" || name.StartsWith("OnSkill", StringComparison.Ordinal);
                    bool sessionEvent = characterEvent || name is "OnAgentServerDisconnected" or "OnGatewayServerDisconnected" or "OnAgentServerConnected" or "OnClientConnected" or "OnStartClient" or "OnExitClient";
                    view.BeginInvoke(new Action(() =>
                    {
                        if (view.IsDisposed || view.Disposing) return;
                        if (sessionEvent && (!ReferenceEquals(proxy, Kernel.Proxy) || profile != ProfileManager.SelectedProfile)) return;
                        if (characterEvent && !ReferenceEquals(player, Game.Player)) return;
                        try { target.DynamicInvoke(parameters); } catch (Exception ex) { Log.Fatal(ex); }
                    }));
                }
                else if (Thread.CurrentThread.Name == "Network.PacketProcessor")
                    Task.Run(() => target.DynamicInvoke(parameters));
                else
                    target.DynamicInvoke(parameters);
        }
        catch (Exception e)
        {
            Log.Fatal(e);
        }
    }
}
