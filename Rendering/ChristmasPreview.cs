using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using WallpaperMatrix.Models;
using WallpaperMatrix.Services;

namespace WallpaperMatrix.Rendering;

// Deterministic recording through the same GPU pipeline with a WARP device.
// No desktop window, tray icon, autostart, or change to the user's playlists.
internal static class ChristmasPreview
{
    internal static void ValidateProfile()
    {
        AppSettings profile = OperatorDefaults.Create();
        if (!profile.ImageMode || profile.FontFamily != OperatorDefaults.OrnamentFont)
            throw new InvalidDataException("Сбой начального профиля.");
        var monitors = OutputDeviceCatalog.Capture(profile);
        MonitorTopology.EnsureProfiles(profile, monitors);
        profile = SettingsFileCodec.DeserializeSettings(SettingsFileCodec.SerializeCurrentSettings(profile));
        var catalog = OperatorDefaults.Create().ImagePlaylists;
        PlaylistCatalog.Replace(profile, catalog);
        MonitorSettingsSynchronizer.SynchronizePrimary(profile, monitors);
        if (!profile.ImageMode || profile.ActiveImagePlaylistId != OperatorDefaults.ChristmasPlaylistId
            || profile.ActiveImagePlacement().FillHorizontal || profile.ActiveImagePlacement().FillVertical)
            throw new InvalidDataException("Не восстановлены параметры зимней сцены.");
        var panel = new Views.SettingsWindow(new PlaylistStore());
        panel.LoadSettings(profile);
        var atlas = OrnamentAtlas.Build(profile, 12, 12);
        if (atlas.InkCoverage.Any(value => value <= 0))
            throw new InvalidDataException("Пустой знак в рождественском атласе.");
        AppSettings snow = BuiltInPresetCatalog.Apply(BuiltInPresetCatalog.CreateSnowfall(), profile, monitors);
        panel.LoadSettings(snow);
        if (panel.VisualSelector.SelectedIndex != 2 || !snow.Copy().Snowfall
            || !SettingsFileCodec.DeserializeSettings(SettingsFileCodec.SerializeCurrentSettings(snow)).Snowfall
            || snow.ActiveImagePlaylistId != profile.ActiveImagePlaylistId)
            throw new InvalidDataException("Не восстановлен режим снегопада.");
        panel.SnowSettles.IsChecked = true;
        AppSettings edited = panel.ReadSettingsFromControls();
        AppSettings saved = SettingsFileCodec.DeserializeSettings(SettingsFileCodec.SerializeCurrentSettings(edited));
        panel.LoadSettings(saved);
        if (!saved.SnowSettles || panel.SnowSettles.IsChecked != true || panel.SnowBrush.IsChecked == true
            || panel.SizeTab.Content?.ToString() != "РАЗМЕР")
            throw new InvalidDataException("Потерян способ проявления снега.");
        CheckSnowSpectrum(snow);
        CheckFlight(snow);
        CheckWindowSnow(snow);
        using SharedMatrixScene scene = new(640, 360);
        using MatrixSceneRenderer renderer = new(IntPtr.Zero, scene, profile, randomSeed: 25);
        renderer.UpdateSettings(snow);
        renderer.RenderIfDue(false, TimeSpan.FromSeconds(0.06));
        if (!scene.Parameters.Snowfall || scene.InstanceCount < 1
            || scene.Instances.Take(scene.InstanceCount).Any(f => f.Style != 2)
            || scene.Atlas.InkCoverage.Any(value => value <= 0))
            throw new InvalidDataException("Сбой генератора снежинок.");
        var first = scene.Instances[0];
        renderer.RenderIfDue(false, TimeSpan.FromSeconds(0.12));
        var second = scene.Instances[0];
        if (first.Row == second.Row || first.Column == second.Column || first.Emphasis == second.Emphasis)
            throw new InvalidDataException("Отсутствует движение снежинок.");
        long version = scene.Version;
        renderer.RenderIfDue(true, TimeSpan.FromSeconds(0.18));
        if (version != scene.Version)
            throw new InvalidDataException("Снег не остановился на паузе.");
        renderer.UpdateSettings(profile);
        renderer.RefreshPublishedScene();
        if (scene.Parameters.Snowfall || scene.Instances.Take(scene.InstanceCount).Any(f => f.Style == 2))
            throw new InvalidDataException("Снежинки остались в режиме гирлянды.");
        DiagnosticLog.Write("Профили, панель, пауза, смена режима и движение снежинок проверены.");
    }

    private static void CheckSnowSpectrum(AppSettings snow)
    {
        var settings = snow.Copy();
        settings.BackgroundBrightness = 0;
        settings.SignalBrightness = 1;
        settings.FontSize = 24;
        using SharedMatrixScene scene = new(192, 96);
        using MatrixSceneRenderer renderer = new(IntPtr.Zero, scene, settings, randomSeed: 25);
        using var output = Direct3D11Presenter.CreateOffscreen(scene);
        foreach (int hue in new[] { 0, 120, 240 })
        {
            settings.SignalHue = hue;
            renderer.UpdateSettings(settings);
            renderer.RefreshPublishedScene();
            foreach (int style in new[] { 2, 3, 4, 5, 6 })
            {
                GlyphInstance[] sample = [new(2, 1, 7, 1, style, 0.25, 1.5, 1)];
                scene.Publish(sample, 1, null, scene.Parameters, 1);
                var pixels = output.ReadOffscreenFrame();
                int expected = 2 - hue / 120; // BGRA
                int peak = 0;
                for (int i = 0; i < pixels.Length; i += 4)
                {
                    peak = Math.Max(peak, pixels[i + expected]);
                    if (pixels[i + (expected + 1) % 3] > 2 || pixels[i + (expected + 2) % 3] > 2)
                        throw new InvalidDataException($"Искажение спектра {hue} для стиля {style}.");
                }
                if (peak < 64) throw new InvalidDataException($"Нет цвета {hue} для стиля {style}.");
            }
        }
        DiagnosticLog.Write("Спектр снега проверен для 3 оттенков и 5 стилей Direct3D.");
    }

    private static void CheckWindowSnow(AppSettings profile)
    {
        const int w = 640, h = 360;
        var settings = profile.Copy();
        settings.ImageMode = false;
        settings.SpeedMin = settings.SpeedMax = 0.3;
        settings.Density = 1;
        using var master = new SharedMatrixScene(w, h);
        using var live = new SharedMatrixScene(w, h);
        using var front = new SharedMatrixScene(w, h);
        using var source = new MatrixSceneRenderer(IntPtr.Zero, master, settings, randomSeed: 51);
        using var local = new MatrixSceneRenderer(IntPtr.Zero, live, settings);
        local.FollowFlowFrom(source);
        void Step(int tick)
        {
            var now = TimeSpan.FromSeconds(tick * 0.05);
            source.RenderIfDue(false, now);
            local.RenderIfDue(false, now);
        }
        for (int tick = 1; tick <= 30; tick++) Step(tick);
        var bounds = new System.Drawing.Rectangle(0, 0, w, h);
        var projection = new MatrixImageProjection(w, h, bounds, bounds);
        var mask = Enumerable.Range(0, w*h).Select(i => (byte)(i % w < w/2 ? 255 : 0)).ToArray();
        var capture = new PreparedImage(Enumerable.Repeat((byte)255, w*h).ToArray(), w, h, "window", mask);
        long boundary = live.LatestStreamId;
        var overlay = settings.Copy();
        overlay.ImageMode = true;
        using var layer = local.CreateAttackImageLayer(front, overlay, capture, projection, bounds, boundary);
        bool flying = false, landed = false;
        for (int tick = 31; tick <= 180; tick++)
        {
            Step(tick);
            layer.RenderIfDue(TimeSpan.FromSeconds(tick * 0.05));
            var expected = live.Instances.Take(live.InstanceCount).Where(p => p.StreamId > boundary);
            if (!expected.SequenceEqual(front.Instances.Take(front.InstanceCount)) ||
                master.LatestStreamId != front.LatestStreamId)
                throw new InvalidDataException("Поток над окном расходится с потоком экрана.");
            foreach (var f in front.Instances.AsSpan(0, front.InstanceCount))
            {
                double x = (f.Column + 0.5) * front.Parameters.CellWidth;
                if (f.Style == 2 && x > 0 && x < w/2 && f.Row > 0) flying = true;
                if (f.Style != 6) continue;
                if (x > w/2 + front.Parameters.CellWidth)
                    throw new InvalidDataException("Оседание вне окна.");
                landed = true;
            }
        }
        if (!flying || !landed || master.Instances.Take(master.InstanceCount).Any(f => f.Style == 6))
            throw new InvalidDataException("Неверное проявление интерфейса.");
        layer.UpdateSettings(settings);
        layer.SetImage(null, projection);
        for (int tick = 181; tick <= 230; tick++)
        {
            Step(tick);
            layer.RenderIfDue(TimeSpan.FromSeconds(tick * 0.05));
        }
        if (!front.Parameters.SkipSnowForeground || live.Instances.Take(live.InstanceCount).Any(f => f.Style == 6))
            throw new InvalidDataException("Осталась маска окна.");
        DiagnosticLog.Write("Снежная ночь проверена на ведомом экране без Базы данных, включая отрыв.");
    }

    private static void CheckFlight(AppSettings profile)
    {
        const int width = 320, height = 180;
        var settings = profile.Copy();
        settings.SnowSettles = false;
        if (!settings.SnowSettles)
            throw new InvalidDataException("Старый профиль включил кисть.");
        settings.Density = 0.35;
        settings.SignalGlowKeys = 1;
        settings.SignalGlowPriority = 1.7;
        settings.HeadImpulseProbability = 1;
        settings.StreamLifetimeMin = settings.StreamLifetimeMax = 0.8;
        settings.SpeedMin = settings.SpeedMax = 0.28;
        using SharedMatrixScene scene = new(width, height);
        using MatrixSceneRenderer renderer = new(IntPtr.Zero, scene, settings, randomSeed: 1212);
        var white = new PreparedImage(Enumerable.Repeat((byte)255, 16 * 9).ToArray(), 16, 9, "test");
        renderer.SetImage(white);
        var previous = new Dictionary<float, GlyphInstance>();
        int landings = 0, releases = 0, recycled = 0, refreshed = 0;
        var departed = new HashSet<float>();
        var dimmed = new HashSet<float>();
        using SharedMatrixScene plain = new(width, height);
        using MatrixSceneRenderer control = new(IntPtr.Zero, plain, settings, randomSeed: 1212);
        bool pulse = false;
        float smallest = float.MaxValue, largest = 0;
        for (int tick = 1; tick <= 240; tick++)
        {
            if (tick == 30)
            {
                settings.Density = 1;
                renderer.UpdateSettings(settings);
                control.UpdateSettings(settings);
            }
            if (tick == 160)
                renderer.SetImage(white with { SourcePath = "second" });
            if (!renderer.RenderIfDue(false, TimeSpan.FromSeconds(tick * 0.04)))
                throw new InvalidDataException("Пропущен такт снега.");
            control.RenderIfDue(false, TimeSpan.FromSeconds(tick * 0.04));
            var current = new Dictionary<float, GlyphInstance>();
            var instances = scene.Instances.AsSpan(0, scene.InstanceCount);
            foreach (var f in instances)
            {
                if (f.Style != 2 && f.Style != 6) continue;
                if (!current.TryAdd(f.StreamId, f))
                    throw new InvalidDataException("Снежинка одновременно летит и лежит.");
                if (!previous.TryGetValue(f.StreamId, out var old))
                {
                    if (f.Style != 2 || f.Row + 0.5f >= 0 || Math.Abs(f.Halo - 1.7) > 0.001)
                        throw new InvalidDataException("Снежинка возникла в кадре.");
                    smallest = Math.Min(smallest, f.Glow);
                    largest = Math.Max(largest, f.Glow);
                    continue;
                }
                if (f.Glyph != old.Glyph || f.Glow != old.Glow || f.Row < old.Row
                    || f.Row - old.Row > 0.25f || Math.Abs(f.Column - old.Column) > 0.45f
                    || Math.Abs(f.Emphasis - old.Emphasis) > 0.05f)
                    throw new InvalidDataException("Нарушена непрерывность полёта.");
                if (old.Style == 6 && f.Style == 2)
                {
                    if (tick < 160) throw new InvalidDataException("Снег отпущен раньше времени.");
                    releases++;
                    departed.Add(f.StreamId);
                }
                if (old.Style == 6 && f.Style == 6 && (f.Row != old.Row
                    || f.Column != old.Column || f.Emphasis != old.Emphasis))
                    throw new InvalidDataException("Осевший кристалл сдвинулся.");
                if (old.Style == 2 && f.Style == 6)
                {
                    landings++;
                    if (departed.Contains(f.StreamId)) recycled++;
                }
                if (old.Style == 6 && f.Style == 6 && f.Level < old.Level - 0.0001)
                    dimmed.Add(f.StreamId);
                if (f.Level > old.Level + 0.001 && dimmed.Remove(f.StreamId)) refreshed++;
            }
            foreach (var old in previous.Values)
                if (old.Style == 6 && !current.ContainsKey(old.StreamId))
                    throw new InvalidDataException("Снег исчез без отрыва.");
            if (plain.LatestStreamId != scene.LatestStreamId)
                throw new InvalidDataException("Изображение изменило частоту снегопада.");
            foreach (var mark in instances)
            {
                if (mark.Style == 2) continue;
                pulse |= mark.Pulse > 0;
                if ((mark.Row + 0.5) * scene.Parameters.CellHeight > 0.8 * height + 0.01
                    || mark.Style != 6)
                    throw new InvalidDataException("Неверная глубина или тип следа.");
            }
            previous = current;
        }
        if (!pulse || largest - smallest < 0.5 || landings < 20)
            throw new InvalidDataException("Нет проявления, импульса или разброса размеров.");
        if (releases == 0 || recycled == 0 || refreshed == 0)
            throw new InvalidDataException($"Отрыв {releases}, повторная посадка {recycled}, обновление {refreshed}.");
        DiagnosticLog.Write($"Поток совпадает с контролем. Отрыв {releases}, повторная посадка {recycled}, обновление {refreshed}.");
        settings.Snowfall = false;
        settings.SnowSettles = false;
        renderer.UpdateSettings(settings);
        renderer.RefreshPublishedScene();
        if (scene.InstanceCount != 0)
            throw new InvalidDataException("Старое изображение перенесено в новый режим.");
        DiagnosticLog.Write($"Снег за 240 кадров — посадок {landings}.");
    }

    internal static void Render(string directory, bool movie, bool snow, bool settles = false, bool sample = false)
    {
        const int width = 1600, height = 900;
        directory = Path.GetFullPath(directory);
        snow |= settles;
        settles = snow;
        AppSettings settings = snow ? BuiltInPresetCatalog.CreateSnowfall().Template : OperatorDefaults.Create();
        settings.SnowSettles = settles;
        var entries = ChristmasScenes.Create(Path.Combine(directory, "Scenes"));
        settings.ActiveImagePlaylist().Entries = entries;
        var sequence = new ImageSequenceService();
        var prep = new ImagePreparationService();
        using SharedMatrixScene scene = new(width, height);
        using MatrixSceneRenderer renderer = new(IntPtr.Zero, scene, settings, randomSeed: 1212, seedInitialStreams: false);
        using var output = Direct3D11Presenter.CreateOffscreen(scene);
        int tick = 0;
        int fps = settings.FramesPerSecond;
        int seconds = settles ? (int)settings.ImageDurationSeconds : 12;
        int written = 0;
        foreach (var entry in entries.Take(sample ? (settles ? 2 : 1) : int.MaxValue))
        {
            var frame = (tick == 0 ? sequence.Reload(entries) : sequence.MoveNext())
                ?? throw new IOException(entry.Path);
            if (frame.Path != entry.Path) throw new InvalidDataException(frame.Path);
            renderer.SetImage(prep.Prepare(frame, settings, width, height, CancellationToken.None));
            for (int step = 1; step <= fps * seconds; step++)
            {
                tick++;
                if (!renderer.RenderIfDue(false, TimeSpan.FromTicks(((TimeSpan.TicksPerSecond + fps - 1) / fps) * tick)))
                    throw new InvalidOperationException("Пропущен кадр.");
                if (movie && sample && settles && tick <= fps * (seconds - 5)) continue;
                if (!movie && step != fps * seconds && !(tick == fps || tick == fps * 3)
                    && !(settles && tick % (fps * 4) == 0))
                    continue;

                var image = BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgra32, null,
                    output.ReadOffscreenFrame(), width * 4);
                PngBitmapEncoder encoder = new();
                encoder.Frames.Add(BitmapFrame.Create(image));
                string path = Path.Combine(directory, movie ? $"frame-{++written:D4}.png" : $"scene-{tick/fps:D2}.png");
                using FileStream file = File.Create(path);
                encoder.Save(file);
            }
        }
    }
}
