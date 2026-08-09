using WallpaperMatrix.Models;

namespace WallpaperMatrix.Services;

internal enum DatabaseImageUpdateAction
{
    None,
    Load,
    Reprocess,
    Clear
}

/// <summary>
/// Defines the boundary between a database configuration change and the
/// independent image clock. Selecting another playlist or editing its rows
/// changes the source of the next scheduled image; it never advances the
/// clock or replaces the image currently visible in the stream.
/// </summary>
internal static class DatabasePlaylistUpdatePolicy
{
    public static DatabaseImageUpdateAction Evaluate(
        AppSettings previous,
        AppSettings next,
        bool targetChanged = false,
        bool forceReload = false)
    {
        ArgumentNullException.ThrowIfNull(previous);
        ArgumentNullException.ThrowIfNull(next);

        if (!next.ImageMode)
            return previous.ImageMode
                ? DatabaseImageUpdateAction.Clear
                : DatabaseImageUpdateAction.None;
        if (forceReload || !previous.ImageMode)
            return DatabaseImageUpdateAction.Load;

        bool samePlaylist = string.Equals(
            previous.ActiveImagePlaylistId,
            next.ActiveImagePlaylistId,
            StringComparison.OrdinalIgnoreCase);
        bool activePlacementChanged = samePlaylist
            && !previous.ActiveImagePlacement().Equivalent(
                next.ActiveImagePlacement());
        return targetChanged
               || activePlacementChanged
               || !AppSettingsComparer.ImagePreparationEquivalent(
                   previous,
                   next)
            ? DatabaseImageUpdateAction.Reprocess
            : DatabaseImageUpdateAction.None;
    }
}
