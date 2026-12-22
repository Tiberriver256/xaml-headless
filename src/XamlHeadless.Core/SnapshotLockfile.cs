using System.Text.Json;
using System.Text.Json.Serialization;

namespace XamlHeadless.Core;

public sealed record SnapshotEntry(
    string PixelSha256,
    int PixelWidth,
    int PixelHeight,
    int NodeCount
);

public sealed record SnapshotMismatch(
    string Key,
    string ExpectedSha256,
    string ActualSha256,
    int ExpectedNodes,
    int ActualNodes
);

public sealed record SnapshotComparison(
    int MatchedCount,
    IReadOnlyList<SnapshotMismatch> Changed,
    IReadOnlyList<string> Added,
    IReadOnlyList<string> Removed
)
{
    public bool Passed => Changed.Count == 0 && Removed.Count == 0;
}

/// <summary>
/// Deterministic SHA-256 visual snapshot lockfile for fast CI hash-mode regression gates.
/// Keys are sorted ordinally so lockfile diffs stay minimal and reproducible.
/// </summary>
public sealed class SnapshotLockfile
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    private readonly SortedDictionary<string, SnapshotEntry> _entries = new(StringComparer.Ordinal);

    public IReadOnlyDictionary<string, SnapshotEntry> Entries => _entries;

    public static string KeyFor(RenderArtifact artifact)
        => $"{artifact.DesignSystem}/{artifact.SceneName}/{artifact.Profile}/{artifact.Theme}";

    public void Record(RenderArtifact artifact)
    {
        if (string.IsNullOrWhiteSpace(artifact.PixelSha256))
            throw new ArgumentException("RenderArtifact must contain a non-empty PixelSha256.", nameof(artifact));

        _entries[KeyFor(artifact)] = new SnapshotEntry(
            artifact.PixelSha256,
            artifact.PixelWidth,
            artifact.PixelHeight,
            artifact.NodeCount);
    }

    public void RecordAll(IEnumerable<RenderArtifact> artifacts)
    {
        foreach (var artifact in artifacts)
            Record(artifact);
    }

    public SnapshotComparison Compare(IEnumerable<RenderArtifact> actualArtifacts)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var changed = new List<SnapshotMismatch>();
        var added = new List<string>();
        int matched = 0;

        foreach (var artifact in actualArtifacts)
        {
            string key = KeyFor(artifact);
            seen.Add(key);
            string actualHash = artifact.PixelSha256 ?? string.Empty;

            if (!_entries.TryGetValue(key, out var expected))
            {
                added.Add(key);
                continue;
            }

            if (string.Equals(expected.PixelSha256, actualHash, StringComparison.OrdinalIgnoreCase)
                && expected.PixelWidth == artifact.PixelWidth
                && expected.PixelHeight == artifact.PixelHeight)
            {
                matched++;
            }
            else
            {
                changed.Add(new SnapshotMismatch(
                    key,
                    expected.PixelSha256,
                    actualHash,
                    expected.NodeCount,
                    artifact.NodeCount));
            }
        }

        var removed = new List<string>();
        foreach (var key in _entries.Keys)
        {
            if (!seen.Contains(key))
                removed.Add(key);
        }

        return new SnapshotComparison(matched, changed, added, removed);
    }

    public void Save(string path)
    {
        string? dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir))
            Directory.CreateDirectory(dir);

        string tempPath = path + ".tmp";
        File.WriteAllText(tempPath, JsonSerializer.Serialize(_entries, JsonOptions));
        File.Move(tempPath, path, overwrite: true);
    }

    public static SnapshotLockfile Load(string path)
    {
        var lockfile = new SnapshotLockfile();
        if (!File.Exists(path))
            return lockfile;

        var parsed = JsonSerializer.Deserialize<Dictionary<string, SnapshotEntry>>(File.ReadAllText(path), JsonOptions);
        if (parsed is not null)
        {
            foreach (var (k, v) in parsed)
                lockfile._entries[k] = v;
        }
        return lockfile;
    }
}
