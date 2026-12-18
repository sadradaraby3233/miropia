namespace OpenWorld.Engine.Audio;

/// <summary>Personal ambience bed: blend the running storm into the
/// under-roof recording when the server says the listener is sheltered.</summary>
public sealed class WeatherAudio(WorldAudio audio)
{
    private const double Silent = -62;
    private sealed class Layer(string logical, int slot, double level)
    {
        public readonly string Logical = logical;
        public readonly int Slot = slot;
        public double Level = level;
        public double Target = level;
    }
    private readonly List<Layer> _layers = new();
    private readonly HashSet<string> _missing = new(StringComparer.Ordinal);

    public void Set(string kind, string roof)
    {
        bool covered = roof is "roof" or "metal";
        var (logical, level) = kind switch
        {
            "rain" when covered => ("ambiences/rainroof_owlstorm", roof == "metal" ? -9.0 : -15.0),
            "drizzle" when covered => ("ambiences/rainroof_owlstorm", roof == "metal" ? -19.0 : -26.0),
            "rain" => ("ambiences/rain", -14.0),
            "drizzle" => ("ambiences/lightrain", -20.0),
            "wind" or "snow" when !covered => ("ambiences/wind", -24.0),
            _ => ("", Silent)
        };
        foreach (var layer in _layers) layer.Target = layer.Logical == logical ? level : Silent;
        if (logical.Length == 0 || _layers.Any(l => l.Logical == logical) || _missing.Contains(logical)) return;
        int slot = audio.LoopHere(logical, Silent);
        if (slot < 0) { _missing.Add(logical); return; }
        _layers.Add(new Layer(logical, slot, Silent) { Target = level });
    }

    public void Step(int tickCount)
    {
        if (tickCount <= 0) return;
        double change = 3.1 * tickCount;
        for (int i = _layers.Count - 1; i >= 0; i--)
        {
            var layer = _layers[i];
            if (layer.Level != layer.Target)
            {
                layer.Level += Math.Clamp(layer.Target - layer.Level, -change, change);
                audio.SetLoop(layer.Slot, layer.Level);
            }
            if (layer.Level <= Silent && layer.Target <= Silent)
            { audio.Stop(layer.Slot); _layers.RemoveAt(i); }
        }
    }

    public void Clear()
    {
        foreach (var layer in _layers) audio.Stop(layer.Slot);
        _layers.Clear(); _missing.Clear();
    }
}
