using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text.Json;
using WallpaperMatrix.Models;
using WallpaperMatrix.Rendering;

namespace WallpaperMatrix.Services;

internal static class VersionFourChecks
{
    internal static void Run()
    {
        static void Assert(bool passed, string name)
        {
            if (!passed) throw new InvalidDataException(name);
        }
        var config = OperatorDefaults.Create();
        var monitors = OutputDeviceCatalog.Capture(config);
        MonitorTopology.EnsureProfiles(config, monitors);
        var panel = new Views.SettingsWindow(new PlaylistStore());
        panel.LoadSettings(config);
        var actions = panel.SystemActions;
        foreach (int width in new[] { 510, 591 })
        {
            actions.Measure(new System.Windows.Size(width, double.PositiveInfinity));
            actions.Arrange(new System.Windows.Rect(0, 0, width, actions.DesiredSize.Height));
            var first = panel.UpdatesButton;
            var second = panel.ImportSettingsButton;
            var offset = second.TranslatePoint(new System.Windows.Point(), first);
            Assert(first.ActualHeight >= 38 && first.ActualHeight == second.ActualHeight
                && offset.Y == 0 && offset.X >= first.ActualWidth + 10
                && offset.X + second.ActualWidth <= width, "Разметка системных кнопок");
            foreach (var button in new[] { first, second })
            {
                var border = (System.Windows.Controls.Border)System.Windows.Media.VisualTreeHelper.GetChild(button, 0);
                Assert(border.Padding.Left >= 16 && border.Padding.Top >= 8, "Отступы системных кнопок");
            }
            DiagnosticLog.Write($"Система {width}: {first.ActualWidth} и {second.ActualWidth}, высота {first.ActualHeight}, интервал {offset.X - first.ActualWidth}.");
        }
        using var scene = new SharedMatrixScene(640, 360);
        using var renderer = new MatrixSceneRenderer(IntPtr.Zero, scene, config, randomSeed: 1212);
        using var output = Direct3D11Presenter.CreateOffscreen(scene);
        renderer.SetImage(new PreparedImage(Enumerable.Repeat((byte)245, 144).ToArray(), 16, 9, "test"));
        int tick = 0;
        foreach (var mode in new[]{ 0, 2, 1, 0, 2, 1 })
        {
            panel.VisualSelector.SelectedIndex = mode;
            if (tick < 720) panel.SignalHueSlider.Value = 40 + mode * 85;
            var draft = panel.ReadSettingsFromControls();
            Assert(draft.VisualMode == mode, $"Режим {mode} получен {draft.VisualMode}");
            Assert(Math.Abs(draft.SignalHue - (40 + mode * 85)) < 0.1, $"Спектр {mode} получен {draft.SignalHue}");
            draft.SnowSettles = tick >= 720;
            if (mode == 2)
                Assert(draft.SnowSettles && panel.RevealModes.Visibility == System.Windows.Visibility.Collapsed,
                    "Снегопад допускает кисть");
            Assert(panel.SystemSection.IsAncestorOf(panel.UpdatesButton), "Обновления вне системы");
            renderer.UpdateSettings(draft);
            for (int j = 0; j < 240; j++) renderer.RenderIfDue(false, TimeSpan.FromSeconds(++tick * 0.05));
            Assert(scene.InstanceCount > 0, "Пустая сцена");
            Assert(scene.Instances.Take(scene.InstanceCount).All(f => f.Glyph < scene.Atlas.GlyphCount), "Вне атласа");
            var pixels = output.ReadOffscreenFrame();
            Assert(pixels.Distinct().Count() > 8, "Однотонный кадр");
            DiagnosticLog.Write($"Режим {mode}, оседание {draft.SnowSettles}, экземпляры {scene.InstanceCount}.");
            if (tick == 720) panel.LoadSettings(SettingsFileCodec.DeserializeSettings(SettingsFileCodec.SerializeCurrentSettings(draft)));
        }
        Task.Run(TestDownloads).GetAwaiter().GetResult();
        DiagnosticLog.Write("Проверены режимы, память, пауза, продолжение, отмена, SHA-256 и возврат файлов.");
    }

    private sealed class ProgressSink(Action<long> report) : IProgress<long>
    {
        public void Report(long value) => report(value);
    }

    private sealed class Fixture : HttpMessageHandler
    {
        internal readonly byte[] Bytes = new byte[420000];
        internal bool Resumed;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage req, CancellationToken token)
        {
            var response = new HttpResponseMessage(HttpStatusCode.OK);
            if (req.RequestUri!.AbsoluteUri == ReleaseUpdate.Latest)
            {
                const string name = "WallpaperMatrix-99.0.0-portable-win-x64.zip";
                response.Content = new StringContent(JsonSerializer.Serialize(new { tag_name = "v99.0.0",
                    draft = false, prerelease = false, assets = new[] { new {name, size = Bytes.Length},
                    new {name = name + ".sha256", size = 100} } }));
            }
            else if (req.RequestUri.AbsoluteUri.EndsWith(".sha256"))
                response.Content = new StringContent(new string('0',64) + "  WallpaperMatrix-99.0.0-portable-win-x64.zip");
            else
            {
                int offset = (int)(req.Headers.Range?.Ranges.Single().From ?? 0);
                response.Content = new ByteArrayContent(Bytes, offset, Bytes.Length-offset);
                if (offset > 0)
                {
                    Resumed = true;
                    response.StatusCode = HttpStatusCode.PartialContent;
                    response.Content.Headers.ContentRange = new ContentRangeHeaderValue(offset, Bytes.Length-1, Bytes.Length);
                }
            }
            return Task.FromResult(response);
        }
    }

    private static async Task TestDownloads()
    {
        var folder = Directory.CreateDirectory(Path.Combine(PortableStorage.DataDirectory, "test-" + Guid.NewGuid().ToString("N"))).FullName;
        try
        {
            var fixture = new Fixture();
            new Random(7).NextBytes(fixture.Bytes);
            using var http = new HttpClient(fixture);
            var service = new ReleaseUpdate(http, folder);
            var info = await service.Check(default) ?? throw new InvalidDataException("Нет версии");
            var file = Path.Combine(folder, "test.zip");
            bool first = true;
            var progress = new ProgressSink(_ => { if (first) { service.Pause(); first = false; } });
            var task = service.Transfer(info, file, progress, default);
            for (int i=0; i<200 && !service.Paused; i++) await Task.Delay(10);
            if (!service.Paused || task.IsCompleted) throw new InvalidDataException("Нет паузы");
            service.Resume();
            await task.WaitAsync(TimeSpan.FromSeconds(10));
            if (!fixture.Resumed || !File.ReadAllBytes(file).SequenceEqual(fixture.Bytes))
                throw new InvalidDataException("Смещение загрузки");
            using var stop = new CancellationTokenSource();
            service.Pause();
            var cancel = service.Transfer(info, file, progress, stop.Token);
            stop.Cancel();
            try { await cancel; throw new InvalidDataException("Нет отмены"); }
            catch (OperationCanceledException) { service.Resume(); }
            try { await service.Download(info, progress, default); throw new IOException("Принята неверная сумма"); }
            catch (InvalidDataException ex) when (ex.Message.Contains("SHA-256")) { service.Discard(); }
            string old = Directory.CreateDirectory(Path.Combine(folder, "backup")).FullName;
            File.WriteAllText(Path.Combine(old,"README.txt"),"old");
            File.WriteAllText(Path.Combine(folder,"README.txt"),"new");
            ReleaseUpdate.Rollback(folder, old, ["README.txt"]);
            if (File.ReadAllText(Path.Combine(folder,"README.txt")) != "old") throw new IOException("Нет отката");
        }
        finally { Directory.Delete(folder, true); }
    }
}
