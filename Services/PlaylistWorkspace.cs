using WallpaperMatrix.Models;

namespace WallpaperMatrix.Services;

/// <summary>
/// Transfers only the operator-owned playlist catalog. Database activation,
/// selection and presentation remain ordinary applied settings.
/// </summary>
internal static class PlaylistWorkspace
{
    public static void CopyCatalogTo(
        AppSettings target,
        AppSettings source)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(source);

        target.ImagePlaylists = source.ImagePlaylists
            .Select(playlist => playlist.Copy())
            .ToList();
        target.Normalize();
    }
}
