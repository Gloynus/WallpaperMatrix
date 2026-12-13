using System.IO;
using System.Text.Json;
using WallpaperMatrix.Models;

namespace WallpaperMatrix.Services;

internal static class LegacyImport
{
    internal static void Initialize(string winter, string matrix)
    {
        if (File.Exists(PortableStorage.SettingsPath) || File.Exists(PortableStorage.PlaylistsPath))
            throw new IOException("В целевой папке уже есть настройки.");
        var result = Read(winter);
        Merge(result, matrix);
        result.StartWithWindows = false;
        result.WelcomeShown = false;
        result.ActivePresetId = "";
        ChristmasScenes.Initialize(OperatorDefaults.Create());
        foreach (var entry in result.ImagePlaylists.SelectMany(p => p.Entries))
        {
            if (Path.GetDirectoryName(entry.Path) == Path.Combine(Path.GetDirectoryName(winter)!, "Scenes"))
            {
                string local = Path.Combine(PortableStorage.DataDirectory, "Scenes", Path.GetFileName(entry.Path));
                if (File.Exists(local)) entry.Path = local;
            }
        }
        PlaylistCatalog.Replace(result, result.ImagePlaylists.ToList());
        MonitorSettingsSynchronizer.SynchronizePrimary(result, OutputDeviceCatalog.Capture(result));
        new PlaylistStore().SaveCatalog(result);
        new SettingsStore().Save(result);
        var check = Read(PortableStorage.SettingsPath);
        if (check.ImagePlaylists.Count != result.ImagePlaylists.Count || check.VisualMode != result.VisualMode)
            throw new IOException("Проверка переноса не пройдена.");
        DiagnosticLog.Write($"Импортированы плейлисты {check.ImagePlaylists.Count}, мониторы {check.MonitorProfiles.Count}.");
    }

    internal static AppSettings Read(string path)
    {
        var source = SettingsFileCodec.DeserializeSettings(File.ReadAllText(path));
        source.HasPersistedPlaylistState = true;
        source.Normalize();
        string catalog = Path.Combine(Path.GetDirectoryName(path)!, "Playlists.json");
        if (File.Exists(catalog))
        {
            using var document = JsonDocument.Parse(File.ReadAllText(catalog));
            if (!document.RootElement.TryGetProperty("Playlists", out _))
                throw new InvalidDataException("Не найден список плейлистов.");
            new PlaylistStore(catalog).LoadInto(source);
        }
        return source;
    }

    internal static void Merge(AppSettings draft, string path)
    {
        var source = Read(path);
        var lists = draft.ImagePlaylists.Select(p => p.Copy()).ToList();
        var ids = new Dictionary<string, string>();
        foreach (var original in source.ImagePlaylists)
        {
            var list = original.Copy();
            var existing = lists.Find(p => p.Id == list.Id);
            if (existing != null)
            {
                if (existing.Entries.Select(e => (e.Path,e.Enabled)).SequenceEqual(list.Entries.Select(e => (e.Path,e.Enabled))))
                {
                    ids[list.Id] = list.Id;
                    continue;
                }
                list.Id = Guid.NewGuid().ToString("N");
                list.Name += " (импорт)";
            }
            ids[original.Id] = list.Id;
            lists.Add(list);
        }
        PlaylistCatalog.Replace(draft, lists);
        void Transfer(AppSettings from, AppSettings to)
        {
            VisualProfiles.Remember(to, from);
            if (to.VisualMode == from.VisualMode)
            {
                Rendering.MonitorSettingsComposer.CopyFlow(from, to);
                to.ModeProfiles.Remove(from.VisualMode.ToString());
                to.ImageStability = from.ImageStability;
                to.ImageBrightness = from.ImageBrightness;
                to.ImageResistance = from.ImageResistance;
                to.ImageGlyphMatch = from.ImageGlyphMatch;
                to.ImageExpressiveness = from.ImageExpressiveness;
            }
            foreach (var item in from.PlaylistPresentations)
            {
                if (!ids.TryGetValue(item.PlaylistId, out var id)) continue;
                if (!to.PlaylistPresentations.Any(p => p.PlaylistId == id))
                    to.SetImagePlacement(id, item.Placement.Copy());
            }
        }
        Transfer(source, draft);
        foreach (var profile in draft.MonitorProfiles)
            Transfer(MonitorTopology.Find(source.MonitorProfiles, profile.MonitorId)?.Settings ?? source, profile.Settings);
    }
}
