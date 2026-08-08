using WallpaperMatrix.Models;

namespace WallpaperMatrix.Services;

/// <summary>
/// Transfers the complete operator-owned playlist state without copying
/// unrelated visual settings. The catalog is global; activation, selection
/// and presentation belong to individual database channels.
/// </summary>
internal static class PlaylistWorkspace
{
    public static void CommitTo(AppSettings target, AppSettings source) =>
        CopyTo(target, source, includeDatabaseActivation: true);

    public static void RefreshFrom(AppSettings target, AppSettings source) =>
        CopyTo(target, source, includeDatabaseActivation: false);

    private static void CopyTo(
        AppSettings target,
        AppSettings source,
        bool includeDatabaseActivation)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(source);

        if (includeDatabaseActivation)
            target.ImageMode = source.ImageMode;
        target.ImagePlaylists = source.ImagePlaylists
            .Select(playlist => playlist.Copy())
            .ToList();
        target.ActiveImagePlaylistId = source.ActiveImagePlaylistId;
        target.PlaylistPresentations = source.PlaylistPresentations
            .Select(presentation => presentation.Copy())
            .ToList();

        foreach (MonitorProfile sourceProfile in source.MonitorProfiles)
        {
            MonitorProfile? targetProfile = MonitorTopology.Find(
                target.MonitorProfiles,
                sourceProfile.MonitorId);
            if (targetProfile is null)
                continue;

            if (includeDatabaseActivation)
            {
                targetProfile.Settings.ImageMode =
                    sourceProfile.Settings.ImageMode;
            }
            targetProfile.Settings.ActiveImagePlaylistId =
                sourceProfile.Settings.ActiveImagePlaylistId;
            targetProfile.Settings.PlaylistPresentations =
                sourceProfile.Settings.PlaylistPresentations
                    .Select(presentation => presentation.Copy())
                    .ToList();
        }

        target.Normalize();
    }
}
