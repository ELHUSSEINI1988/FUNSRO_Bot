using System.Collections.Generic;
using TNBot.Core;

namespace TNBot.CommandCenter.Components;

internal class PluginConfig
{
    public static bool Enabled => PlayerConfig.Get("TNBot.CommandCenter.Enabled", true);

    public static Dictionary<string, string> GetEmoteToCommandMapping()
    {
        var result = new Dictionary<string, string>(16);

        foreach (var emoticon in Emoticons.Items)
        {
            var actionName = PlayerConfig.Get(
                $"TNBot.CommandCenter.MappedEmotes.{emoticon.Name}",
                Emoticons.GetEmoticonDefaultCommand(emoticon.Name)
            );

            result.Add(emoticon.Name, actionName);
        }

        return result;
    }

    public static string GetAssignedEmoteCommand(string emoteName)
    {
        var mapping = GetEmoteToCommandMapping();

        return mapping.ContainsKey(emoteName) ? mapping[emoteName] : Emoticons.GetEmoticonDefaultCommand(emoteName);
    }
}
