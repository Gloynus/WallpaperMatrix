using WallpaperMatrix.Models;

namespace WallpaperMatrix.Rendering;

internal sealed partial class MatrixSceneRenderer
{
    private sealed class Flake
    {
        public double X, Y, Depth, Phase, Spin, Angle, Speed, Size, Brightness, Limit;
        public double Memory, Glow, Pulse, LandAfter, ReleasedAt = double.NegativeInfinity;
        public double HeldSince, RefreshedAt, ReleaseAt = double.PositiveInfinity;
        public float DepartureLight, DepartureHalo;
        public Flake Copy() => (Flake)MemberwiseClone();
        public long Id;
        public AttackImageLayerRenderer? Window;
        public uint Seed;
        public int Glyph, LastCell = -1;
    }

    private readonly List<Flake> _snow = [];
    // Every particle is either flying or attached to one cell. The emitter
    // has no access to the mask, vacant cells or release schedule.
    private readonly Dictionary<int, Flake> _held = [];
    private readonly List<int> _departures = [];
    private readonly List<Flake> _launched = [];
    private long _lastCopiedId;
    private readonly List<AttackImageLayerRenderer> _snowWindows = [];
    private readonly record struct SnowMark(GlyphInstance Pose, double Time, float Duration);
    private SnowMark[] _frost = [];
    private double _airBudget;

    private void ResetSnow()
    {
        _snow.Clear();
        _held.Clear();
        _launched.Clear();
        _lastCopiedId = _flowSource?._nextStreamId ?? 0;
        _airBudget = 0;
        _frost = _settings.Snowfall ? new SnowMark[_imageLevels.Length] : [];
        ClearImageOverlay();
    }

    private static double Range(double min, double max, double[] curve, double sample) =>
        min + (max - min) * FlowCurveMath.SampleLookup(curve, sample);

    private Flake Launch()
    {
        var s = _settings;
        double depth = _random.NextDouble();
        // A single depth percentile drives size and light. Decorrelate speed
        // slightly, so that neighbouring crystals can pass one another.
        double z = depth * depth;
        double volume = Range(s.TrailLengthMin, s.TrailLengthMax, _lengthDistributionLookup, z);
        double speed = Range(s.SpeedMin, s.SpeedMax, _speedDistributionLookup,
            0.65 * z + 0.35 * _random.NextDouble());
        double strength = Range(s.SignalStrengthMin, s.SignalStrengthMax, _signalDistributionLookup, z);
        double lifetime = Range(s.StreamLifetimeMin, s.StreamLifetimeMax,
            _filterDistributionLookup, _random.NextDouble());
        double memory = Range(s.MemoryDurationMin, s.MemoryDurationMax,
            _memoryDistributionLookup, _random.NextDouble());
        double size = 0.22 + 4.8 * volume * (0.50 + volume);
        var f = new Flake
        {
            Seed = (uint)_random.Next(), Id = ++_nextStreamId,
            X = _random.NextDouble() * _width, Y = -1.35 * size * _cellHeight,
            Depth = z, Size = size, Speed = speed, Limit = lifetime,
            Brightness = strength * (0.58 + 0.84 * z),
            Phase = _random.NextDouble() * Math.Tau, Angle = _random.NextDouble() * Math.Tau,
            Spin = (_random.NextDouble() - 0.5) * 1.65,
            Glow = _random.NextDouble() < s.SignalGlowKeys ? s.SignalGlowPriority : 0,
            Memory = Math.Max(0.1, memory * size * 1.65),
            Pulse = _random.NextDouble() < s.HeadImpulseProbability
                ? (0.045 + 1.7 * s.HeadImpulseDecay) * Math.Sqrt(size) : 0,
            Glyph = _random.Next(4, 20)
        };
        // Different depths of interception keep upper contours permeable.
        f.LandAfter = Math.Pow(UnitHash(Hash(f.Seed, 41, 97)), 2.3) * _height * 0.81;
        return f;
    }

    private bool SnowSurface(int index, out byte tone, out AttackImageLayerRenderer? window)
    {
        foreach (var layer in _snowWindows)
        {
            if (!layer.TryWindowTone(index, out tone)) continue;
            window = layer;
            return true;
        }
        window = null;
        tone = 0;
        if (!HasImageInfluenceAt(index)) return false;
        tone = _imageMask![index];
        return true;
    }

    private void ReleasePattern(AttackImageLayerRenderer? window = null)
    {
        // Playlist changes cannot dislodge the interface before capture ends.
        foreach (var f in _held.Values)
        {
            if (f.Window != window) continue;
            f.Window = null;
            double delay = 0.6 * f.X / _width + 1.2 * UnitHash(Hash(f.Seed, 81, 19));
            f.ReleaseAt = Math.Min(f.ReleaseAt, _simulationTime +
                Math.Min(1, _settings.ImageDurationSeconds / 6) * delay);
        }
    }

    private void AdvanceHeld(double dt)
    {
        _departures.Clear();
        foreach (var (i, f) in _held)
        {
            double lifetime = _settings.ImageDurationSeconds * _settings.ImageStability;
            if (_simulationTime >= Math.Min(f.ReleaseAt, f.HeldSince + lifetime))
            {
                _departures.Add(i);
                continue;
            }
            // A passing particle adds light without resetting the hold timer.
            double age = _simulationTime - f.RefreshedAt;
            double target = _imageInitialLevels[i] * (0.74 + 0.26 * Math.Exp(-age / (0.5 + f.Memory)));
            _imageLevels[i] += (float)((target - _imageLevels[i]) * (1 - Math.Exp(-dt * 10)));
        }
        foreach (int i in _departures)
        {
            Flake f = _held[i];
            _held.Remove(i);
            var hit = _frost[i];
            var last = Frost(hit.Pose, _imageLevels[i] / PaletteLevels,
                _simulationTime - hit.Time, hit.Duration, _settings.HeadGlow);
            f.DepartureLight = last.Level;
            f.DepartureHalo = last.Halo;
            f.ReleasedAt = _simulationTime;
            f.LandAfter = f.Y + _cellHeight * (2 + 3 * f.Depth);
            ClearImageCell(i);
            _snow.Add(f);
        }
    }

    private bool CatchSnow(Flake f, int index)
    {
        if (!SnowSurface(index, out byte value, out var window)
            || (window != null && !window.Accepts(f.Id))) return false;
        if (_held.TryGetValue(index, out var existing))
        {
            if (double.IsPositiveInfinity(existing.ReleaseAt))
                existing.RefreshedAt = _simulationTime;
            return false;
        }
        if (f.Y < f.LandAfter || _simulationTime - f.ReleasedAt < 0.35
            || (f.Limit < 1 && f.Y >= f.Limit * _height - _cellHeight)) return false;
        var tone = ResolveImageCell(value, index % _columns, index / _columns, f.Seed,
            f.Memory, f.Id, _settings, _imageGlyphDensities, _columns, _rows);
        if (tone.Level <= 0) return false;
        double match = tone.Glyph == f.Glyph ? 1 : 1 - 0.23 * _settings.ImageGlyphMatch;
        double chance = (0.24 + 0.72 * _settings.InterceptionRate) * match
            * Math.Min(1, f.Size / 0.85) * (0.55 + 0.65 * tone.Level / PaletteLevels);
        if (UnitHash(Hash(f.Seed, (uint)index, 53)) >= chance) return false;
        f.HeldSince = f.RefreshedAt = _simulationTime;
        f.ReleaseAt = double.PositiveInfinity;
        _held.Add(index, f);
        f.Window = window;
        StoreImageCell(index, tone);
        _frost[index] = new SnowMark(Airborne(f), _simulationTime, (float)f.Pulse);
        return true;
    }

    private void AdvanceSnow(double dt)
    {
        if (dt <= 0) return;
        _simulationTime += dt;
        AdvanceHeld(dt);
        MoveSnow(_snow, dt);
        _launched.Clear();
        if (_flowSource is not null)
        {
            // Different projections share births, but can hold different flakes.
            foreach (Flake flake in _flowSource._launched)
            {
                if (flake.Id <= _lastCopiedId) continue;
                _snow.Add(flake.Copy());
                _lastCopiedId = flake.Id;
            }
            return;
        }
        double speed = _settings.SpeedMin + (_settings.SpeedMax - _settings.SpeedMin)
            * _averageSpeedDistribution;
        double population = Math.Min(6000, _settings.Density * _columns * 6.5);
        _airBudget += population * speed * dt;
        while (_airBudget >= 1)
        {
            var f = Launch();
            _snow.Add(f);
            _launched.Add(f);
            _airBudget--;
        }
    }

    private void MoveSnow(List<Flake> flakes, double dt)
    {
        double gust = 0.22 * Math.Sin(_simulationTime * 0.57)
                    + 0.14 * Math.Sin(_simulationTime * 0.94 + 0.8);
        int keep = 0;
        for (int i = 0; i < flakes.Count; i++)
        {
            Flake f = flakes[i];
            double phase = _simulationTime * (0.9 + f.Depth) + f.Phase;
            double lift = Math.Clamp((_simulationTime - f.ReleasedAt) / 0.45, 0, 1);
            double distance = dt * f.Speed * _height * lift;
            // Even at the maximum manual speed the first visible frame
            // crosses the top before any contact can occur.
            if (f.Y < 0 && distance * 1.04 >= -f.Y)
                distance = Math.Min(distance, -f.Y + 0.1 * _cellHeight);
            double dy = distance * (0.96 + 0.08 * Math.Cos(phase));
            double dx = distance * (gust + 0.37 * Math.Sin(phase));
            double turn = dt * lift * (f.Spin + 0.32 * Math.Sin(phase));
            bool caught = false;
            int steps = Math.Max(1, (int)Math.Ceiling(2 * Math.Max(
                Math.Abs(dx) / _cellWidth, dy / _cellHeight)));
            for (int j = 0; j < steps; j++)
            {
                f.X += dx / steps;
                f.Y += dy / steps;
                f.Angle += turn / steps;
                if (f.Brightness <= 0 || f.X < 0 || f.X >= _width || f.Y < 0 || f.Y >= f.Limit * _height)
                    continue;
                int index = (int)(f.Y / _cellHeight) * _columns + (int)(f.X / _cellWidth);
                if (index == f.LastCell) continue;
                f.LastCell = index;
                if (!CatchSnow(f, index)) continue;
                caught = true;
                break;
            }
            if (caught) continue;
            if (f.Y < f.Limit * _height + 1.35 * f.Size * _cellHeight)
                flakes[keep++] = f;
        }
        flakes.RemoveRange(keep, flakes.Count - keep);
    }

    private GlyphInstance Airborne(Flake f)
    {
        double light = f.Brightness;
        if (f.Limit < 1)
            light *= Math.Clamp((f.Limit * _height - f.Y) / (2 * _cellHeight), 0, 1);
        if (f.X >= 0 && f.X < _width && f.Y >= 0 && f.Y < _height)
        {
            int i = (int)(f.Y / _cellHeight) * _columns + (int)(f.X / _cellWidth);
            if (SnowSurface(i, out byte value, out _))
                light *= 1 - 0.8 * _settings.ImageResistance * (1 - value / 255.0);
        }
        double blend = Math.Clamp((_simulationTime - f.ReleasedAt) / 0.65, 0, 1);
        light = f.DepartureLight + (light - f.DepartureLight) * blend;
        return new GlyphInstance(0, 0, f.Glyph, light, 2, f.Angle, f.Size, f.Id)
        {
            Column = (float)(f.X / _cellWidth - 0.5),
            Row = (float)(f.Y / _cellHeight - 0.5),
            Halo = (float)(f.DepartureHalo + (f.Glow - f.DepartureHalo) * blend)
        };
    }

    private static GlyphInstance Frost(GlyphInstance contact, float level, double age, double pulseDuration, double headGlow)
    {
        float blend = (float)Math.Clamp(age / 0.28, 0, 1);
        blend *= blend * (3 - 2 * blend);
        contact.Style = 6;
        contact.Level += (level - contact.Level) * blend;
        contact.Halo += 1.55f * level * blend;
        contact.Pulse = pulseDuration <= 0 ? 0 :
            (float)(Math.Min(1, age / 0.05) * HeadImpulseModel.Emphasis(age, 0, pulseDuration));
        contact.Halo += (float)headGlow * contact.Pulse;
        return contact;
    }

    private void PublishSnow(ref int count)
    {
        if (_instances.Length < count + _snow.Count)
            Array.Resize(ref _instances, _imageLevels.Length + _snow.Count + 64);
        foreach (Flake f in _snow)
            _instances[count++] = Airborne(f);
    }
}
