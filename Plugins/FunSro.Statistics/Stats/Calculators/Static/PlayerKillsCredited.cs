using System.Threading;
using FunSro.Core;
using FunSro.Core.Components;
using FunSro.Core.Event;

namespace FunSro.Statistics.Stats.Calculators.Static;

internal class PlayerKillsCredited : IStatisticCalculator
{
    private int _count;
    public string Name => "PlayerKillsCredited";
    public string Label => LanguageManager.GetLangBySpecificKey("FunSro.Statistics", "Calculators.PlayerKillsCredited.Label", "Player kills credited");
    public StatisticsGroup Group => StatisticsGroup.Enemy;
    public string ValueFormat => "{0}";
    public UpdateType UpdateType => UpdateType.Static;
    public object GetValue() => Game.Ready ? _count : 0;
    public void Reset() => Interlocked.Exchange(ref _count, 0);
    public void Initialize() => EventManager.SubscribeEvent("OnPlayerKillCredited", new System.Action<uint>(_ =>
    {
        if (CalculatorRegistry.IsCollecting) Interlocked.Increment(ref _count);
    }));
}
