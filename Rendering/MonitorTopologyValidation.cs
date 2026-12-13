using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using WallpaperMatrix.Models;
using WallpaperMatrix.Services;
using DrawingRectangle = System.Drawing.Rectangle;

namespace WallpaperMatrix.Rendering;

internal static class MonitorTopologyValidation
{
    public static void Validate()
    {
        ValidateImagePlacement();
        ValidateFirstRunPlaylistPersistence();
        ValidateOperatorPresetPlacementPersistence();
        ValidateLiveSettingsPreviewRoundTrip();

        MonitorDescriptor primary = new(
            "DISPLAY-A",
            @"\\.\DISPLAY1",
            "PRIMARY",
            1,
            new DrawingRectangle(0, 0, 1920, 1080),
            true);
        MonitorDescriptor right = new(
            "DISPLAY-B",
            @"\\.\DISPLAY2",
            "RIGHT",
            2,
            new DrawingRectangle(1920, 0, 2560, 1440),
            false);
        MonitorDescriptor upper = new(
            "DISPLAY-C",
            @"\\.\DISPLAY3",
            "UPPER",
            3,
            new DrawingRectangle(0, -1080, 1920, 1080),
            false);
        MonitorDescriptor[] monitors = [primary, right, upper];
        AppSettings settings = new();
        settings.Normalize();
        MonitorTopology.EnsureProfiles(settings, monitors);

        MonitorOutputPlan defaultPlan =
            MonitorOutputPlan.Create(settings, monitors);
        Require(
            defaultPlan.Scenes.Count == 1
            && defaultPlan.Scenes[0].Targets.Count == 3,
            "Исходная ретрансляция должна использовать одну сцену.");

        MonitorTopology.SetRoute(
            settings.MonitorProfiles,
            monitors,
            MonitorRouteDomain.Flow,
            right.Id,
            MonitorLinkMode.Isolated,
            "");
        MonitorTopology.SetRoute(
            settings.MonitorProfiles,
            monitors,
            MonitorRouteDomain.Flow,
            right.Id,
            MonitorLinkMode.Relay,
            primary.Id);
        MonitorRoute directRelay = MonitorTopology.Resolve(
                settings.MonitorProfiles,
                monitors,
                MonitorRouteDomain.Flow)
            .Single(route => route.MonitorId == right.Id);
        Require(
            directRelay.Mode == MonitorLinkMode.Relay
            && directRelay.RootMonitorId == primary.Id,
            "Переключение из изолированного потока в ретрансляцию не закрепилось.");

        MonitorTopology.SetRoute(
            settings.MonitorProfiles,
            monitors,
            MonitorRouteDomain.Flow,
            right.Id,
            MonitorLinkMode.Extend,
            primary.Id);
        MonitorTopology.SetRoute(
            settings.MonitorProfiles,
            monitors,
            MonitorRouteDomain.Database,
            right.Id,
            MonitorLinkMode.Extend,
            primary.Id);
        MonitorOutputPlan extended =
            MonitorOutputPlan.Create(settings, monitors);
        Require(
            extended.Scenes.All(scene =>
                scene.CanvasBounds.Width == 4480
                && scene.CanvasBounds.Height == 1440),
            "Расширенная сцена не совпала с объединённой геометрией.");
        MonitorSceneTarget relayTarget = extended.Scenes
            .SelectMany(scene => scene.Targets)
            .Single(target => target.MonitorId == upper.Id);
        Require(
            relayTarget.SourceBounds.Width == primary.Bounds.Width
            && relayTarget.SourceBounds.Height == primary.Bounds.Height,
            "Ретранслятор расширенной группы должен копировать корневой экран.");

        MonitorTopology.SetRoute(
            settings.MonitorProfiles,
            monitors,
            MonitorRouteDomain.Flow,
            upper.Id,
            MonitorLinkMode.Relay,
            right.Id);
        MonitorRoute extensionRelay = MonitorTopology.Resolve(
                settings.MonitorProfiles,
                monitors,
                MonitorRouteDomain.Flow)
            .Single(route => route.MonitorId == upper.Id);
        Require(
            extensionRelay.SourceMonitorId == right.Id
            && extensionRelay.RootMonitorId == primary.Id
            && extensionRelay.ViewMonitorId == right.Id,
            "Ретрансляция части расширенного потока была сведена к корневому экрану.");
        MonitorOutputPlan relayedExtension =
            MonitorOutputPlan.Create(settings, monitors);
        MonitorSceneTarget extensionViewport = relayedExtension.Scenes
            .SelectMany(scene => scene.Targets)
            .Single(target => target.MonitorId == upper.Id);
        Require(
            extensionViewport.SourceBounds.Width == right.Bounds.Width
            && extensionViewport.SourceBounds.Height == right.Bounds.Height,
            "Ретранслятор не получил видимую часть выбранного расширения.");
        MonitorTopology.SetRoute(
            settings.MonitorProfiles,
            monitors,
            MonitorRouteDomain.Database,
            upper.Id,
            MonitorLinkMode.Relay,
            right.Id);
        MonitorRoute databaseExtensionRelay = MonitorTopology.Resolve(
                settings.MonitorProfiles,
                monitors,
                MonitorRouteDomain.Database)
            .Single(route => route.MonitorId == upper.Id);
        Require(
            databaseExtensionRelay.SourceMonitorId == right.Id
            && databaseExtensionRelay.RootMonitorId == primary.Id
            && databaseExtensionRelay.ViewMonitorId == right.Id,
            "База данных не сохранила выбранную часть расширенного образа.");

        MonitorTopology.SetRoute(
            settings.MonitorProfiles,
            monitors,
            MonitorRouteDomain.Flow,
            upper.Id,
            MonitorLinkMode.Disabled,
            "");
        MonitorOutputPlan disabled =
            MonitorOutputPlan.Create(settings, monitors);
        Require(
            disabled.ActiveMonitorCount == 2,
            "Отключённый поток остался активным.");

        MonitorTopology.SetRoute(
            settings.MonitorProfiles,
            monitors,
            MonitorRouteDomain.Flow,
            primary.Id,
            MonitorLinkMode.Relay,
            upper.Id);
        MonitorTopology.SetRoute(
            settings.MonitorProfiles,
            monitors,
            MonitorRouteDomain.Database,
            primary.Id,
            MonitorLinkMode.Relay,
            upper.Id);
        MonitorProfile primaryAfterDisabledSource = MonitorTopology.Find(
            settings.MonitorProfiles,
            primary.Id)!;
        Require(
            primaryAfterDisabledSource.FlowMode == MonitorLinkMode.Isolated
            && primaryAfterDisabledSource.DatabaseMode
                == MonitorLinkMode.Isolated,
            "Отключённый монитор был принят источником маршрута.");

        MonitorTopology.SetRoute(
            settings.MonitorProfiles,
            monitors,
            MonitorRouteDomain.Flow,
            primary.Id,
            MonitorLinkMode.Relay,
            right.Id);
        IReadOnlyList<MonitorRoute> routes = MonitorTopology.Resolve(
            settings.MonitorProfiles,
            monitors,
            MonitorRouteDomain.Flow);
        MonitorRoute rightRoute =
            routes.Single(route => route.MonitorId == right.Id);
        MonitorRoute primaryRoute =
            routes.Single(route => route.MonitorId == primary.Id);
        Require(
            rightRoute.Mode == MonitorLinkMode.Isolated
            && primaryRoute.RootMonitorId == right.Id,
            "Обратная ссылка не была сведена к новому корню.");

        ValidateIndependentImageProjection(primary, right);
        ValidateIndependentPlaylistPresentation(primary, right);
        ValidateVirtualDeviceRouting(primary, right);
        ValidatePortablePresets(primary, right, upper);
    }

    private static void ValidateLiveSettingsPreviewRoundTrip()
    {
        ImagePlaylist first = new() { Name = "FIRST" };
        ImagePlaylist second = new() { Name = "SECOND" };
        AppSettings applied = OperatorDefaults.Create();
        applied.ImagePlaylists = [first.Copy(), second.Copy()];
        applied.ActiveImagePlaylistId = first.Id;
        applied.Normalize();

        AppSettings alternate = applied.Copy();
        alternate.ActiveImagePlaylistId = second.Id;
        alternate.Normalize();

        LiveSettingsPreviewSession session = new();
        session.Synchronize(applied);
        string publishedPlaylistId = "";
        Require(
            session.PublishIfChanged(
                alternate,
                settings => publishedPlaylistId =
                    settings.ActiveImagePlaylistId)
            && string.Equals(
                publishedPlaylistId,
                second.Id,
                StringComparison.Ordinal),
            "Предпросмотр не переключился на временно выбранный плейлист.");
        Require(
            session.PublishIfChanged(
                applied,
                settings => publishedPlaylistId =
                    settings.ActiveImagePlaylistId)
            && string.Equals(
                publishedPlaylistId,
                first.Id,
                StringComparison.Ordinal),
            "Возврат к применённому плейлисту не был опубликован в поток.");
        Require(
            !session.PublishIfChanged(applied, _ => { }),
            "Неизменившийся предпросмотр был опубликован повторно.");
    }

    private static void ValidateFirstRunPlaylistPersistence()
    {
        string testDirectory = Path.Combine(
            Path.GetTempPath(),
            $"WallpaperMatrix-playlist-{Guid.NewGuid():N}");
        Directory.CreateDirectory(testDirectory);
        try
        {
            string firstImage = Path.Combine(testDirectory, "first.png");
            string secondImage = Path.Combine(testDirectory, "second.png");
            byte[] singlePixelPng = Convert.FromBase64String(
                "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNk+A8AAQUBAScY42YAAAAASUVORK5CYII=");
            File.WriteAllBytes(firstImage, singlePixelPng);
            File.WriteAllBytes(secondImage, singlePixelPng);

            MonitorDescriptor primary = new(
                "PLAYLIST-DISPLAY",
                @"\\.\DISPLAY1",
                "PRIMARY",
                1,
                new DrawingRectangle(0, 0, 1920, 1080),
                true);
            MonitorDescriptor secondary = new(
                "PLAYLIST-DISPLAY-SECONDARY",
                @"\\.\DISPLAY2",
                "SECONDARY",
                2,
                new DrawingRectangle(1920, 0, 1080, 1920),
                false);
            MonitorDescriptor[] monitors = [primary, secondary];
            string playlistPath = Path.Combine(
                testDirectory,
                "Playlists.json");
            PlaylistStore store = new(playlistPath);

            AppSettings applied = OperatorDefaults.Create();
            MonitorTopology.EnsureProfiles(applied, monitors);
            store.LoadInto(applied);

            ImagePlaylist alternate = new()
            {
                Name = "Изолированный",
                Entries =
                [
                    new ImagePlaylistEntry
                    {
                        Path = firstImage,
                        Enabled = false
                    }
                ]
            };
            applied.ImagePlaylists.Add(alternate);
            applied.Normalize();
            MonitorProfile appliedPrimary = MonitorTopology.Find(
                applied.MonitorProfiles,
                primary.Id)!;
            MonitorProfile appliedSecondary = MonitorTopology.Find(
                applied.MonitorProfiles,
                secondary.Id)!;
            ImagePlaylist main = applied.ImagePlaylists.First();
            applied.ImageMode = false;
            applied.ActiveImagePlaylistId = main.Id;
            appliedPrimary.Settings.ImageMode = false;
            appliedPrimary.Settings.ActiveImagePlaylistId = main.Id;
            appliedSecondary.Settings.ImageMode = true;
            appliedSecondary.Settings.ActiveImagePlaylistId = alternate.Id;
            appliedSecondary.Settings.SetImagePlacement(
                alternate.Id,
                new ImagePlacement
                {
                    FillVertical = true
                });

            AppSettings draft = applied.Copy();
            MonitorProfile draftPrimary = MonitorTopology.Find(
                draft.MonitorProfiles,
                primary.Id)!;
            ImagePlaylist draftMain = draft.ImagePlaylists.First(
                playlist => string.Equals(
                    playlist.Id,
                    main.Id,
                    StringComparison.OrdinalIgnoreCase));
            draftMain.Name = "Основной сохранённый";
            draftMain.Entries =
            [
                new ImagePlaylistEntry
                {
                    Path = firstImage,
                    Enabled = true
                },
                new ImagePlaylistEntry
                {
                    Path = secondImage,
                    Enabled = true
                }
            ];
            draft.ImageMode = true;
            draft.ActiveImagePlaylistId = alternate.Id;
            draftPrimary.Settings.ImageMode = true;
            draftPrimary.Settings.ActiveImagePlaylistId = alternate.Id;
            draftPrimary.Settings.SetImagePlacement(
                alternate.Id,
                new ImagePlacement
                {
                    FillHorizontal = true,
                    FillVertical = true
                });

            PlaylistCatalog.Replace(applied, draft.ImagePlaylists);
            Require(
                !applied.ImageMode
                && !appliedPrimary.Settings.ImageMode
                && string.Equals(
                    applied.ActiveImagePlaylistId,
                    main.Id,
                    StringComparison.OrdinalIgnoreCase)
                && string.Equals(
                    appliedSecondary.Settings.ActiveImagePlaylistId,
                    alternate.Id,
                    StringComparison.OrdinalIgnoreCase)
                && applied.ImagePlaylists.First(playlist => string.Equals(
                    playlist.Id,
                    main.Id,
                    StringComparison.OrdinalIgnoreCase)).Entries.Count == 2,
                "Дискета плейлиста изменила применённые параметры Базы данных.");

            store.SaveCatalog(applied);
            string playlistJson = File.ReadAllText(playlistPath);
            Require(
                !playlistJson.Contains("ActivePlaylistId", StringComparison.Ordinal)
                && !playlistJson.Contains("Presentations", StringComparison.Ordinal)
                && !playlistJson.Contains("Placement", StringComparison.Ordinal),
                "Файл каталога содержит настройки Базы данных.");
            string settingsJson =
                SettingsFileCodec.SerializeCurrentSettings(applied);

            AppSettings restored =
                SettingsFileCodec.DeserializeSettings(settingsJson);
            restored.HasPersistedPlaylistState = true;
            restored.Normalize();
            MonitorTopology.EnsureProfiles(restored, monitors);
            store.LoadInto(restored);
            MonitorSettingsSynchronizer.SynchronizePrimary(
                restored,
                monitors);

            MonitorProfile restoredPrimary = MonitorTopology.Find(
                restored.MonitorProfiles,
                primary.Id)!;
            MonitorProfile restoredSecondary = MonitorTopology.Find(
                restored.MonitorProfiles,
                secondary.Id)!;
            ImagePlaylist restoredMain = restored.ImagePlaylists.First(
                playlist => string.Equals(
                    playlist.Id,
                    main.Id,
                    StringComparison.OrdinalIgnoreCase));
            ImagePlaylist restoredAlternate = restored.ImagePlaylists.First(
                playlist => string.Equals(
                    playlist.Id,
                    alternate.Id,
                    StringComparison.OrdinalIgnoreCase));
            Require(
                !restored.ImageMode
                && !restoredPrimary.Settings.ImageMode
                && restoredSecondary.Settings.ImageMode
                && string.Equals(
                    restoredSecondary.Settings.ActiveImagePlaylistId,
                    alternate.Id,
                    StringComparison.OrdinalIgnoreCase)
                && restoredSecondary.Settings.ActiveImagePlacement()
                    .Equivalent(new ImagePlacement
                    {
                        FillVertical = true
                    })
                && restoredMain.Entries.Count == 2
                && restoredAlternate.Entries.Count == 1
                && !restoredAlternate.Entries[0].Enabled,
                "Настройки изолированных Баз не сохранились независимо от каталога.");

            AppSettings selectionDraft = restored.Copy();
            ImagePlaylist newlyCreated = new()
            {
                Name = "Новый общий"
            };
            List<ImagePlaylist> expandedCatalog = selectionDraft
                .ImagePlaylists
                .Select(playlist => playlist.Copy())
                .Append(newlyCreated)
                .ToList();
            PlaylistCatalog.Replace(selectionDraft, expandedCatalog);
            MonitorProfile selectionSecondary = MonitorTopology.Find(
                selectionDraft.MonitorProfiles,
                secondary.Id)!;
            selectionSecondary.Settings.ActiveImagePlaylistId =
                newlyCreated.Id;
            AppSettings selectionBaseline = selectionDraft.Copy();
            selectionSecondary.Settings.SetImagePlacement(
                newlyCreated.Id,
                new ImagePlacement
                {
                    FillHorizontal = false,
                    FillVertical = true
                });
            selectionDraft.Normalize();
            selectionSecondary = MonitorTopology.Find(
                selectionDraft.MonitorProfiles,
                secondary.Id)!;
            Require(
                string.Equals(
                    selectionSecondary.Settings.ActiveImagePlaylistId,
                    newlyCreated.Id,
                    StringComparison.OrdinalIgnoreCase)
                && selectionDraft.MonitorProfiles.All(profile =>
                    profile.Settings.ImagePlaylists.Any(playlist =>
                        string.Equals(
                            playlist.Id,
                            newlyCreated.Id,
                            StringComparison.OrdinalIgnoreCase)))
                && !AppSettingsComparer.Equivalent(
                    selectionDraft,
                    selectionBaseline),
                "Новый общий плейлист или его размещение потерялись при смене экрана.");

            AppSettings activeDatabase = restored.Copy();
            activeDatabase.ImageMode = true;
            AppSettings switchedPlaylist = activeDatabase.Copy();
            switchedPlaylist.ActiveImagePlaylistId = alternate.Id;
            Require(
                DatabasePlaylistUpdatePolicy.Evaluate(
                    activeDatabase,
                    switchedPlaylist)
                == DatabaseImageUpdateAction.None,
                "Смена плейлиста преждевременно сбрасывает независимый таймер образа.");
            AppSettings changedPlacement = activeDatabase.Copy();
            changedPlacement.SetImagePlacement(
                activeDatabase.ActiveImagePlaylistId,
                new ImagePlacement
                {
                    FillHorizontal = false,
                    FillVertical = true
                });
            Require(
                DatabasePlaylistUpdatePolicy.Evaluate(
                    activeDatabase,
                    changedPlacement)
                == DatabaseImageUpdateAction.Reprocess,
                "Изменение размещения активного плейлиста не обновляет текущий образ.");

            ImageSequenceService sequence = new();
            ImageSourceFrame? first = sequence.Reload(restoredMain.Entries);
            ImageSourceFrame? second = sequence.MoveNext();
            Require(
                first is not null
                && second is not null
                && !string.Equals(
                    first.Path,
                    second.Path,
                    StringComparison.OrdinalIgnoreCase),
                "Сохранённый основной плейлист не образует рабочий цикл изображений.");

            var legacyDocument = new
            {
                FormatVersion = 5,
                ActivePlaylistId = main.Id,
                Playlists = new[]
                {
                    new
                    {
                        main.Id,
                        main.Name,
                        Placement = new
                        {
                            FillHorizontal = true,
                            FillVertical = true
                        },
                        Entries = Array.Empty<object>()
                    },
                    new
                    {
                        alternate.Id,
                        alternate.Name,
                        Placement = new
                        {
                            FillHorizontal = true,
                            FillVertical = true
                        },
                        Entries = Array.Empty<object>()
                    }
                },
                Presentations = Array.Empty<object>(),
                MonitorSelections = new[]
                {
                    new
                    {
                        MonitorId = secondary.Id,
                        ActivePlaylistId = alternate.Id,
                        Presentations = new[]
                        {
                            new
                            {
                                PlaylistId = alternate.Id,
                                Placement = new
                                {
                                    FillHorizontal = false,
                                    FillVertical = true
                                }
                            }
                        }
                    }
                }
            };
            File.WriteAllText(
                playlistPath,
                JsonSerializer.Serialize(
                    legacyDocument,
                    SettingsFileCodec.JsonOptions));
            AppSettings migrated = OperatorDefaults.Create();
            MonitorTopology.EnsureProfiles(migrated, monitors);
            migrated.HasPersistedPlaylistState = false;
            MonitorProfile migratedSecondary = MonitorTopology.Find(
                migrated.MonitorProfiles,
                secondary.Id)!;
            migratedSecondary.Settings.OperatorPlaylistId = "";
            migratedSecondary.Settings.OperatorPlaylistName = "";
            store.LoadInto(migrated);
            migratedSecondary = MonitorTopology.Find(
                migrated.MonitorProfiles,
                secondary.Id)!;
            Require(
                string.Equals(
                    migratedSecondary.Settings.ActiveImagePlaylistId,
                    alternate.Id,
                    StringComparison.OrdinalIgnoreCase)
                && migratedSecondary.Settings.ActiveImagePlacement()
                    .Equivalent(new ImagePlacement
                    {
                        FillHorizontal = false,
                        FillVertical = true
                    }),
                "Старое раздельное состояние плейлистов не мигрировало в настройки Базы.");
            string migratedSettingsJson =
                SettingsFileCodec.SerializeCurrentSettings(migrated);
            Require(
                migratedSettingsJson.Contains(
                    "ActiveImagePlaylistId",
                    StringComparison.Ordinal)
                && migratedSettingsJson.Contains(
                    "PlaylistPresentations",
                    StringComparison.Ordinal),
                "Мигрированное состояние Баз не записывается в CurrentSettings.json.");
        }
        finally
        {
            Directory.Delete(testDirectory, recursive: true);
        }
    }

    private static void ValidateImagePlacement()
    {
        const double scaleX = 4.0;
        const double scaleY = 2.0;
        Require(
            Math.Abs(new ImagePlacement
            {
                FillHorizontal = false,
                FillVertical = false
            }.ResolveScale(scaleX, scaleY) - 2.0) < 0.0001,
            "Режим вписывания изменил пропорции образа.");
        Require(
            Math.Abs(new ImagePlacement
            {
                FillHorizontal = true,
                FillVertical = false
            }.ResolveScale(scaleX, scaleY) - 4.0) < 0.0001,
            "Горизонтальное заполнение не привязано к ширине.");
        Require(
            Math.Abs(new ImagePlacement
            {
                FillHorizontal = false,
                FillVertical = true
            }.ResolveScale(scaleX, scaleY) - 2.0) < 0.0001,
            "Вертикальное заполнение не привязано к высоте.");
        Require(
            Math.Abs(new ImagePlacement().ResolveScale(
                scaleX,
                scaleY) - 4.0) < 0.0001,
            "Заполнение обеих осей не покрывает область потока.");

        AppSettings operatorSettings = OperatorDefaults.Create();
        ImagePlaylist playlist = operatorSettings.ImagePlaylists[0];
        playlist.Placement = new ImagePlacement
        {
            FillHorizontal = false,
            FillVertical = true
        };
        operatorSettings.PlaylistPresentations = [];
        Require(
            operatorSettings.ResolveImagePlacement(playlist.Id)
                .Equivalent(new ImagePlacement()),
            "Размещение плейлиста используется без настройки Оператора.");
    }

    private static void ValidateOperatorPresetPlacementPersistence()
    {
        MonitorDescriptor primary = new(
            "PRESET-PRIMARY",
            @"\\.\DISPLAY1",
            "PRIMARY",
            1,
            new DrawingRectangle(0, 0, 1920, 1080),
            true);
        MonitorDescriptor secondary = new(
            "PRESET-SECONDARY",
            @"\\.\DISPLAY2",
            "SECONDARY",
            2,
            new DrawingRectangle(1920, 0, 1080, 1920),
            false);
        MonitorDescriptor[] monitors = [primary, secondary];
        AppSettings source = OperatorDefaults.Create();
        MonitorTopology.EnsureProfiles(source, monitors);
        string playlistId = source.ImagePlaylists[0].Id;
        MonitorProfile secondaryProfile = MonitorTopology.Find(
            source.MonitorProfiles,
            secondary.Id)!;
        secondaryProfile.Settings.SetImagePlacement(
            playlistId,
            new ImagePlacement
            {
                FillHorizontal = false,
                FillVertical = true
            });

        JsonObject serialized = SettingsFileCodec.ToPresetSettingsObject(source);
        AppSettings restored = SettingsFileCodec.DeserializeSettings(serialized);
        restored.Normalize();
        PlaylistCatalog.Replace(restored, source.ImagePlaylists);
        MonitorProfile restoredSecondary = MonitorTopology.Find(
            restored.MonitorProfiles,
            secondary.Id)!;
        Require(
            restoredSecondary.Settings.PlaylistPresentations.Any(
                presentation =>
                    string.Equals(
                        presentation.PlaylistId,
                        playlistId,
                        StringComparison.OrdinalIgnoreCase)
                    && presentation.Placement.FillVertical
                    && !presentation.Placement.FillHorizontal),
            "Операторский пресет потерял раздельное заполнение монитора.");

        AppSettings current = source.Copy();
        OperatorPlaylistBinding.Apply(restored, current);
        Require(
            restoredSecondary.Settings.ResolveImagePlacement(playlistId)
                .Equivalent(new ImagePlacement
                {
                    FillHorizontal = false,
                    FillVertical = true
                }),
            "Переключение оператора заменило сохранённое заполнение монитора.");

        AppSettings operatorWithoutPlacement = source.Copy();
        MonitorProfile operatorSecondary = MonitorTopology.Find(
            operatorWithoutPlacement.MonitorProfiles,
            secondary.Id)!;
        operatorSecondary.Settings.PlaylistPresentations = [];
        OperatorPlaylistBinding.Apply(operatorWithoutPlacement, current);
        Require(
            operatorSecondary.Settings.ResolveImagePlacement(playlistId)
                .Equivalent(new ImagePlacement()),
            "Оператор без настройки заполнения унаследовал её из текущего состояния.");
    }

    private static void ValidateIndependentPlaylistPresentation(
        MonitorDescriptor primary,
        MonitorDescriptor target)
    {
        MonitorDescriptor[] monitors = [primary, target];
        AppSettings applied = new();
        applied.Normalize();
        MonitorTopology.EnsureProfiles(applied, monitors);
        MonitorTopology.SetRoute(
            applied.MonitorProfiles,
            monitors,
            MonitorRouteDomain.Database,
            target.Id,
            MonitorLinkMode.Isolated,
            "");
        applied.Normalize();

        string playlistId = applied.ImagePlaylists[0].Id;
        MonitorProfile primaryProfile = MonitorTopology.Find(
            applied.MonitorProfiles,
            primary.Id)!;
        MonitorProfile targetProfile = MonitorTopology.Find(
            applied.MonitorProfiles,
            target.Id)!;
        primaryProfile.Settings.SetImagePlacement(
            playlistId,
            new ImagePlacement
            {
                FillHorizontal = true,
                FillVertical = false
            });
        targetProfile.Settings.SetImagePlacement(
            playlistId,
            new ImagePlacement
            {
                FillHorizontal = false,
                FillVertical = true
            });
        applied.Normalize();

        ImagePlacement primaryPlacement = primaryProfile.Settings
            .ResolveImagePlacement(playlistId);
        ImagePlacement targetPlacement = targetProfile.Settings
            .ResolveImagePlacement(playlistId);
        Require(
            primaryPlacement.FillHorizontal
            && !primaryPlacement.FillVertical
            && !targetPlacement.FillHorizontal
            && targetPlacement.FillVertical,
            "Один плейлист не сохранил раздельное размещение изолированных баз данных.");

        AppSettings draft = applied.Copy();
        Require(
            AppSettingsComparer.Equivalent(applied, draft),
            "Неизменённая копия размещения ошибочно отмечена как черновик.");
        MonitorProfile draftTarget = MonitorTopology.Find(
            draft.MonitorProfiles,
            target.Id)!;
        draftTarget.Settings.SetImagePlacement(
            playlistId,
            new ImagePlacement
            {
                FillHorizontal = true,
                FillVertical = true
            });
        Require(
            !AppSettingsComparer.Equivalent(applied, draft),
            "Изменение размещения не было замечено интерфейсом.");
        draftTarget.Settings.SetImagePlacement(
            playlistId,
            targetPlacement);
        Require(
            AppSettingsComparer.Equivalent(applied, draft),
            "Возврат размещения к применённому состоянию не очистил черновик.");
    }

    private static void ValidateVirtualDeviceRouting(
        MonitorDescriptor primary,
        MonitorDescriptor right)
    {
        MonitorDescriptor virtualMonitor = new(
            OutputDeviceCatalog.VirtualMonitorId,
            "VIRTUAL",
            "VIRTUAL",
            0,
            new DrawingRectangle(
                primary.Bounds.Right,
                primary.Bounds.Top,
                1280,
                720),
            false,
            IsVirtual: true);
        MonitorDescriptor[] devices =
            [primary, right, virtualMonitor];
        AppSettings dormant = new();
        MonitorTopology.EnsureProfiles(dormant, devices);
        MonitorProfile dormantVirtual = MonitorTopology.Find(
            dormant.MonitorProfiles,
            virtualMonitor.Id)!;
        Require(
            dormantVirtual.FlowMode == MonitorLinkMode.Disabled
            && dormantVirtual.DatabaseMode == MonitorLinkMode.Disabled
            && !dormant.VirtualMonitorEnabled,
            "Постоянная карточка виртуального устройства "
            + "самопроизвольно активировала вывод.");

        AppSettings settings = new()
        {
            VirtualMonitorEnabled = true,
            VirtualOutputWidth = 1280,
            VirtualOutputHeight = 720
        };
        settings.Normalize();
        MonitorTopology.EnsureProfiles(settings, devices);

        MonitorRoute initialVirtual = MonitorTopology.Resolve(
                settings.MonitorProfiles,
                devices,
                MonitorRouteDomain.Flow)
            .Single(route =>
                route.MonitorId == virtualMonitor.Id);
        Require(
            initialVirtual.Mode == MonitorLinkMode.Relay
            && initialVirtual.RootMonitorId == primary.Id,
            "Виртуальное устройство не смогло ретранслировать "
            + "физический поток.");
        MonitorTopology.SetRoute(
            settings.MonitorProfiles,
            devices,
            MonitorRouteDomain.Flow,
            virtualMonitor.Id,
            MonitorLinkMode.Isolated,
            "");
        MonitorOutputPlan isolatedFlow =
            MonitorOutputPlan.Create(settings, devices);
        Require(
            isolatedFlow.Scenes.Count(scene => scene.IsFlowMaster) == 2,
            "Изолированный виртуальный поток не получил "
            + "собственную симуляцию.");

        MonitorTopology.SetRoute(
            settings.MonitorProfiles,
            devices,
            MonitorRouteDomain.Flow,
            virtualMonitor.Id,
            MonitorLinkMode.Extend,
            primary.Id);
        MonitorOutputPlan extended =
            MonitorOutputPlan.Create(settings, devices);
        MonitorSceneTarget virtualTarget = extended.Scenes
            .SelectMany(scene => scene.Targets)
            .Single(target => target.MonitorId == virtualMonitor.Id);
        Require(
            virtualTarget.IsVirtual
            && virtualTarget.SourceBounds.Width
                == virtualMonitor.Bounds.Width
            && extended.ActiveMonitorCount == 2,
            "Виртуальное расширение не вошло в общую сцену "
            + "или было ошибочно принято за физический экран.");

        MonitorTopology.SetRoute(
            settings.MonitorProfiles,
            devices,
            MonitorRouteDomain.Flow,
            right.Id,
            MonitorLinkMode.Relay,
            virtualMonitor.Id);
        MonitorRoute relay = MonitorTopology.Resolve(
                settings.MonitorProfiles,
                devices,
                MonitorRouteDomain.Flow)
            .Single(route => route.MonitorId == right.Id);
        Require(
            relay.SourceMonitorId == virtualMonitor.Id
            && relay.RootMonitorId == primary.Id
            && relay.ViewMonitorId == virtualMonitor.Id,
            "Физический экран не смог ретранслировать видимую "
            + "область виртуального расширения.");

        MonitorTopology.SetRoute(
            settings.MonitorProfiles,
            devices,
            MonitorRouteDomain.Database,
            virtualMonitor.Id,
            MonitorLinkMode.Isolated,
            "");
        MonitorOutputPlan isolatedDatabase =
            MonitorOutputPlan.Create(settings, devices);
        Require(
            isolatedDatabase.Scenes.Any(scene =>
                scene.DatabaseRootMonitorId == virtualMonitor.Id
                && scene.Targets.Any(target =>
                    target.MonitorId == virtualMonitor.Id)),
            "Изолированная база виртуального устройства "
            + "не получила собственный канал образов.");
    }

    private static void ValidateIndependentImageProjection(
        MonitorDescriptor primary,
        MonitorDescriptor target)
    {
        MonitorDescriptor portrait = target with
        {
            Bounds = new DrawingRectangle(1920, 0, 1080, 1920)
        };
        MonitorDescriptor[] monitors = [primary, portrait];
        AppSettings settings = new();
        MonitorTopology.EnsureProfiles(settings, monitors);
        MonitorTopology.SetRoute(
            settings.MonitorProfiles,
            monitors,
            MonitorRouteDomain.Database,
            portrait.Id,
            MonitorLinkMode.Isolated,
            "");
        MonitorOutputPlan plan =
            MonitorOutputPlan.Create(settings, monitors);
        MonitorScenePlan scene = plan.Scenes.Single(item =>
            item.Targets.Any(viewport =>
                viewport.MonitorId == portrait.Id));
        Require(
            plan.Scenes.Count(item => item.IsFlowMaster) == 1
            && !scene.IsFlowMaster
            && scene.FlowRootMonitorId
                == plan.Scenes.Single(item => item.IsFlowMaster)
                    .FlowRootMonitorId,
            "Изолированная База данных создала второй генератор "
            + "вместо представления общего потока.");
        MonitorSceneTarget viewport = scene.Targets.Single(item =>
            item.MonitorId == portrait.Id);
        MatrixImageProjection projection = scene.ImageProjection;
        Require(
            projection.CanvasWidth == portrait.Bounds.Width
            && projection.CanvasHeight == portrait.Bounds.Height,
            "Изолированная база использует пропорции другого экрана.");
        Require(
            Math.Abs(
                viewport.SourceBounds.Width
                    / (double)viewport.SourceBounds.Height
                - portrait.Bounds.Width
                    / (double)portrait.Bounds.Height) < 0.002,
            "Область потока не приведена к пропорциям целевого экрана.");
        Require(
            projection.DestinationBounds == viewport.SourceBounds,
            "Образ не проецируется точно в видимую область целевого экрана.");
    }

    private static void ValidatePortablePresets(
        MonitorDescriptor primary,
        MonitorDescriptor right,
        MonitorDescriptor upper)
    {
        MonitorDescriptor[] sourceMonitors = [primary, right, upper];
        AppSettings fourScreenPreset = new();
        MonitorTopology.EnsureProfiles(
            fourScreenPreset,
            sourceMonitors);
        MonitorProfile rightProfile = MonitorTopology.Find(
            fourScreenPreset.MonitorProfiles,
            right.Id)!;
        rightProfile.Settings.FontSize = 41;
        MonitorTopology.SetRoute(
            fourScreenPreset.MonitorProfiles,
            sourceMonitors,
            MonitorRouteDomain.Flow,
            right.Id,
            MonitorLinkMode.Isolated,
            "");
        MonitorTopology.SetRoute(
            fourScreenPreset.MonitorProfiles,
            sourceMonitors,
            MonitorRouteDomain.Flow,
            primary.Id,
            MonitorLinkMode.Relay,
            right.Id);
        MonitorDescriptor recipient = new(
            "RECIPIENT",
            @"\\.\DISPLAY1",
            "RECIPIENT",
            1,
            new DrawingRectangle(0, 0, 1366, 768),
            true);
        AppSettings adaptedToOne = MonitorPresetAdapter.Adapt(
            fourScreenPreset,
            new AppSettings(),
            [recipient]);
        MonitorProfile only = adaptedToOne.MonitorProfiles.Single(
            profile => profile.WasConnected);
        Require(
            only.FlowMode == MonitorLinkMode.Isolated
            && Math.Abs(only.Settings.FontSize - 41) < 0.01,
            "Пресет с нескольких экранов не свёлся к итоговому корню.");

        AppSettings oneScreenPreset = new();
        MonitorTopology.EnsureProfiles(
            oneScreenPreset,
            [recipient]);
        oneScreenPreset.MonitorProfiles[0].Settings.FontSize = 37;
        AppSettings adaptedToMany = MonitorPresetAdapter.Adapt(
            oneScreenPreset,
            new AppSettings(),
            sourceMonitors);
        MonitorProfile adaptedPrimary = adaptedToMany.MonitorProfiles
            .Single(profile => profile.WasPrimary);
        Require(
            Math.Abs(adaptedPrimary.Settings.FontSize - 37) < 0.01
            && adaptedToMany.MonitorProfiles
                .Where(profile => !profile.WasPrimary)
                .All(profile =>
                    profile.FlowMode == MonitorLinkMode.Relay
                    && profile.FlowSourceMonitorId
                        == adaptedPrimary.MonitorId),
            "Одноэкранный пресет не развернулся ретрансляцией.");

        MonitorProfile primaryProfile = MonitorTopology.Find(
            fourScreenPreset.MonitorProfiles,
            primary.Id)!;
        primaryProfile.Settings.FontSize = 33;
        rightProfile.Settings.FontSize = 47;
        MonitorTopology.SetRoute(
            fourScreenPreset.MonitorProfiles,
            sourceMonitors,
            MonitorRouteDomain.Flow,
            right.Id,
            MonitorLinkMode.Relay,
            primary.Id);
        AppSettings sameHardware = MonitorPresetAdapter.Adapt(
            fourScreenPreset,
            fourScreenPreset,
            sourceMonitors);
        MonitorProfile sameHardwareRight = MonitorTopology.Find(
            sameHardware.MonitorProfiles,
            right.Id)!;
        Require(
            sameHardwareRight.FlowMode == MonitorLinkMode.Relay
            && Math.Abs(sameHardwareRight.Settings.FontSize - 47) < 0.01
            && AppSettingsComparer.PresetEquivalent(
                fourScreenPreset,
                sameHardware),
            "Пресет текущей топологии повторно скомпонован и ложно изменён.");
    }

    private static void Require(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException(message);
    }
}
