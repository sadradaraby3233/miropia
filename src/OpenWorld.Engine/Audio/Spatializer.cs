using OpenWorld.Engine.World;

namespace OpenWorld.Engine.Audio;

/// <summary>Where the listener's head is, in world units + facing degrees.</summary>
public readonly record struct ListenerPose(int X, int Y, int Z, double FacingDegrees);

/// <summary>One positioned sound, resolved to stereo parameters.</summary>
public readonly record struct SpatialResult(double Pan, double GainDb, double CutoffHz, double DistanceMetres);

/// <summary>
/// Pure stereo spatialisation math (Phase 1; the actual playback backend —
/// NAudio on Windows/cross-platform WASAPI/ALSA, with an optional HRTF
/// convolution stage — is Phase 2 and consumes exactly these numbers).
///
/// Deliberately kept free of any
/// audio-device code so it is unit-testable headless, and so the backend can
/// be swapped without touching game code.
///
/// Wall muffling preserves the mass-law behaviour from ARCHITECTURE.md:
/// blockage (0..1, summed wall material weight along the line) drops the
/// low-pass cutoff from 22 kHz toward 300 Hz and the level by up to 9 dB.
/// A wall makes a sound duller before it makes it quieter; that dullness is
/// the cue that places it on the other side of the wall.
/// </summary>
public static class Spatializer
{
    public const double MaxCutoffHz = 22000.0;
    public const double MinCutoffHz = 300.0;
    public const double MaxMuffleDb = -9.0;

    public static SpatialResult Compute(int srcX, int srcY, int srcZ, ListenerPose listener, double blockage)
    {
        blockage = Math.Clamp(blockage, 0.0, 1.0);
        double dx = WorldMath.ToMetres(srcX - listener.X);
        double dy = WorldMath.ToMetres(srcY - listener.Y);
        double dz = WorldMath.ToMetres(srcZ - listener.Z);
        double distance = Math.Sqrt(dx * dx + dy * dy + dz * dz);

        // Bearing relative to facing. World convention matches the
        // existing world convention: 0 deg = +Y (ahead), clockwise positive.
        double bearing = Math.Atan2(dx, dy) * 180.0 / Math.PI;
        double relative = WorldMath.AngleDifference(listener.FacingDegrees, WorldMath.NormaliseAngle(bearing));
        // Equal-power-ish pan from the relative bearing; behind = same side, softer via cutoff below.
        double pan = Math.Sin(WorldMath.ToRadians(relative));

        // Inverse-distance gain, referenced to 1 m, floored so distant
        // ambience never goes literally silent in the mix.
        double gainDb = distance <= 1.0 ? 0.0 : -20.0 * Math.Log10(distance);
        gainDb = Math.Max(gainDb, -60.0) + MaxMuffleDb * blockage;

        double cutoff = MaxCutoffHz * Math.Pow(MinCutoffHz / MaxCutoffHz, blockage);
        // Sounds behind the head lose a little top end too (pinna cue, cheap version).
        if (Math.Abs(relative) > 90.0) cutoff = Math.Min(cutoff, 8000.0);

        return new SpatialResult(Math.Clamp(pan, -1.0, 1.0), gainDb, cutoff, distance);
    }
}
