namespace WallpaperMatrix.Models;

// Kept as a single source of the immutable first-run profile for callers that
// need to compare or reset one field. The UI deliberately exposes no global
// reset operation.
public static class OperatorDefaults
{
    public const string ChristmasPlaylistId = "christmas";
    public const string OrnamentFont = "Рождественские узоры";

    public static AppSettings Create()
    {
        ImagePlaylist playlist = new() { Id = ChristmasPlaylistId, Name = "Сочельник" };
        AppSettings settings = new()
        {
            HasPersistedPlaylistState = true,
            SettingsVersion = 37,
            SpeedMin = 0.12,
            SpeedMax = 0.32,
            Density = 0.96,
            FontSize = 12,
            GlyphStretch = -10,
            GlyphWeight = 0,
            SignalHue = 164,
            SignalBrightness = SignalColorModel.DefaultBrightness,
            BackgroundHue = 213,
            BackgroundBrightness = 0.085,
            TrailLengthMin = 0.10,
            TrailLengthMax = 0.38,
            MemoryDurationMin = 0.4,
            MemoryDurationMax = 1.10,
            SignalStrengthMin = 0.19,
            SignalStrengthMax = 0.68,
            SignalGlowKeys = 0.30,
            SignalGlowPriority = 1.0,
            HeadBrightness = 0.60,
            HeadGlow = 1.0,
            HeadImpulseDecay = 0.06,
            HeadImpulseProbability = 0.50,
            HeadWeight = 0.50,
            InterceptionRate = 0.32,
            StreamLifetimeMin = 1.0,
            StreamLifetimeMax = 1.0,
            SpeedCurve = CenteredCurve(),
            TrailLengthCurve = LongCurve(),
            SignalCurve = LongCurve(),
            StreamFilterCurve = FlowCurveProfiles.DefaultSoftFilter(),
            MemoryCurve = CenteredCurve(),
            SpeedCurveAdjustment = new CurveAdjustment(),
            TrailLengthCurveAdjustment = new CurveAdjustment(),
            SignalCurveAdjustment = new CurveAdjustment(),
            StreamFilterCurveAdjustment = new CurveAdjustment(),
            MemoryCurveAdjustment = new CurveAdjustment(),
            FramesPerSecond = 24,
            FontFamily = OrnamentFont,
            ImageMode = true,
            ImagePlaylists = [playlist],
            ActiveImagePlaylistId = playlist.Id,
            ImageFolder = "",
            ImageDurationSeconds = 24,
            ImageFit = "Fill",
            ImageExpressiveness = 0.90,
            ImageGlyphMatch = 0.78,
            ImageStability = 1.0,
            ImageResistance = 0.30,
            ImageBrightness = 1.12,
            ImagePreparationMode = "Custom",
            ImageLocalContrast = 0.50,
            ImageDetailStrength = 0.60,
            ImageEdgeStrength = 0.50,
            ImageShadowBalance = 1.0,
            ImagePaletteAdaptation = 0.10,
            ImageToneCalmness = 0.04,
            ImageStructureMode = "Tonal",
            StartWithWindows = false,
            PauseDuringFullscreenApps = true,
            AttackSystemEnabled = false,
            AttackIdleMinutes = 10,
            AttackTransitionSeconds = 30,
            VirtualMonitorEnabled = false,
            VirtualOutputWidth = 1920,
            VirtualOutputHeight = 1080,
            VirtualMonitorOffsetX = null,
            VirtualMonitorOffsetY = null,
            VirtualMonitorDock = "Right",
            WelcomeShown = false
        };
        settings.SetImagePlacement(playlist.Id, new ImagePlacement { FillHorizontal = false, FillVertical = false });
        settings.Normalize();
        return settings;
    }

    private static List<CurvePoint> CenteredCurve() =>
    [
        new(0, 0),
        new(0.125, 0.2420052252568245),
        new(0.25, 0.3984684504554705),
        new(0.375, 0.4793826888941735),
        new(0.5, 0.5),
        new(0.625, 0.5206173111058264),
        new(0.75, 0.6015315495445295),
        new(0.875, 0.7579947747431754),
        new(1, 1)
    ];

    private static List<CurvePoint> LongCurve() =>
    [
        new(0, 0),
        new(0.125, 0.21365252707221516),
        new(0.25, 0.40418658941004315),
        new(0.375, 0.5708747877710478),
        new(0.5, 0.7128254112507413),
        new(0.625, 0.8288975288425359),
        new(0.75, 0.9175307555766941),
        new(0.875, 0.976316928648275),
        new(1, 1)
    ];
}
