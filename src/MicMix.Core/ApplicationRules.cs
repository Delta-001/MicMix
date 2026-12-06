namespace MicMix.Core;

public sealed record ProcessNode(int Id, int ParentId, string Name);

public static class ApplicationRules
{
    public static string NormalizeName(string? name)
    {
        string file = Path.GetFileName((name ?? "").Trim());
        return (file.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? file[..^4] : file).ToLowerInvariant();
    }
    public static string[] NormalizeNames(IEnumerable<string>? names) => (names ?? []).Select(NormalizeName).Where(x => x.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase).ToArray();
    public static bool IsWithin(int processId, int rootId, IReadOnlyDictionary<int, ProcessNode> processes)
    {
        var visited = new HashSet<int>();
        while (processId > 0 && visited.Add(processId))
        {
            if (processId == rootId) return true;
            if (!processes.TryGetValue(processId, out var node)) break;
            processId = node.ParentId;
        }
        return false;
    }
    // The Windows API includes a process TREE. Never select a parent that could contain
    // an excluded child, and never include both a parent and its child (double audio).
    public static int[] SelectRoots(IEnumerable<int> audioPids, IReadOnlyDictionary<int, ProcessNode> processes, IEnumerable<string> excludedNames, int ownPid)
    {
        var names = NormalizeNames(excludedNames).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var excluded = processes.Values.Where(p => p.Id == ownPid || names.Contains(NormalizeName(p.Name))).Select(p => p.Id).Append(ownPid).ToArray();
        var allowed = audioPids.Where(pid => processes.ContainsKey(pid) && !excluded.Any(blocked => IsWithin(pid, blocked, processes) || IsWithin(blocked, pid, processes))).Distinct().ToArray();
        return allowed.Where(pid => !allowed.Any(other => other != pid && IsWithin(pid, other, processes))).Order().ToArray();
    }
}
