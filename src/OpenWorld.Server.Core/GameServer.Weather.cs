using System.Globalization;
using System.Text.Json;
using OpenWorld.Engine.Storage;
using OpenWorld.Shared;

namespace OpenWorld.Server;

internal sealed record WeatherRegion(int MinX, int MinY, int MaxX, int MaxY, int MinZ = 0, int MaxZ = 8, string Roof = "");
internal sealed record WeatherSeason(string Name, string[] Pattern);
internal sealed record WeatherRules(int PhaseTicks, int DaysPerSeason, WeatherSeason[] Seasons, WeatherRegion[] Roofs, WeatherRegion[] LowSpots);

public sealed partial class GameServer
{
    private WeatherRules? _weather;
    private string _weatherClockFile = "";
    private long _weatherEpoch, _weatherLoadedAt, _lastWeatherPhase = -1;
    private string _condition = "clear";
    private double _surfaceWet, _snowDepth;
    private const int PhasesPerDay = 4;
    private static readonly HashSet<string> WeatherKinds = new(StringComparer.Ordinal) { "clear", "drizzle", "rain", "wind", "flurries", "snow" };
    private static readonly HashSet<string> SnowBases = new(StringComparer.Ordinal) { "grass", "lawn", "shortgrass", "leaves", "gravel", "concrete", "stone", "cement", "marble", "soil", "dirt", "mud", "deck", "wood", "plank" };
    private static readonly HashSet<string> Pavement = new(StringComparer.Ordinal) { "concrete", "stone", "cement", "marble", "gravel" };

    private void LoadWeather(string playersDir)
    {
        _weather = null; _weatherEpoch = 0; _weatherLoadedAt = _tick; _lastWeatherPhase = -1;
        _condition = "clear"; _surfaceWet = _snowDepth = 0;
        string path = Path.Combine(_serverDir, "data", "weather.json");
        if (!File.Exists(path)) return;
        try
        {
            static bool Region(WeatherRegion? b) => b is not null && b.MinX <= b.MaxX && b.MinY <= b.MaxY && b.MinZ <= b.MaxZ;
            var rules = JsonSerializer.Deserialize<WeatherRules>(File.ReadAllText(path), new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
            if (rules is null || rules.PhaseTicks is < 120 or > 86400 || rules.DaysPerSeason is < 1 or > 31 ||
                rules.Seasons is not { Length: >= 2 and <= 8 } || !rules.Seasons.All(s => s is not null && WorkText(s.Name, 24) &&
                    s.Pattern is { Length: >= 2 and <= 24 } && s.Pattern.All(w => w is not null && WeatherKinds.Contains(w))) ||
                rules.Roofs is null || rules.Roofs.Length > 256 || !rules.Roofs.All(r => Region(r) && r.Roof is "roof" or "metal") ||
                rules.LowSpots is null || rules.LowSpots.Length > 256 || !rules.LowSpots.All(Region))
            { Log.Add("weather: invalid weather.json"); return; }
            _weather = rules;
            _weatherClockFile = Path.Combine(playersDir, "weather-clock.dat");
            if (File.Exists(_weatherClockFile) && long.TryParse(File.ReadAllText(_weatherClockFile), NumberStyles.None,
                CultureInfo.InvariantCulture, out long tick) && tick >= 0 && tick < long.MaxValue - int.MaxValue)
                _weatherEpoch = tick;
            UpdateWeatherClimate();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        { Log.Add("weather: could not load: " + ex.Message); }
    }

    private long WeatherAge => _weatherEpoch + (_tick - _weatherLoadedAt);
    private long WeatherPhase => _weather is null ? 0 : WeatherAge / _weather.PhaseTicks;
    private int SeasonAt(long phase) => (int)((phase / (_weather!.DaysPerSeason * PhasesPerDay)) % _weather.Seasons.Length);
    private string ConditionAt(long phase)
    {
        var s = _weather!.Seasons[SeasonAt(phase)];
        return s.Pattern[(int)(phase % (_weather.DaysPerSeason * PhasesPerDay) % s.Pattern.Length)];
    }

    // Bounded integration over earlier phases. Wetness and snow persist
    // after precipitation and are reconstructed exactly on server restart.
    private void UpdateWeatherClimate()
    {
        if (_weather is null) return;
        long phase = WeatherPhase;
        double wet = 0, snow = 0;
        for (long q = Math.Max(0, phase - 14); q <= phase; q++)
        {
            double f = q == phase ? (double)(WeatherAge % _weather.PhaseTicks) / _weather.PhaseTicks : 1;
            string kind = ConditionAt(q);
            bool winter = _weather.Seasons[SeasonAt(q)].Name.Equals("winter", StringComparison.OrdinalIgnoreCase);
            wet = Math.Clamp(wet + f * (kind switch { "rain" => 1.25, "drizzle" => 0.65, "wind" => -0.9, _ => -0.53 }), 0, 1);
            snow = Math.Clamp(snow + f * (kind switch { "snow" => 0.95, "flurries" => 0.48, "rain" => -1.2, _ => winter ? -0.12 : -0.85 }), 0, 1);
        }
        _surfaceWet = wet; _snowDepth = snow; _condition = ConditionAt(phase);
    }

    private static bool InWeatherRegion(WeatherRegion r, int x, int y, int z) =>
        x >= r.MinX && x <= r.MaxX && y >= r.MinY && y <= r.MaxY && z >= r.MinZ && z <= r.MaxZ;

    private string RoofAt(int x, int y, int z)
    {
        if (_weather is null) return "";
        foreach (var r in _weather.Roofs)
            if (InWeatherRegion(r, x, y, z)) return r.Roof;
        return "";
    }

    private string WeatherSurface(int x, int y, int z)
    {
        string ground = World.SurfaceAt(x, y, z);
        if (!FeatureOn("weather") || _weather is null || _snowDepth < 0.16 && _surfaceWet < 0.16 || RoofAt(x, y, z).Length > 0 || !SnowBases.Contains(ground)) return ground;
        if (_snowDepth >= 0.16) return "snow";
        if (_surfaceWet >= 0.36 && _weather.LowSpots.Any(r => InWeatherRegion(r, x, y, z))) return "puddle";
        return Pavement.Contains(ground) ? "wetconcrete" : ground;
    }

    private double WeatherWalkFactor(ConnectedPlayer p)
    {
        if (_snowDepth < 0.16 || WeatherSurface(p.X, p.Y, p.Z) != "snow") return 1;
        return 0.8 - 0.22 * _snowDepth;
    }

    private void WeatherStep(ConnectedPlayer p, string previousSurface, string surface)
    {
        if (!FeatureOn("weather") || _weather is null || surface != "puddle" || previousSurface == "puddle" || p.MoveSpeed < 2.5 ||
            !p.MoveRunning || _tick < p.NextWeatherSlipTick || p.BalanceUntil != 0 || p.BalanceDownUntil != 0) return;
        p.NextWeatherSlipTick = _tick + 150;
        CancelStride(p);
        ReleaseCarriedPatient(p);
        p.BalanceDownUntil = _tick + 43;
        p.Wetness = Math.Min(100, p.Wetness + 14);
        p.NeedsSave = true;
        Send(p.PeerId, Packet(Protocol.Notice, ("text", "You slip in the puddle and fall. Walk slowly through standing water."),
            ("sound", "tiles/puddle/trip"), ("important", true)), Protocol.ChannelEvent);
        HeardAt("tiles/puddle/trip", p.X, p.Y, p.Z, except: p.PeerId);
    }

    private void PublishWeather(ConnectedPlayer p, bool announce = false)
    {
        if (!FeatureOn("weather") || _weather is null) return;
        int season = SeasonAt(WeatherPhase);
        string roof = RoofAt(p.X, p.Y, p.Z);
        string fingerprint = $"{season},{_condition},{roof}";
        if (fingerprint == p.LastWeather) return;
        bool changedClimate = p.LastWeatherClimate != $"{season},{_condition}";
        p.LastWeather = fingerprint; p.LastWeatherClimate = $"{season},{_condition}";
        Send(p.PeerId, Packet(Protocol.WeatherState, ("kind", _condition), ("roof", roof),
            ("season", _weather.Seasons[season].Name), ("announce", announce && changedClimate ? WeatherTitle() : "")), Protocol.ChannelEvent);
    }

    private string WeatherTitle() => _weather is null ? "" : $"{_weather.Seasons[SeasonAt(WeatherPhase)].Name}. {WeatherWord(_condition)}.";
    private static string WeatherWord(string kind) => kind switch
    {
        "rain" => "Rain", "drizzle" => "Light rain", "wind" => "Windy", "snow" => "Snowfall", "flurries" => "Snow flurries", _ => "Clear skies"
    };

    private void DescribeWeather(ConnectedPlayer p)
    {
        if (_weather is null) { Notice(p, "This world does not have changing weather."); return; }
        long phase = WeatherPhase;
        int day = 1 + (int)(phase / PhasesPerDay % _weather.DaysPerSeason);
        string sheltered = RoofAt(p.X, p.Y, p.Z).Length > 0 ? "under cover" : "outdoors";
        string surface = WeatherSurface(p.X, p.Y, p.Z);
        string ground = surface switch { "puddle" => "You are standing in a puddle.", "snow" => "Snow is slowing movement here.",
            "wetconcrete" => "The pavement here is wet.", _ => "" };
        Notice(p, $"{WeatherTitle()} Day {day} of {_weather.DaysPerSeason} this season. You are {sheltered}. {ground} Next forecast: {WeatherWord(ConditionAt(phase + 1)).ToLowerInvariant()}.");
    }

    private void FlushWeatherClock()
    {
        if (_weather is not null && !AtomicTextFile.TryWrite(_weatherClockFile, WeatherAge.ToString(CultureInfo.InvariantCulture)))
            Log.Add("weather: could not save calendar checkpoint");
    }

    private void StepWeather()
    {
        if (!FeatureOn("weather") || _weather is null) return;
        var phase = WeatherPhase;
        bool changed = phase != _lastWeatherPhase;
        if (changed || _tick % 15 == 0) UpdateWeatherClimate();
        if (changed || _tick % 12 == 0)
            foreach (var p in AllPlayers()) PublishWeather(p, changed && _lastWeatherPhase >= 0);
        if (changed || _tick % 900 == 0)
        {
            _lastWeatherPhase = phase;
            FlushWeatherClock();
        }
        if (_tick % 60 == 0 && _condition is "rain" or "drizzle" or "snow")
            foreach (var p in AllPlayers())
                if (RoofAt(p.X, p.Y, p.Z).Length == 0)
                {
                    p.Wetness = Math.Min(100, p.Wetness + (_condition == "rain" ? 1.7 : 0.45));
                    p.PositionNeedsSave = true;
                }
    }
}
