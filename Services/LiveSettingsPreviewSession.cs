using WallpaperMatrix.Models;

namespace WallpaperMatrix.Services;

/// <summary>
/// Tracks the settings currently published to the running wallpaper while
/// the operator console owns a live preview. This state is intentionally
/// independent from the dirty state of the settings form.
/// </summary>
internal sealed class LiveSettingsPreviewSession
{
    private AppSettings? _publishedSettings;

    public void Synchronize(AppSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        _publishedSettings = settings.Copy();
    }

    public bool NeedsPublication(AppSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        return _publishedSettings is null
            || !AppSettingsComparer.Equivalent(
                settings,
                _publishedSettings);
    }

    public bool PublishIfChanged(
        AppSettings settings,
        Action<AppSettings>? publish)
    {
        ArgumentNullException.ThrowIfNull(settings);
        if (!NeedsPublication(settings))
            return false;

        publish?.Invoke(settings);
        Synchronize(settings);
        return true;
    }
}
