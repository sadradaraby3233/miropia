namespace OpenWorld.Engine.Audio;

/// <summary>One set of interchangeable file variants sharing a logical name.
/// Random pick, never the same one twice running: with eight carpet steps,
/// uniform random still repeats about one step in eight, and a doubled
/// footstep is audible as a stumble.</summary>
public sealed class VariantSet
{
    private readonly List<string> _paths = new();
    private readonly Random _random;
    private int _last = -1;

    public VariantSet(Random? random = null) => _random = random ?? Random.Shared;
    public IReadOnlyList<string> Paths => _paths;
    public int Count => _paths.Count;
    internal void Add(string path) => _paths.Add(path);

    public string Pick()
    {
        if (_paths.Count == 0) return "";
        if (_paths.Count == 1) return _paths[0];
        int index = _random.Next(_paths.Count);
        if (index == _last) index = (index + 1) % _paths.Count;
        _last = index;
        return _paths[index];
    }
}

/// <summary>Behaviour preserved from the previous engine (see MIGRATION.md). Call sites never
/// name a file, an extension, or a variant number: they ask for
/// "tiles/carpet" and get one of however many carpet footsteps exist.
/// Counts are never assumed — the tree on disk is scanned once at startup.</summary>
public sealed class SoundLibrary
{
    private static readonly string[] Extensions = { ".ogg", ".wav", ".mp3", ".flac" };

    private readonly Dictionary<string, VariantSet> _sets = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _exactVariants = new(StringComparer.Ordinal);
    private readonly Random? _random;

    public SoundLibrary(Random? random = null) => _random = random;

    public int Size => _sets.Count;

    /// <summary>Scan a directory tree of loose audio files (development layout).</summary>
    public void Scan(string root)
    {
        _sets.Clear();
        _exactVariants.Clear();
        if (!Directory.Exists(root)) return;
        foreach (string file in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories))
        {
            string relative = Path.GetRelativePath(root, file).Replace(Path.DirectorySeparatorChar, '/');
            int slash = relative.LastIndexOf('/');
            string dir = slash >= 0 ? relative[..(slash + 1)] : "";
            string filename = slash >= 0 ? relative[(slash + 1)..] : relative;
            AddFile(dir, filename, relative);
        }
    }

    /// <summary>Register an entry from a SoundVault pack (Phase 1 vault,
    /// Phase 5 cut-over): same logical-name rules, path is "pack:entry".</summary>
    public void AddPackEntry(string entryName)
    {
        string normalised = entryName.Replace(Path.DirectorySeparatorChar, '/');
        int slash = normalised.LastIndexOf('/');
        string dir = slash >= 0 ? normalised[..(slash + 1)] : "";
        string filename = slash >= 0 ? normalised[(slash + 1)..] : normalised;
        AddFile(dir, filename, "pack:" + normalised);
    }

    private void AddFile(string relativeDir, string filename, string storedPath)
    {
        int dot = filename.LastIndexOf('.');
        if (dot < 1) return;
        string stem = filename[..dot];
        string extension = filename[dot..];
        if (Array.IndexOf(Extensions, extension.ToLowerInvariant()) < 0) return;

        // Strip trailing digits to find the base name. A stem that is entirely
        // digits (tiles/carpet/1.ogg) yields an empty base, so the logical
        // name is the directory itself.
        int end = stem.Length;
        while (end > 0 && char.IsDigit(stem[end - 1])) end--;
        string baseName = stem[..end];
        // Walls and doors are the exception: broken_glass2 is a different wall
        // from broken_glass, not a second take. Each file is its own logical name.
        if (relativeDir is "walls/" or "doors/") baseName = stem;

        string logical = relativeDir + baseName;
        if (logical.EndsWith('/')) logical = logical[..^1];
        if (!_sets.TryGetValue(logical, out VariantSet? set))
        {
            set = new VariantSet(_random);
            _sets[logical] = set;
        }
        set.Add(storedPath);
        // A numbered item can also be requested by its complete stem
        // (such as a specific room tone), without changing group sampling.
        if (baseName != stem) _exactVariants.TryAdd(relativeDir + stem, storedPath);
    }

    public VariantSet? GetSet(string logical) => _sets.TryGetValue(logical, out VariantSet? s) ? s : null;
    public bool Has(string logical) => _sets.ContainsKey(logical) || _exactVariants.ContainsKey(logical);
    public int VariantCount(string logical) => GetSet(logical)?.Count ?? 0;

    /// <summary>Resolve to a concrete entry, choosing a variant. "" means
    /// nothing matched — callers must treat that as an error, not silence:
    /// an unheard footstep is indistinguishable from not having moved.</summary>
    public string Resolve(string logical) => GetSet(logical)?.Pick() ?? _exactVariants.GetValueOrDefault(logical, "");

    public IEnumerable<string> Names() => _sets.Keys;
}
