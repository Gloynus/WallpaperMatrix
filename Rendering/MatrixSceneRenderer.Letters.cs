namespace WallpaperMatrix.Rendering;

internal sealed partial class MatrixSceneRenderer
{
    private readonly List<(GlyphInstance Letter, float Speed)> _loose = [];

    private void AdvanceLetters(double dt)
    {
        if (dt <= 0) return;
        int n = 0;
        for (int j = 0; j < _loose.Count; j++)
        {
            var (letter, speed) = _loose[j];
            letter.Row += (float)dt * speed;
            if (letter.Row < _rows + 1) _loose[n++] = (letter, speed);
        }
        _loose.RemoveRange(n, _loose.Count - n);
        for (int i = 0; i < _imageLevels.Length; i++)
        {
            if (_imageLevels[i] <= 0 || (_imageHoldSeconds[i] -= (float)dt) > 0) continue;
            var id = _imageStreamIds[i];
            var speed = Range(_settings.SpeedMin, _settings.SpeedMax, _speedDistributionLookup,
                UnitHash(Hash((uint)i, (uint)id, 713))) * _rows;
            _loose.Add((new GlyphInstance(i % _columns, i / _columns, _imageGlyphs[i],
                _imageLevels[i] / PaletteLevels, _imageStyles[i], 0, 0, id), (float)speed));
            ClearImageCell(i);
            if (_trailStreamIds[i] == id) ClearTrailCell(i);
        }
    }

    private void PublishLetters(ref int count)
    {
        if (_instances.Length < count + _loose.Count)
            Array.Resize(ref _instances, _imageLevels.Length + _loose.Count + 128);
        foreach (var item in _loose) _instances[count++] = item.Letter;
    }
}
