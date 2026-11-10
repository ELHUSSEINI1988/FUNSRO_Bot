using TNBot.Core.Components;

namespace TNBot.Statistics.Stats;

internal static class StatisticsLocalization
{
    public static string Get(string key, string fallback)
    {
        return LanguageManager.GetLangBySpecificKey("TNBot.Statistics", key, fallback);
    }
}
