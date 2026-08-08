using System.IO;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using WallpaperMatrix.Models;

namespace WallpaperMatrix.Services;

public sealed class PlaylistStore
{
    private sealed class PlaylistDocument
    {
        public int FormatVersion { get; set; } = 6;
        public List<PlaylistRecord> Playlists { get; set; } = [];
        // Read-only migration fields. Format 6 stores catalog rows only.
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? ActivePlaylistId { get; set; }
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public List<PlaylistPresentation>? Presentations { get; set; }
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public List<MonitorPlaylistDocument>? MonitorPlaylists { get; set; }
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public List<MonitorPlaylistSelectionDocument>? MonitorSelections { get; set; }
    }

    private sealed class PlaylistRecord
    {
        public string Id { get; set; } = "";
        public string Name { get; set; } = "";
        public List<ImagePlaylistEntry> Entries { get; set; } = [];
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public ImagePlacement? Placement { get; set; }

        public ImagePlaylist ToPlaylist() => new()
        {
            Id = Id,
            Name = Name,
            Entries = (Entries ?? [])
                .Select(entry => entry.Copy())
                .ToList(),
            // Placement belongs to applied database settings since format 6.
            Placement = new ImagePlacement()
        };

        public static PlaylistRecord FromPlaylist(
            ImagePlaylist playlist) => new()
        {
            Id = playlist.Id,
            Name = playlist.Name,
            Entries = playlist.Entries
                .Select(entry => entry.Copy())
                .ToList()
        };
    }

    private sealed class MonitorPlaylistDocument
    {
        public string MonitorId { get; set; } = "";
        public string ActivePlaylistId { get; set; } = "";
        public List<PlaylistRecord> Playlists { get; set; } = [];
    }

    private sealed class MonitorPlaylistSelectionDocument
    {
        public string MonitorId { get; set; } = "";
        public string ActivePlaylistId { get; set; } = "";
        public List<PlaylistPresentation> Presentations { get; set; } = [];
    }

    private readonly string _playlistsPath;

    public PlaylistStore()
        : this(PortableStorage.PlaylistsPath)
    {
    }

    internal PlaylistStore(string playlistsPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(playlistsPath);
        _playlistsPath = Path.GetFullPath(playlistsPath);
    }

    public string FileVersion()
    {
        try
        {
            if (!File.Exists(_playlistsPath))
                return "missing";
            using FileStream stream = new(
                _playlistsPath,
                FileMode.Open,
                FileAccess.Read,
                FileShare.ReadWrite | FileShare.Delete);
            return Convert.ToHexString(SHA256.HashData(stream));
        }
        catch
        {
            return "unavailable";
        }
    }

    public void LoadInto(AppSettings settings)
    {
        try
        {
            if (!File.Exists(_playlistsPath))
            {
                settings.Normalize();
                SaveCatalog(settings);
                return;
            }

            PlaylistDocument document =
                JsonSerializer.Deserialize<PlaylistDocument>(
                    File.ReadAllText(_playlistsPath),
                    SettingsFileCodec.JsonOptions)
                ?? new PlaylistDocument();
            List<PlaylistRecord> primaryRecords = document.Playlists ?? [];
            List<PlaylistRecord> legacyRecords =
                (document.MonitorPlaylists ?? [])
                    .SelectMany(monitor => monitor.Playlists ?? [])
                    .ToList();
            if (document.FormatVersion < 4)
            {
                ImagePlacement migrated =
                    ImagePlacement.FromLegacy(settings.ImageFit);
                foreach (PlaylistRecord record in
                         primaryRecords.Concat(legacyRecords))
                {
                    record.Placement = migrated.Copy();
                }
            }

            bool settingsOwnPlaylistState =
                settings.HasPersistedPlaylistState;
            string rootSelection = settings.ActiveImagePlaylistId;
            Dictionary<string, string> monitorSelectionsBeforeLoad =
                settings.MonitorProfiles.ToDictionary(
                    profile => profile.MonitorId,
                    profile => profile.Settings.ActiveImagePlaylistId,
                    StringComparer.OrdinalIgnoreCase);
            settings.ImagePlaylists = MergeCatalogs(
                primaryRecords,
                legacyRecords);
            if (settings.ImagePlaylists.Count == 0)
                settings.ImagePlaylists.Add(new ImagePlaylist());

            settings.ActiveImagePlaylistId = ResolvePlaylistId(
                settings.ImagePlaylists,
                rootSelection,
                settings.OperatorPlaylistId,
                settings.OperatorPlaylistName,
                document.ActivePlaylistId);
            if (!settingsOwnPlaylistState)
            {
                settings.PlaylistPresentations =
                    (document.Presentations ?? [])
                        .Select(presentation => presentation.Copy())
                        .ToList();
            }
            IReadOnlyList<MonitorPlaylistSelectionDocument> selections =
                document.MonitorSelections ?? [];
            foreach (MonitorProfile profile in settings.MonitorProfiles)
            {
                string monitorId = profile.MonitorId;
                // A selection can only be normalized against the real shared
                // catalog. On the first load each nested settings object still
                // contains its constructor placeholder; assigning the selected
                // id before the catalog would make Normalize replace it with
                // the primary selection.
                profile.Settings.ImagePlaylists = settings.ImagePlaylists
                    .Select(playlist => playlist.Copy())
                    .ToList();
                MonitorPlaylistSelectionDocument? legacySelection = selections
                    .FirstOrDefault(selection => string.Equals(
                        selection.MonitorId,
                        monitorId,
                        StringComparison.OrdinalIgnoreCase));
                string? legacyActiveId = legacySelection?.ActivePlaylistId
                    ?? (document.MonitorPlaylists ?? [])
                        .FirstOrDefault(selection => string.Equals(
                            selection.MonitorId,
                            monitorId,
                            StringComparison.OrdinalIgnoreCase))
                        ?.ActivePlaylistId;
                monitorSelectionsBeforeLoad.TryGetValue(
                    monitorId,
                    out string? currentSelection);
                profile.Settings.ActiveImagePlaylistId = ResolvePlaylistId(
                    settings.ImagePlaylists,
                    currentSelection,
                    profile.Settings.OperatorPlaylistId,
                    profile.Settings.OperatorPlaylistName,
                    legacyActiveId ?? settings.ActiveImagePlaylistId);
                if (!settingsOwnPlaylistState)
                {
                    profile.Settings.PlaylistPresentations =
                        (legacySelection?.Presentations ?? [])
                            .Select(presentation => presentation.Copy())
                            .ToList();
                }
            }

            if (!settingsOwnPlaylistState)
            {
                ApplyLegacyPlacements(
                    settings,
                    primaryRecords.Concat(legacyRecords));
            }
            settings.HasPersistedPlaylistState = true;
            settings.Normalize();
        }
        catch (Exception exception)
        {
            DiagnosticLog.Write(
                "Файл плейлистов повреждён или недоступен; "
                + "создан пустой операторский плейлист.",
                exception);
            settings.ImagePlaylists = [new ImagePlaylist()];
            settings.ActiveImagePlaylistId = settings.ImagePlaylists[0].Id;
            settings.Normalize();
        }
    }

    public void SaveCatalog(AppSettings settings)
    {
        try
        {
            AppSettings normalized = settings.Copy();
            normalized.Normalize();
            PlaylistDocument document = new()
            {
                Playlists = normalized.ImagePlaylists
                    .Select(PlaylistRecord.FromPlaylist)
                    .ToList()
            };
            AtomicFile.WriteAllText(
                _playlistsPath,
                JsonSerializer.Serialize(
                    document,
                    SettingsFileCodec.JsonOptions));
        }
        catch (Exception exception)
        {
            DiagnosticLog.Write(
                "Не удалось атомарно сохранить файл плейлистов.",
                exception);
        }
    }

    private static List<ImagePlaylist> MergeCatalogs(
        IEnumerable<PlaylistRecord> primary,
        IEnumerable<PlaylistRecord> legacy)
    {
        HashSet<string> ids = new(StringComparer.OrdinalIgnoreCase);
        return primary
            .Concat(legacy)
            .Where(record => record is not null)
            .Select(record => record.ToPlaylist())
            .Where(playlist =>
            {
                playlist.Normalize();
                return ids.Add(playlist.Id);
            })
            .ToList();
    }

    private static string ResolvePlaylistId(
        IReadOnlyList<ImagePlaylist> playlists,
        string? currentId,
        string? operatorId,
        string? operatorName,
        string? legacyId)
    {
        ImagePlaylist? selected = FindById(playlists, currentId)
            ?? FindById(playlists, operatorId)
            ?? playlists.FirstOrDefault(playlist => string.Equals(
                playlist.Name.Trim(),
                operatorName?.Trim(),
                StringComparison.CurrentCultureIgnoreCase))
            ?? FindById(playlists, legacyId)
            ?? playlists.First();
        return selected.Id;
    }

    private static ImagePlaylist? FindById(
        IEnumerable<ImagePlaylist> playlists,
        string? id) =>
        string.IsNullOrWhiteSpace(id)
            ? null
            : playlists.FirstOrDefault(playlist => string.Equals(
                playlist.Id,
                id,
                StringComparison.OrdinalIgnoreCase));

    private static void ApplyLegacyPlacements(
        AppSettings settings,
        IEnumerable<PlaylistRecord> records)
    {
        Dictionary<string, ImagePlacement> placements = records
            .Where(record => record.Placement is not null)
            .GroupBy(record => record.Id, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(
                group => group.Key,
                group => group.First().Placement!.Copy(),
                StringComparer.OrdinalIgnoreCase);
        ApplyLegacyPlacements(settings, placements);
        foreach (MonitorProfile profile in settings.MonitorProfiles)
            ApplyLegacyPlacements(profile.Settings, placements);
    }

    private static void ApplyLegacyPlacements(
        AppSettings settings,
        IReadOnlyDictionary<string, ImagePlacement> placements)
    {
        foreach ((string playlistId, ImagePlacement placement) in placements)
        {
            if (settings.PlaylistPresentations.Any(presentation =>
                    string.Equals(
                        presentation.PlaylistId,
                        playlistId,
                        StringComparison.OrdinalIgnoreCase))
                || placement.Equivalent(new ImagePlacement()))
            {
                continue;
            }
            settings.PlaylistPresentations.Add(new PlaylistPresentation
            {
                PlaylistId = playlistId,
                Placement = placement.Copy()
            });
        }
    }
}
