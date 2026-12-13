using System.Text.Json;
using WallpaperMatrix.Rendering;

namespace WallpaperMatrix.Models;

internal static class VisualProfiles
{
    // Only the active mode is edited. Inactive modes never own a playlist,
    // a display route, an operator ID or another copy of mode history.
    private static void Apply(AppSettings source, AppSettings target)
    {
        MonitorSettingsComposer.CopyFlow(source, target);
        target.ImageExpressiveness = source.ImageExpressiveness;
        target.ImageGlyphMatch = source.ImageGlyphMatch;
        target.ImageStability = source.ImageStability;
        target.ImageResistance = source.ImageResistance;
        target.ImageBrightness = source.ImageBrightness;
    }

    public static void Remember(AppSettings target, AppSettings source)
    {
        var snapshot = new AppSettings();
        Apply(source, snapshot);
        target.ModeProfiles[source.VisualMode.ToString()] = JsonSerializer.Serialize(snapshot);
    }

    public static void Switch(AppSettings target, int mode)
    {
        if (target.VisualMode == mode) return;
        Remember(target, target);
        AppSettings? next = null;
        if (target.ModeProfiles.Remove(mode.ToString(), out var saved))
        {
            try { next = JsonSerializer.Deserialize<AppSettings>(saved); next?.Normalize(); }
            catch (JsonException) { next = null; }
        }
        if (next?.VisualMode != mode)
            next = mode switch { 0 => MatrixDefaults.Create(), 1 => OperatorDefaults.Create(),
                _ => BuiltInPresetCatalog.CreateSnowfall().Template };
        Apply(next, target);
    }
}
