namespace AiSupport.Api.Features.WebSearch;

// robots.txt: a site's rules for automated readers (https://www.rfc-editor.org/rfc/rfc9309). We follow the group for our
// own product token if there is one, otherwise the "*" group; within it, the LONGEST matching Allow/Disallow rule wins
// (Allow wins a tie). "*" in a rule matches anything, "$" anchors the end. An empty "Disallow:" allows everything.
public sealed class RobotsTxt
{
    public static readonly RobotsTxt AllowAll = new([]);
    public static readonly RobotsTxt DisallowAll = new([new Rule("/", Allow: false)]);

    private sealed record Rule(string Pattern, bool Allow);

    private readonly IReadOnlyList<Rule> _rules;

    private RobotsTxt(IReadOnlyList<Rule> rules) => _rules = rules;

    public static RobotsTxt Parse(string content, string productToken)
    {
        var groups = new List<(List<string> Agents, List<Rule> Rules)>();
        (List<string> Agents, List<Rule> Rules)? current = null;
        var lastWasAgent = false;

        foreach (var rawLine in content.Split('\n'))
        {
            var line = rawLine;
            var hash = line.IndexOf('#');
            if (hash >= 0)
                line = line[..hash];
            var colon = line.IndexOf(':');
            if (colon <= 0)
                continue;
            var key = line[..colon].Trim().ToLowerInvariant();
            var value = line[(colon + 1)..].Trim();

            if (key == "user-agent")
            {
                // Consecutive User-agent lines share one group.
                if (current is null || !lastWasAgent)
                {
                    current = ([], []);
                    groups.Add(current.Value);
                }
                current.Value.Agents.Add(value.ToLowerInvariant());
                lastWasAgent = true;
                continue;
            }
            lastWasAgent = false;
            if (current is null || (key != "allow" && key != "disallow"))
                continue;
            if (key == "disallow" && value.Length == 0)
                continue;   // "Disallow:" with nothing = no restriction
            current.Value.Rules.Add(new Rule(value, key == "allow"));
        }

        var token = productToken.ToLowerInvariant();
        var group = groups.FirstOrDefault(g => g.Agents.Any(a => a != "*" && token.StartsWith(a, StringComparison.Ordinal)));
        if (group.Agents is null)
            group = groups.FirstOrDefault(g => g.Agents.Contains("*"));
        return group.Rules is null ? AllowAll : new RobotsTxt(group.Rules);
    }

    public bool IsAllowed(string pathAndQuery)
    {
        var path = string.IsNullOrEmpty(pathAndQuery) ? "/" : pathAndQuery;
        Rule? best = null;
        foreach (var rule in _rules)
        {
            if (!Matches(rule.Pattern, path))
                continue;
            if (best is null || rule.Pattern.Length > best.Pattern.Length
                || (rule.Pattern.Length == best.Pattern.Length && rule.Allow))
                best = rule;
        }
        return best?.Allow ?? true;
    }

    // Wildcard match: '*' = any characters, a trailing '$' = end of the path. Otherwise a prefix match.
    private static bool Matches(string pattern, string path)
    {
        var anchored = pattern.EndsWith('$');
        if (anchored)
            pattern = pattern[..^1];
        var parts = pattern.Split('*');
        if (!path.StartsWith(parts[0], StringComparison.Ordinal))
            return false;
        var position = parts[0].Length;
        for (var i = 1; i < parts.Length; i++)
        {
            if (parts[i].Length == 0)
            {
                if (i == parts.Length - 1)
                    return true;   // pattern ends in '*'
                continue;
            }
            var found = path.IndexOf(parts[i], position, StringComparison.Ordinal);
            if (found < 0)
                return false;
            position = found + parts[i].Length;
        }
        return !anchored || position == path.Length;
    }
}
