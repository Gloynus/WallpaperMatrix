namespace WallpaperMatrix.Models;

/// <summary>
/// Keeps image playlists as one application-wide catalog. Monitor profiles
/// retain only operator-owned selection and presentation overrides, so
/// isolated databases can differ without duplicating rows, paths, or
/// availability state.
/// </summary>
internal static class PlaylistCatalog
{
    public static void Replace(
        AppSettings settings,
        IEnumerable<ImagePlaylist> playlists)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(playlists);

        HashSet<string> ids = new(StringComparer.OrdinalIgnoreCase);
        settings.ImagePlaylists = playlists
            .Where(playlist => playlist is not null)
            .Select(playlist => playlist.Copy())
            .Where(playlist =>
            {
                playlist.Normalize();
                return ids.Add(playlist.Id);
            })
            .Take(64)
            .ToList();
        if (settings.ImagePlaylists.Count == 0)
            settings.ImagePlaylists.Add(new ImagePlaylist());

        Synchronize(settings, prunePresentations: true);
    }

    public static void Synchronize(
        AppSettings settings,
        bool prunePresentations = false)
    {
        ArgumentNullException.ThrowIfNull(settings);

        settings.ImagePlaylists ??= [];
        settings.PlaylistPresentations ??= [];
        IReadOnlyList<ImagePlaylist> catalog = settings.ImagePlaylists;
        if (catalog.Count == 0)
            return;
        Dictionary<string, ImagePlaylist> playlistsById = catalog
            .ToDictionary(
                playlist => playlist.Id,
                StringComparer.OrdinalIgnoreCase);
        if (!playlistsById.ContainsKey(settings.ActiveImagePlaylistId))
            settings.ActiveImagePlaylistId = catalog[0].Id;
        if (prunePresentations)
            PrunePresentations(settings, playlistsById);
        settings.MonitorProfiles ??= [];
        foreach (MonitorProfile profile in settings.MonitorProfiles.Where(
                     profile => profile is not null))
        {
            profile.Settings ??= new AppSettings();
            AppSettings monitorSettings = profile.Settings;
            monitorSettings.PlaylistPresentations ??= [];
            monitorSettings.ImagePlaylists = catalog
                .Select(playlist => playlist.Copy())
                .ToList();
            if (prunePresentations)
                PrunePresentations(monitorSettings, playlistsById);
            if (!catalog.Any(playlist => string.Equals(
                    playlist.Id,
                    monitorSettings.ActiveImagePlaylistId,
                    StringComparison.OrdinalIgnoreCase)))
            {
                monitorSettings.ActiveImagePlaylistId =
                    settings.ActiveImagePlaylistId;
            }
        }
    }

    private static void PrunePresentations(
        AppSettings settings,
        IReadOnlyDictionary<string, ImagePlaylist> playlistsById)
    {
        settings.PlaylistPresentations.RemoveAll(presentation =>
            !playlistsById.ContainsKey(presentation.PlaylistId)
            || presentation.Placement.Equivalent(new ImagePlacement()));
    }
}
