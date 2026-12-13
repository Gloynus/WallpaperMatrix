using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Net.Sockets;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text.Json;

namespace WallpaperMatrix.Services;

internal sealed record ReleaseInfo(string Tag, string Archive, long Size, string? Digest)
{
    internal string Url => $"https://github.com/Gloynus/WallpaperMatrix/releases/download/{Tag}/{Archive}";
}

internal sealed class ReleaseUpdate
{
    internal const string Latest = "https://api.github.com/repos/Gloynus/WallpaperMatrix/releases/latest";
    internal const string Binary = "WallpaperMatrix.exe";
    internal static readonly string[] PackageFiles =
    [
        Binary, "D3DCompiler_47_cor3.dll", "PenImc_cor3.dll", "PresentationNative_cor3.dll",
        "vcruntime140_cor3.dll", "wpfgfx_cor3.dll", "README.txt", "LICENSE.txt",
        "RELEASE_NOTES.txt", "PRIVACY.txt", "OPERATOR-REFERENCE.txt", "CODE_SIGNING_POLICY.txt",
        "THIRD-PARTY-NOTICES.txt"
    ];
    private static readonly HttpClient Client = CreateClient();
    private readonly HttpClient _client;
    private readonly string _work;
    private volatile TaskCompletionSource? _gate;
    internal bool Paused => _gate != null;
    internal void Pause() => _gate ??= new(TaskCreationOptions.RunContinuationsAsynchronously);
    internal void Resume() => Interlocked.Exchange(ref _gate, null)?.TrySetResult();

    internal ReleaseUpdate(HttpClient? client = null, string? root = null)
    {
        _client = client ?? Client;
        _work = Path.Combine(root ?? PortableStorage.ApplicationDirectory, ".wm-update-" + Guid.NewGuid().ToString("N"));
    }

    private static HttpClient CreateClient()
    {
        var handler = new SocketsHttpHandler { ConnectCallback = ConnectForUpdate };
        var client = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(45), MaxResponseContentBufferSize = 2097152 };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("WallpaperMatrix/" + AppVersion.Current);
        return client;
    }

    // Only the TCP connection is customized. The handler still owns proxy
    // selection, redirects, TLS negotiation and certificate validation.
    private static async ValueTask<Stream> ConnectForUpdate(
        SocketsHttpConnectionContext context, CancellationToken token)
    {
        var endpoint = context.DnsEndPoint;
        var socket = new Socket(SocketType.Stream, ProtocolType.Tcp);
        try
        {
            socket.NoDelay = true;
            try
            {
                await socket.ConnectAsync(endpoint, token).ConfigureAwait(false);
            }
            catch (SocketException ex) when (ex.SocketErrorCode == SocketError.AccessDenied
                && socket.AddressFamily == AddressFamily.InterNetworkV6 && Socket.OSSupportsIPv4
                && endpoint.AddressFamily != AddressFamily.InterNetworkV6)
            {
                socket.Dispose();
                token.ThrowIfCancellationRequested();
                DiagnosticLog.Write("Обновления: отказ 10013 на двухстековом сокете. Повтор по IPv4.");
                socket = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
                socket.NoDelay = true;
                await socket.ConnectAsync(endpoint.Host, endpoint.Port, token).ConfigureAwait(false);
            }
            return new NetworkStream(socket, ownsSocket: true);
        }
        catch
        {
            socket.Dispose();
            throw;
        }
    }

    internal async Task<ReleaseInfo?> Check(CancellationToken token)
    {
        using var response = await _client.GetAsync(Latest, token);
        if (response.StatusCode == HttpStatusCode.NotFound) throw new InvalidDataException("Публичный релиз пока недоступен.");
        response.EnsureSuccessStatusCode();
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync(token));
        var release = json.RootElement;
        string tag = release.GetProperty("tag_name").GetString() ?? "";
        if (release.GetProperty("draft").GetBoolean() || release.GetProperty("prerelease").GetBoolean()) return null;
        if (!Version.TryParse(tag.TrimStart('v'), out var version) || tag != "v" + version)
            throw new InvalidDataException("Неизвестный формат версии GitHub.");
        DiagnosticLog.Write($"Проверка обновлений GitHub: релиз {tag}, установлена {AppVersion.Current}.");
        if (version <= Version.Parse(AppVersion.Current)) return null;
        string name = $"WallpaperMatrix-{version}-portable-win-x64.zip";
        var assets = release.GetProperty("assets").EnumerateArray().ToArray();
        if (!assets.Any(a => a.GetProperty("name").GetString() == name + ".sha256") ||
            !assets.Any(a => a.GetProperty("name").GetString() == name))
            throw new InvalidDataException("Релиз ещё не содержит ZIP и SHA-256 для Windows x64.");
        var file = assets.Single(a => a.GetProperty("name").GetString() == name);
        long size = file.GetProperty("size").GetInt64();
        if (size is <= 0 or > 536870912) throw new InvalidDataException("Недопустимый размер обновления.");
        return new(tag, name, size, file.TryGetProperty("digest", out var d) ? d.GetString() : null);
    }

    internal async Task Download(ReleaseInfo release, IProgress<long> progress, CancellationToken token)
    {
        Directory.CreateDirectory(_work);
        string archive = Path.Combine(_work, "package.zip");
        var checksum = (await _client.GetStringAsync(release.Url + ".sha256", token)).Trim().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        if (checksum.Length != 2 || checksum[1] != release.Archive || checksum[0].Length != 64)
            throw new InvalidDataException("Неверный файл SHA-256.");
        if (release.Digest is not null && !string.Equals(release.Digest, "sha256:" + checksum[0], StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Контрольные суммы GitHub различаются.");
        await Transfer(release, archive, progress, token);
        await Verify(archive, checksum[0], token);
        await Unpack(archive, Path.Combine(_work, "new"), release.Tag[1..], token);
        await File.WriteAllTextAsync(Path.Combine(_work, "ready"), checksum[0], token);
    }

    internal async Task Transfer(ReleaseInfo release, string file, IProgress<long> progress, CancellationToken token)
    {
        byte[] buffer = new byte[131072];
        using var output = new FileStream(file, FileMode.Create, FileAccess.Write, FileShare.None, buffer.Length, true);
        while (output.Position < release.Size)
        {
            if (_gate is { } paused) await paused.Task.WaitAsync(token);
            using var request = new HttpRequestMessage(HttpMethod.Get, release.Url);
            if (output.Position > 0) request.Headers.Range = new RangeHeaderValue(output.Position, null);
            using var response = await _client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token);
            response.EnsureSuccessStatusCode();
            if (response.StatusCode == HttpStatusCode.PartialContent)
            {
                if (response.Content.Headers.ContentRange?.From != output.Position)
                    throw new InvalidDataException("Сервер вернул неверное смещение.");
            }
            else if (output.Position > 0) { output.SetLength(0); output.Position = 0; }
            await using var input = await response.Content.ReadAsStreamAsync(token);
            while (!Paused && output.Position < release.Size)
            {
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
                timeout.CancelAfter(TimeSpan.FromSeconds(30));
                int n = await input.ReadAsync(buffer, timeout.Token);
                if (n == 0 || output.Position + n > release.Size)
                    throw new InvalidDataException("Неполный или повреждённый архив.");
                await output.WriteAsync(buffer.AsMemory(0,n), token);
                progress.Report(output.Position);
            }
        }
        if (_gate is { } end) await end.Task.WaitAsync(token);
    }

    private static async Task Verify(string path, string expected, CancellationToken token)
    {
        await using var stream = File.OpenRead(path);
        string actual = Convert.ToHexString(await SHA256.HashDataAsync(stream, token));
        if (!actual.Equals(expected, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Проверка SHA-256 не пройдена. Обновление отклонено.");
    }

    internal static async Task Unpack(string archive, string target, string version, CancellationToken token)
    {
        Directory.CreateDirectory(target);
        using var zip = ZipFile.OpenRead(archive);
        long total = 0;
        foreach (var name in PackageFiles)
        {
            var entry = zip.Entries.SingleOrDefault(e => e.FullName.Replace('\\','/').Split('/').Last()
                .Equals(name, StringComparison.OrdinalIgnoreCase));
            if (entry == null || entry.Length > 536870912 - total)
                throw new InvalidDataException("Не найден или слишком велик файл " + name);
            total += entry.Length;
            await using var src = entry.Open();
            await using var dst = new FileStream(Path.Combine(target, name), FileMode.CreateNew, FileAccess.Write);
            await src.CopyToAsync(dst, token);
        }
        var meta = FileVersionInfo.GetVersionInfo(Path.Combine(target, Binary));
        if (meta.ProductName != "Wallpaper Matrix" || meta.ProductVersion != version)
            throw new InvalidDataException("Версия программы не совпадает с релизом.");
    }

    internal void Discard()
    {
        if (Directory.Exists(_work)) Directory.Delete(_work, true);
    }

    internal async Task Install()
    {
        string root = PortableStorage.ApplicationDirectory;
        string helper = Path.Combine(_work, "helper");
        Directory.CreateDirectory(helper);
        foreach (string name in PackageFiles.Where(f => !f.EndsWith(".txt")))
            File.Copy(Path.Combine(root, name), Path.Combine(helper, name), true);
        var start = new ProcessStartInfo(Path.Combine(helper, Binary))
        {
            UseShellExecute = false, WorkingDirectory = helper,
            ArgumentList = { "--commit-update", Environment.ProcessId.ToString() }
        };
        using var ack = new EventWaitHandle(false, EventResetMode.ManualReset, @"Local\WM4-" + Path.GetFileName(_work));
        using var installer = Process.Start(start) ?? throw new IOException("Не удалось запустить обновление.");
        if (!await Task.Run(() => ack.WaitOne(20000)))
            throw new IOException("Нет подтверждения от установщика. Программа не закрыта.");
    }

    // Only the copied executable can act as installer. No directory, file
    // names or arbitrary commands are accepted from the command line.
    internal static int Commit(int pid)
    {
        var helper = new DirectoryInfo(PortableStorage.ApplicationDirectory);
        if (helper.Name != "helper" || helper.Parent is not { } job ||
            !job.Name.StartsWith(".wm-update-", StringComparison.Ordinal) ||
            !Guid.TryParseExact(job.Name[11..], "N", out _) || job.Parent is not { } parent) return 2;
        string root = parent.FullName, work = job.FullName;
        string binary = Path.Combine(root, Binary);
        string backup = Path.Combine(work, "old");
        var replaced = new List<string>();
        Process? child = null;
        try
        {
            using var host = Process.GetProcessById(pid);
            if (!string.Equals(host.MainModule?.FileName, binary, StringComparison.OrdinalIgnoreCase)) return 3;
            using var ack = EventWaitHandle.OpenExisting(@"Local\WM4-" + job.Name);
            ack.Set();
            if (!host.WaitForExit(60000)) return 4;
        }
        catch (Exception ex) { DiagnosticLog.Write("Не удалось связаться с приложением.", ex); return 5; }
        try
        {
            Directory.CreateDirectory(backup);
            var info = FileVersionInfo.GetVersionInfo(Path.Combine(work, "new", Binary));
            if (!Version.TryParse(info.ProductVersion, out var next) || next <= Version.Parse(AppVersion.Current))
                throw new InvalidDataException("Недопустимая версия.");
            string archive = Path.Combine(work, "package.zip");
            Verify(archive, File.ReadAllText(Path.Combine(work, "ready")), default).GetAwaiter().GetResult();
            string payload = Path.Combine(work, "verified");
            Unpack(archive, payload, next.ToString(), default).GetAwaiter().GetResult();
            foreach (string name in PackageFiles.Reverse())
            {
                string live = Path.Combine(root, name);
                if (File.Exists(live)) File.Replace(Path.Combine(payload, name), live, Path.Combine(backup, name));
                else File.Move(Path.Combine(payload, name), live);
                replaced.Add(name);
            }
            string id = Guid.NewGuid().ToString("N");
            using var ready = new EventWaitHandle(false, EventResetMode.ManualReset, @"Local\WM4-ready-" + id);
            child = Process.Start(new ProcessStartInfo(binary) { WorkingDirectory = root, UseShellExecute = false,
                ArgumentList = { "--show-settings", "--updated", id } }) ?? throw new IOException();
            for (int i = 0; i < 120 && !child.HasExited; i++)
                if (ready.WaitOne(500))
                {
                    try { File.WriteAllText(Path.Combine(work, "complete"), "ok"); }
                    catch (IOException) { }
                    catch (UnauthorizedAccessException) { }
                    return 0;
                }
            throw new IOException("Новая версия не подтвердила запуск.");
        }
        catch (Exception ex)
        {
            DiagnosticLog.Write("Откат обновления.", ex);
            if (child is { HasExited:false }) { child.Kill(); child.WaitForExit(); }
            Rollback(root, backup, replaced);
            Process.Start(new ProcessStartInfo(binary) { WorkingDirectory = root, ArgumentList = { "--rollback", "--show-settings" } });
            return 1;
        }
    }

    internal static void Rollback(string root, string backup, List<string> replaced)
    {
        foreach (string name in Enumerable.Reverse(replaced))
        {
            string original = Path.Combine(backup, name);
            if (File.Exists(original)) File.Move(original, Path.Combine(root, name), true);
            else File.Delete(Path.Combine(root, name));
        }
    }

    internal static void CleanCompleted()
    {
        try
        {
            foreach (var folder in new DirectoryInfo(PortableStorage.ApplicationDirectory).EnumerateDirectories(".wm-update-*"))
                if (folder.LinkTarget == null && Guid.TryParseExact(folder.Name[11..], "N", out _)
                    && File.Exists(Path.Combine(folder.FullName, "complete"))) folder.Delete(true);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}
