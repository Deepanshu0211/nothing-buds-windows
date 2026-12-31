using System.Text.RegularExpressions;

namespace NothingBuds.Services;

// Short local utterances, nearest example over word and character features.
// Reject weak and ambiguous matches instead of guessing a device command.
internal static class StudioAssistant
{
    private static readonly Dictionary<string, string> Examples = new()
    {
        ["battery"] = "Battery|battery level|charge left|how much battery|how long will they last|remaining runtime|how many hours left",
        ["status"] = "Status|what is connected|what mode is active|current settings|device info",
        ["diagnose"] = "Check audio|why does my audio sound bad|no sound|connection problems|bad audio|fix my sound|sounds muffled",
        ["bass"] = "Bass harmonics|more bass|deeper bass|increase bass|bass boost|make bass deeper|boost bass",
        ["light"] = "Reduce bass|less bass|disable bass|bass off|turn off bass|remove bass|decrease bass",
        ["game"] = "Competitive|gaming|games|footsteps|optimize for gaming|valorant|play games",
        ["cinema"] = "Cinema and dialogue|movie mode|watch movies|movies|netflix|cinema|film",
        ["voice"] = "Dialogue|clearer voices|speech|dialogue boost|clear vocals|podcast",
        ["level"] = "Smart loudness|balance volume|normalize audio|keep volume steady|even volume",
        ["auto"] = "Auto sound|automatic|smart sound|adapt music|auto mode",
        ["dry"] = "Effects off|disable effects|dry|no effects|clear effects|turn off all effects",
        ["aware"] = "Transparency|hear surroundings|aware mode|let sound in",
        ["anc"] = "Noise cancellation|anc|turn on anc|block noise|cancel noise",
        ["off"] = "ANC off|turn off anc|disable noise cancellation|noise control off"
    };
    internal static string Label(string key) => Examples[key].Split('|')[0];
    private static HashSet<string> Features(string text)
    {
        var features = new HashSet<string>();
        foreach (Match word in Regex.Matches(text.ToLowerInvariant(), "[a-z0-9]+"))
        {
            if (word.Value is "the" or "my" or "please" or "it" or "can" or "you" or "make" or "a" or "to" or "for") continue;
            features.Add(word.Value);
            string w = " " + word.Value + " ";
            for (int i = 0; i + 3 <= w.Length; i++) features.Add("#" + w.Substring(i, 3));
        }
        return features;
    }
    internal static string Match(string text)
    {
        var input = Features(text);
        if (input.Count == 0) return "";
        double best = 0, runner = 0;
        string id = "";
        foreach (var entry in Examples)
        {
            double score = entry.Value.Split('|').Select(Features).Max(x => x.Count(input.Contains) / Math.Sqrt(input.Count * x.Count));
            if (score > best) { runner = best; best = score; id = entry.Key; }
            else runner = Math.Max(runner, score);
        }
        if (input.Overlaps(["no", "off", "disable", "stop", "dont", "less", "remove"]) && id is not ("light" or "off" or "dry" or "diagnose")) return "";
        return best >= .57 && best - runner > .025 ? id : "";
    }
}
