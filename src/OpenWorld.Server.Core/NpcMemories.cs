using System.Text.Json;

namespace OpenWorld.Server;

/// <summary>Small personal memories, keyed by stable NPC ID. This records
/// whether this player has met the NPC and whether they left a gift.</summary>
internal sealed class NpcMemories
{
    private const int MaxPeople = 64;
    private const int MaxIdLength = 96;
    private readonly Dictionary<string, bool> _people = new(StringComparer.Ordinal);

    public bool TryRecall(string id, out bool gift) => _people.TryGetValue(id, out gift);

    public bool Remember(Npc npc, bool gift = false)
    {
        if (npc.Id.Length is 0 or > MaxIdLength ||
            !(npc.Says.ContainsKey("returning") || npc.Says.ContainsKey("thanks_again"))) return false;
        if (_people.TryGetValue(npc.Id, out bool alreadyGifted))
        {
            if (!gift || alreadyGifted) return false;
            _people[npc.Id] = true;
            return true;
        }
        if (_people.Count == MaxPeople) _people.Remove(_people.Keys.First());
        _people[npc.Id] = gift;
        return true;
    }

    public string Serialise() => _people.Count == 0 ? "" : Convert.ToBase64String(JsonSerializer.SerializeToUtf8Bytes(_people));

    public void Load(string field)
    {
        _people.Clear();
        if (field.Length is 0 or > 48_000) return;
        try
        {
            var stored = JsonSerializer.Deserialize<Dictionary<string, bool>>(Convert.FromBase64String(field));
            if (stored is null) return;
            foreach (var (id, gift) in stored)
            {
                if (id.Length is > 0 and <= MaxIdLength) _people[id] = gift;
                if (_people.Count == MaxPeople) break;
            }
        }
        catch (Exception ex) when (ex is FormatException or JsonException) { }
    }
}
