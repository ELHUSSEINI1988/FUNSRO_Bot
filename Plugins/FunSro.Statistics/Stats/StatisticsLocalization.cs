using FunSro.Core.Components;

namespace FunSro.Statistics.Stats;

internal static class StatisticsLocalization
{
    public static string Get(string key, string fallback)
    {
        return LanguageManager.GetLangBySpecificKey("FunSro.Statistics", key, fallback);
    }
}
