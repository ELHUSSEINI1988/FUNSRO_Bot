using TNBot.Core.Components;

namespace TNBot.Statistics.Stats;

internal static class StatisticsLocalization
{
    public static string Get(string key, string fallback)
    {
        var localized = LanguageManager.GetLang(key);

        return string.IsNullOrWhiteSpace(localized) ? fallback : localized;
    }
}
