using System.Text.RegularExpressions;

// Pure routing rules. A resumed task or internal web result must never become
// a slash command just because the user has edited the composer.
internal enum EntryPoint { Core, Stop, Knowledge, Lookup, Schedule, Skills, Prompt }
internal readonly record struct RequestRoute(EntryPoint Target, string Argument = "");
internal static class RequestRouter
{
    static readonly Regex command = new(@"^/(?<verb>kbfind|kb|знания|schedule|график|skills?)(?:\s+(?<body>.+))?$",
        RegexOptions.IgnoreCase | RegexOptions.Singleline | RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);
    public static RequestRoute Decide(string draft, bool busy, bool internalRequest)
    {
        if (busy) return new(EntryPoint.Stop);
        if (internalRequest) return new(EntryPoint.Core);
        var match = command.Match(draft.Trim());
        var argument = match.Groups["body"].Value;
        return match.Groups["verb"].Value.ToLowerInvariant() switch
        {
            "kbfind" => new(EntryPoint.Lookup, argument),
            "kb" or "знания" => new(EntryPoint.Knowledge, argument),
            "schedule" or "график" => new(EntryPoint.Schedule, argument),
            "skills" or "skill" when argument.Length == 0 => new(EntryPoint.Skills),
            _ => new(EntryPoint.Prompt, draft)
        };
    }
}
