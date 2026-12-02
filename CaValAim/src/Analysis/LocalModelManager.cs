using System.Diagnostics;
using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using CaValAim.Core;
using Godot;
using HttpClient = System.Net.Http.HttpClient;
using FileAccess = System.IO.FileAccess;
using Environment = System.Environment;

namespace CaValAim.Analysis;

public enum LocalModelTier { Light, Medium, Large }
public sealed record LocalModelFile(string FileName, long Size, string Sha256, string Url);
public sealed record LocalModelDefinition(LocalModelTier Tier, string Label, string Id, string Repository,
    IReadOnlyList<LocalModelFile> Files)
{
    public string LicenseId => "Apache-2.0";
    public string LicenseUrl => $"https://huggingface.co/{Repository}/resolve/main/LICENSE";
    public long TotalBytes => Files.Sum(file => file.Size);
}
public sealed record LocalModelRuntimeManifest(string Version, LocalModelFile Archive, string ServerEntryName,
    string LicenseUrl)
{
    public string LicenseId => "MIT";
}
public sealed record LocalModelStatus(bool Ready, string Error = "");
public sealed class LocalModelVerificationException : Exception
{
    public LocalModelVerificationException(string message) : base(message) { }
    public LocalModelVerificationException(string message, Exception inner) : base(message, inner) { }
}
public interface ILocalModelProcess : IDisposable
{
    bool HasExited { get; }
    string Diagnostics { get; }
    void Kill(bool entireProcessTree);
    Task WaitForExitAsync(CancellationToken cancellationToken = default);
}

/// <summary>Explicit, verified local AI payloads and an owned loopback llama-server. Construction has no side effects.</summary>
public sealed class LocalModelManager : IDisposable
{
    public static readonly IReadOnlyList<LocalModelDefinition> Catalog = Array.AsReadOnly(new[]
    {
        Model(LocalModelTier.Light, "LIGHT · Qwen2.5 0.5B", "qwen05", "Qwen/Qwen2.5-0.5B-Instruct-GGUF",
            "qwen2.5-0.5b-instruct-q4_k_m.gguf", 491400032, "74a4da8c9fdbcd15bd1f6d01d621410d31c6fc00986f5eb687824e7b93d7a9db"),
        Model(LocalModelTier.Medium, "MEDIUM · Qwen2.5 1.5B", "qwen15", "Qwen/Qwen2.5-1.5B-Instruct-GGUF",
            "qwen2.5-1.5b-instruct-q4_k_m.gguf", 1117320736, "6a1a2eb6d15622bf3c96857206351ba97e1af16c30d7a74ee38970e434e9407e"),
        new LocalModelDefinition(LocalModelTier.Large, "LARGE · Qwen2.5 7B", "qwen7", "Qwen/Qwen2.5-7B-Instruct-GGUF",
            new[]
            {
                new LocalModelFile("qwen2.5-7b-instruct-q4_k_m-00001-of-00002.gguf", 3993201344,
                    "dfce12e3862a5283ccfb88221b48480e58745165de856439950d0f22590580db",
                    "https://huggingface.co/Qwen/Qwen2.5-7B-Instruct-GGUF/resolve/main/qwen2.5-7b-instruct-q4_k_m-00001-of-00002.gguf"),
                new LocalModelFile("qwen2.5-7b-instruct-q4_k_m-00002-of-00002.gguf", 689872288,
                    "539cf93f78e887edea1c04e2d7d8cdaca9d01dae9c9025bcb8accbe29df3d72a",
                    "https://huggingface.co/Qwen/Qwen2.5-7B-Instruct-GGUF/resolve/main/qwen2.5-7b-instruct-q4_k_m-00002-of-00002.gguf"),
            }),
    });
    public static readonly LocalModelRuntimeManifest RuntimeManifest = new("b12868",
        new LocalModelFile("llama-b12868-bin-win-vulkan-x64.zip", 39467608,
            "1f752e73e83deb161133ab79538883525cfc18d8c84a37c4fb61f072ced213e0",
            "https://github.com/ggml-org/llama.cpp/releases/download/b12868/llama-b12868-bin-win-vulkan-x64.zip"),
        "llama-server.exe", "https://raw.githubusercontent.com/ggml-org/llama.cpp/b12868/LICENSE");

    readonly HttpClient http;
    readonly Func<ProcessStartInfo, ILocalModelProcess> startProcess;
    readonly TimeSpan healthPoll;
    readonly SemaphoreSlim downloadGate = new(1, 1), serverGate = new(1, 1), analysisGate = new(1, 1);
    readonly object processSync = new();
    CancellationTokenSource? downloadCts;
    ILocalModelProcess? server;
    string? serverModelPath;
    bool disposed;

    public string RootDirectory { get; }
    public int Revision { get; private set; }
    public double Progress { get; private set; }
    public string Status { get; private set; } = "No download running";
    public bool IsDownloading { get; private set; }
    public bool IsServerRunning
    {
        get { lock (processSync) return server != null && !server.HasExited; }
    }

    public LocalModelManager(string gameDirectory, HttpMessageHandler? handler = null,
        Func<ProcessStartInfo, ILocalModelProcess>? processFactory = null, TimeSpan? healthInterval = null)
    {
        if (string.IsNullOrWhiteSpace(gameDirectory)) throw new ArgumentException("A game folder is required", nameof(gameDirectory));
        RootDirectory = Path.Combine(Path.GetFullPath(gameDirectory), "local-ai");
        var socket = handler ?? new SocketsHttpHandler
        {
            AllowAutoRedirect = true, MaxAutomaticRedirections = 5, ConnectTimeout = TimeSpan.FromSeconds(15),
            AutomaticDecompression = DecompressionMethods.None,
        };
        http = new HttpClient(socket, disposeHandler: true) { Timeout = TimeSpan.FromSeconds(60) };
        http.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", $"CA-VAL-AIM/{AppInfo.Version} (optional local AI)");
        startProcess = processFactory ?? (info => new OwnedLlamaProcess(info));
        healthPoll = healthInterval ?? TimeSpan.FromMilliseconds(250);
    }

    static LocalModelDefinition Model(LocalModelTier tier, string label, string id, string repository,
        string file, long size, string hash)
    {
        string sizeId = repository.Split('-')[1].ToLowerInvariant();
        return new LocalModelDefinition(tier, label, id, repository, new[]
        {
            new LocalModelFile(file, size, hash, $"https://huggingface.co/{repository}/resolve/main/{file}"),
        });
    }

    public static LocalModelDefinition Definition(LocalModelTier tier) => Catalog[(int)tier];
    public static LocalModelTier? ParseTier(string? id) => id?.Trim().ToLowerInvariant() switch
    {
        "light" or "small" => LocalModelTier.Light,
        "medium" => LocalModelTier.Medium,
        "large" => LocalModelTier.Large,
        _ => null,
    };
    public static string TierId(LocalModelTier tier) => tier.ToString().ToLowerInvariant();

    public static string ArtifactPath(string root, string name)
    {
        if (string.IsNullOrWhiteSpace(name) || name is "." or ".." || name != Path.GetFileName(name)
            || Path.IsPathRooted(name) || name.Contains(':') || name.Contains('/') || name.Contains('\\'))
            throw new ArgumentException("Artifact name must be one safe file name", nameof(name));
        string fullRoot = Path.GetFullPath(root);
        string result = Path.GetFullPath(Path.Combine(fullRoot, name));
        if (!result.StartsWith(fullRoot.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar,
                StringComparison.OrdinalIgnoreCase)) throw new ArgumentException("Artifact escapes its managed folder", nameof(name));
        return result;
    }

    public static LocalModelVerificationException StorageFailure(string root, Exception inner) => new(
        $"Cannot write optional local AI files under {root}. Program Files is normally read-only: use a writable portable or per-user game folder, "
        + "or make an explicit administrator choice for a writable installation. CA-VAL-AIM never elevates silently or substitutes another folder.", inner);

    public string GetModelFolder(LocalModelTier tier) => GetModelFolder(Definition(tier));
    public string GetModelFolder(LocalModelDefinition model) => Path.Combine(RootDirectory, "models", ArtifactPath(RootDirectory, model.Id));
    public string GetModelPath(LocalModelTier tier) => GetModelPath(Definition(tier));
    public string GetModelPath(LocalModelDefinition model) => GetModelPath(model, model.Files[0]);
    public string GetModelPath(LocalModelDefinition model, LocalModelFile file) => ArtifactPath(GetModelFolder(model), file.FileName);
    public string GetLicensePath(LocalModelDefinition model) => Path.Combine(GetModelFolder(model), "LICENSE.txt");
    public string GetRuntimeDirectory(LocalModelRuntimeManifest runtime) => Path.Combine(RootDirectory, "runtime", ArtifactPath(RootDirectory, runtime.Version));
    public string GetRuntimeArchivePath(LocalModelRuntimeManifest runtime) =>
        Path.Combine(RootDirectory, "runtime-archives", ArtifactPath(RootDirectory, runtime.Version + ".zip"));

    static async Task<string> HashFile(string path, CancellationToken ct)
    {
        await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 20, true);
        return Convert.ToHexString(await SHA256.HashDataAsync(stream, ct).ConfigureAwait(false)).ToLowerInvariant();
    }

    static async Task VerifyFile(LocalModelFile file, string path, CancellationToken ct)
    {
        if (!File.Exists(path) || new FileInfo(path).Length != file.Size)
            throw new LocalModelVerificationException($"{file.FileName} is missing or has the wrong size");
        string hash = await HashFile(path, ct).ConfigureAwait(false);
        if (!hash.Equals(file.Sha256, StringComparison.OrdinalIgnoreCase))
            throw new LocalModelVerificationException($"{file.FileName} does not match its pinned SHA-256");
    }

    void Change(string status, double? progress = null)
    {
        Status = status;
        if (progress is { } value) Progress = Math.Clamp(value, 0, 1);
        Revision++;
        if (CmdLine.Dev && CmdLine.Has("--local-model-check")) GD.Print($"[local-ai-check] {Status} · {Progress:P0}");
    }

    public async Task<LocalModelStatus> CheckModelAsync(LocalModelTier tier, CancellationToken cancellationToken = default) =>
        await CheckModelAsync(Definition(tier), cancellationToken).ConfigureAwait(false);

    public async Task<LocalModelStatus> CheckModelAsync(LocalModelDefinition model, CancellationToken cancellationToken = default)
    {
        try
        {
            foreach (var file in model.Files) await VerifyFile(file, GetModelPath(model, file), cancellationToken).ConfigureAwait(false);
            string license = GetLicensePath(model);
            if (!File.Exists(license) || new FileInfo(license).Length < 20) return new LocalModelStatus(false, "Model LICENSE is missing");
            return new LocalModelStatus(true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or LocalModelVerificationException)
        {
            return new LocalModelStatus(false, e.Message);
        }
    }

    public bool HasModelFiles(LocalModelTier tier)
    {
        var model = Definition(tier);
        try { return model.Files.All(file => File.Exists(GetModelPath(model, file))
                && new FileInfo(GetModelPath(model, file)).Length == file.Size) && File.Exists(GetLicensePath(model)); }
        catch { return false; }
    }

    public bool HasRuntimeFiles(LocalModelRuntimeManifest runtime)
    {
        try { return File.Exists(Path.Combine(GetRuntimeDirectory(runtime), ".inventory.json")); }
        catch { return false; }
    }

    public static bool CanUse(string? tier)
    {
        var parsed = ParseTier(tier);
        if (parsed == null) return false;
        var manager = Default;
        return manager.HasModelFiles(parsed.Value) && manager.HasRuntimeFiles(RuntimeManifest);
    }

    async Task DownloadFile(LocalModelFile file, string destination, CancellationToken ct, Action<double>? progress = null)
    {
        if (File.Exists(destination))
        {
            try { await VerifyFile(file, destination, ct).ConfigureAwait(false); progress?.Invoke(1); return; }
            catch (LocalModelVerificationException) { }
        }
        Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
        string part = destination + ".part";
        bool completed = false;
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, file.Url);
            using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
            if (response.StatusCode == HttpStatusCode.NotFound) throw new LocalModelVerificationException($"HTTP 404 for {file.FileName}");
            response.EnsureSuccessStatusCode();
            if (response.Content.Headers.ContentLength > file.Size) throw new LocalModelVerificationException($"{file.FileName} exceeds its pinned size");
            await using var body = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
            await using var output = new FileStream(part, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 16, true);
            using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            var buffer = new byte[1 << 16];
            long total = 0;
            while (true)
            {
                int read;
                using (var idle = CancellationTokenSource.CreateLinkedTokenSource(ct))
                {
                    idle.CancelAfter(TimeSpan.FromSeconds(45));
                    read = await body.ReadAsync(buffer, idle.Token).ConfigureAwait(false);
                }
                if (read == 0) break;
                total += read;
                if (total > file.Size) throw new LocalModelVerificationException($"{file.FileName} exceeds its pinned size");
                sha.AppendData(buffer, 0, read);
                await output.WriteAsync(buffer.AsMemory(0, read), ct).ConfigureAwait(false);
                progress?.Invoke((double)total / file.Size);
            }
            await output.FlushAsync(ct).ConfigureAwait(false);
            await output.DisposeAsync().ConfigureAwait(false); // Windows cannot promote an exclusively open .part file.
            if (total != file.Size) throw new LocalModelVerificationException($"{file.FileName} ended at {total} of {file.Size} bytes");
            string hash = Convert.ToHexString(sha.GetHashAndReset()).ToLowerInvariant();
            if (!hash.Equals(file.Sha256, StringComparison.OrdinalIgnoreCase))
                throw new LocalModelVerificationException($"{file.FileName} failed SHA-256 verification");
            File.Move(part, destination, overwrite: true);
            completed = true;
        }
        finally
        {
            if (!completed && File.Exists(part)) File.Delete(part);
        }
    }

    async Task DownloadLicense(string url, string destination, CancellationToken ct)
    {
        if (File.Exists(destination) && new FileInfo(destination).Length >= 20) return;
        Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
        string part = destination + ".part";
        try
        {
            using var response = await http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
            response.EnsureSuccessStatusCode();
            if (response.Content.Headers.ContentLength > 1 << 20) throw new LocalModelVerificationException("License is unexpectedly large");
            string text = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            if (Encoding.UTF8.GetByteCount(text) > 1 << 20 || text.Trim().Length < 20)
                throw new LocalModelVerificationException("License response is invalid");
            await File.WriteAllTextAsync(part, text, new UTF8Encoding(false), ct).ConfigureAwait(false);
            File.Move(part, destination, overwrite: true);
        }
        finally { if (File.Exists(part)) File.Delete(part); }
    }

    public async Task<LocalModelStatus> DownloadModelAsync(LocalModelTier tier, CancellationToken cancellationToken = default) =>
        await DownloadModelAsync(Definition(tier), cancellationToken).ConfigureAwait(false);

    public async Task<LocalModelStatus> DownloadModelAsync(LocalModelDefinition model, CancellationToken cancellationToken = default)
    {
        foreach (var file in model.Files) _ = GetModelPath(model, file); // validate the full manifest before any request/write
        await downloadGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        downloadCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        IsDownloading = true;
        try
        {
            var existing = await CheckModelAsync(model, cancellationToken).ConfigureAwait(false);
            if (existing.Ready) { Change($"{model.Label} is already verified", 1); return existing; }
            Change($"Downloading {model.Label}", 0);
            for (int i = 0; i < model.Files.Count; i++)
            {
                var file = model.Files[i];
                int completed = i;
                await DownloadFile(file, GetModelPath(model, file), downloadCts.Token,
                    part => Change($"Downloading {model.Label} · file {completed + 1}/{model.Files.Count}",
                        (completed + part) / (model.Files.Count + 1))).ConfigureAwait(false);
            }
            await DownloadLicense(model.LicenseUrl, GetLicensePath(model), downloadCts.Token).ConfigureAwait(false);
            var status = await CheckModelAsync(model, downloadCts.Token).ConfigureAwait(false);
            if (!status.Ready) throw new LocalModelVerificationException(status.Error);
            Change($"{model.Label} verified · {model.TotalBytes:N0} bytes · Apache-2.0", 1);
            return status;
        }
        catch (UnauthorizedAccessException e) { Change("Local AI folder is not writable"); throw StorageFailure(RootDirectory, e); }
        catch (Exception e) { Change(e is OperationCanceledException ? "Download cancelled" : e.Message); throw; }
        finally { IsDownloading = false; downloadCts.Dispose(); downloadCts = null; downloadGate.Release(); }
    }

    public void CancelDownload()
    {
        try { downloadCts?.Cancel(); } catch { }
    }

    sealed record InventoryEntry(string Path, long Size, string Sha256);
    sealed record Inventory(LocalModelFile[] Entries);

    public async Task<bool> CheckRuntimeAsync(LocalModelRuntimeManifest runtime, CancellationToken cancellationToken = default)
    {
        try
        {
            string root = GetRuntimeDirectory(runtime);
            string inventoryPath = Path.Combine(root, ".inventory.json");
            if (!File.Exists(inventoryPath) || !File.Exists(Path.Combine(root, "LICENSE.llama.cpp.txt"))) return false;
            var entries = JsonSerializer.Deserialize<InventoryEntry[]>(await File.ReadAllTextAsync(inventoryPath, cancellationToken).ConfigureAwait(false));
            if (entries == null || entries.Length == 0) return false;
            foreach (var entry in entries)
            {
                string relative = entry.Path;
                if (string.IsNullOrWhiteSpace(relative)) return false;
                string path = SafeEntryPath(root, relative);
                if (!File.Exists(path) || new FileInfo(path).Length != entry.Size) return false;
                if ((await HashFile(path, cancellationToken).ConfigureAwait(false)) != entry.Sha256) return false;
            }
            return entries.Any(entry => entry.Path.Replace('\\', '/').EndsWith("/" + runtime.ServerEntryName, StringComparison.OrdinalIgnoreCase)
                || entry.Path.Equals(runtime.ServerEntryName, StringComparison.OrdinalIgnoreCase));
        }
        catch (OperationCanceledException) { throw; }
        catch { return false; }
    }

    static string SafeEntryPath(string root, string relative)
    {
        string normalized = relative.Replace('\\', '/');
        if (normalized.Length == 0 || normalized.StartsWith('/') || normalized.Contains(':')
            || normalized.Split('/').Any(part => part is "" or "." or "..")) throw new LocalModelVerificationException("Unsafe archive path");
        string fullRoot = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        string result = Path.GetFullPath(Path.Combine(fullRoot, normalized.Replace('/', Path.DirectorySeparatorChar)));
        if (!result.StartsWith(fullRoot, StringComparison.OrdinalIgnoreCase)) throw new LocalModelVerificationException("Archive path escapes staging");
        return result;
    }

    string FindServer(LocalModelRuntimeManifest runtime)
    {
        string root = GetRuntimeDirectory(runtime);
        var matches = Directory.Exists(root) ? Directory.EnumerateFiles(root, runtime.ServerEntryName, SearchOption.AllDirectories).ToArray() : Array.Empty<string>();
        if (matches.Length != 1) throw new LocalModelVerificationException("The verified llama-server executable is missing or ambiguous");
        return matches[0];
    }

    public async Task<string> DownloadRuntimeAsync(LocalModelRuntimeManifest runtime, CancellationToken cancellationToken = default)
    {
        _ = ArtifactPath(RootDirectory, runtime.ServerEntryName); // manifest traversal is rejected before network/writes
        await downloadGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        downloadCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        IsDownloading = true;
        string staging = GetRuntimeDirectory(runtime) + ".staging-" + Guid.NewGuid().ToString("N");
        try
        {
            if (await CheckRuntimeAsync(runtime, cancellationToken).ConfigureAwait(false))
            {
                Change($"llama.cpp {runtime.Version} is already verified", 1);
                return FindServer(runtime);
            }
            string archive = GetRuntimeArchivePath(runtime);
            await DownloadFile(runtime.Archive, archive, downloadCts.Token, part => Change($"Downloading llama.cpp {runtime.Version}", part)).ConfigureAwait(false);
            Directory.CreateDirectory(staging);
            var entries = new List<InventoryEntry>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            int serverEntries = 0;
            using (var zip = ZipFile.OpenRead(archive))
            {
                if (zip.Entries.Count > 512 || zip.Entries.Sum(entry => entry.Length) > 2L << 30)
                    throw new LocalModelVerificationException("Runtime archive exceeds extraction limits");
                foreach (var entry in zip.Entries)
                {
                    string name = entry.FullName.Replace('\\', '/');
                    bool directory = name.EndsWith('/');
                    string destination = SafeEntryPath(staging, directory ? name.TrimEnd('/') : name);
                    if (!seen.Add(destination)) throw new LocalModelVerificationException("Duplicate runtime archive entry");
                    uint unixType = ((uint)entry.ExternalAttributes >> 16) & 0xF000;
                    if (unixType == 0xA000) throw new LocalModelVerificationException("Runtime archive links are not accepted");
                    if (directory) { Directory.CreateDirectory(destination); continue; }
                    Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
                    await using var input = entry.Open();
                    await using var output = new FileStream(destination, FileMode.CreateNew, FileAccess.Write, FileShare.None);
                    await input.CopyToAsync(output, downloadCts.Token).ConfigureAwait(false);
                    output.Close();
                    string normalized = name.TrimStart('/');
                    if (normalized.Equals(runtime.ServerEntryName, StringComparison.OrdinalIgnoreCase)
                        || normalized.EndsWith("/" + runtime.ServerEntryName, StringComparison.OrdinalIgnoreCase)) serverEntries++;
                    entries.Add(new InventoryEntry(normalized, entry.Length, await HashFile(destination, downloadCts.Token).ConfigureAwait(false)));
                }
            }
            if (serverEntries != 1) throw new LocalModelVerificationException("Runtime must contain exactly one llama-server executable");
            await DownloadLicense(runtime.LicenseUrl, Path.Combine(staging, "LICENSE.llama.cpp.txt"), downloadCts.Token).ConfigureAwait(false);
            await File.WriteAllTextAsync(Path.Combine(staging, ".inventory.json"),
                JsonSerializer.Serialize(entries), downloadCts.Token).ConfigureAwait(false);
            string runtimeDir = GetRuntimeDirectory(runtime);
            if (Directory.Exists(runtimeDir)) Directory.Delete(runtimeDir, recursive: true);
            Directory.Move(staging, runtimeDir);
            File.Delete(archive);
            if (!await CheckRuntimeAsync(runtime, downloadCts.Token).ConfigureAwait(false))
                throw new LocalModelVerificationException("Runtime inventory verification failed after extraction");
            Change($"llama.cpp {runtime.Version} verified · MIT", 1);
            return FindServer(runtime);
        }
        catch (UnauthorizedAccessException e) { Change("Local AI folder is not writable"); throw StorageFailure(RootDirectory, e); }
        catch (Exception e)
        {
            Change(e is OperationCanceledException ? "Runtime download cancelled" : e.Message);
            try { if (File.Exists(GetRuntimeArchivePath(runtime))) File.Delete(GetRuntimeArchivePath(runtime)); } catch { }
            throw;
        }
        finally
        {
            try { if (Directory.Exists(staging)) Directory.Delete(staging, recursive: true); } catch { }
            IsDownloading = false;
            downloadCts.Dispose(); downloadCts = null; downloadGate.Release();
        }
    }

    public async Task<Uri> StartServerForAnalysisAsync(LocalModelDefinition model, LocalModelRuntimeManifest runtime,
        TimeSpan startupTimeout, CancellationToken cancellationToken = default)
    {
        await serverGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var modelStatus = await CheckModelAsync(model, cancellationToken).ConfigureAwait(false);
            if (!modelStatus.Ready) throw new LocalModelVerificationException(modelStatus.Error);
            if (!await CheckRuntimeAsync(runtime, cancellationToken).ConfigureAwait(false))
                throw new LocalModelVerificationException("llama.cpp is missing or failed inventory verification");
            string modelPath = GetModelPath(model);
            if (IsServerRunning && serverModelPath == modelPath) return new Uri("http://127.0.0.1:8765/");
            await StopRunningProcess().ConfigureAwait(false);
            string serverPath = FindServer(runtime);
            var info = new ProcessStartInfo
            {
                FileName = serverPath, WorkingDirectory = Path.GetDirectoryName(serverPath)!,
                UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true,
            };
            string[] args = { "--host", "127.0.0.1", "--port", "8765", "--model", modelPath, "--alias", "local",
                "--ctx-size", "4096", "--n-gpu-layers", "99", "--parallel", "1" };
            foreach (string arg in args) info.ArgumentList.Add(arg);
            lock (processSync) { server = startProcess(info); serverModelPath = modelPath; }
            Change("Loading local model…");
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(startupTimeout);
            while (true)
            {
                timeout.Token.ThrowIfCancellationRequested();
                lock (processSync)
                {
                    if (server == null || server.HasExited)
                        throw new LocalModelVerificationException("llama-server exited before becoming ready" + (server?.Diagnostics is { Length: > 0 } d ? $": {d}" : ""));
                }
                try
                {
                    using var response = await http.GetAsync("http://127.0.0.1:8765/health", timeout.Token).ConfigureAwait(false);
                    if (response.IsSuccessStatusCode) { Change("Local model ready"); return new Uri("http://127.0.0.1:8765/"); }
                }
                catch (HttpRequestException) { }
                await Task.Delay(healthPoll, timeout.Token).ConfigureAwait(false);
            }
        }
        catch { await StopRunningProcess().ConfigureAwait(false); throw; }
        finally { serverGate.Release(); }
    }

    async Task StopRunningProcess()
    {
        ILocalModelProcess? owned;
        lock (processSync) { owned = server; server = null; serverModelPath = null; }
        if (owned == null) return;
        try
        {
            if (!owned.HasExited) owned.Kill(entireProcessTree: true);
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            await owned.WaitForExitAsync(timeout.Token).ConfigureAwait(false);
        }
        catch { }
        finally { owned.Dispose(); Change("Local server stopped"); }
    }

    public async Task StopServerAsync()
    {
        await serverGate.WaitAsync().ConfigureAwait(false);
        try { await StopRunningProcess().ConfigureAwait(false); }
        finally { serverGate.Release(); }
    }

    public void DeleteModel(LocalModelTier tier)
    {
        if (IsDownloading || IsServerRunning) throw new InvalidOperationException("Stop downloads and local analysis before deleting a model");
        string folder = GetModelFolder(tier);
        string root = Path.GetFullPath(RootDirectory) + Path.DirectorySeparatorChar;
        if (!folder.StartsWith(root, StringComparison.OrdinalIgnoreCase)) throw new InvalidOperationException("Unsafe model folder");
        if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
        Change("Local model deleted", 0);
    }

    static LocalModelManager? shared;
    public static LocalModelManager Default
    {
        get
        {
            if (shared != null) return shared;
            string? process = Environment.ProcessPath;
            string folder;
            if (process != null && AppInfo.ExeNames.Any(name => name.Equals(Path.GetFileName(process), StringComparison.OrdinalIgnoreCase)))
                folder = Path.GetDirectoryName(process)!;
            else folder = ProjectSettings.GlobalizePath("res://");
            return shared = new LocalModelManager(folder);
        }
    }

    public static async Task<NimCoachFetch> FetchSelectedAsync(AppSettings settings, object request, int timeoutSeconds = 120)
    {
        settings = ProviderGateway.Snapshot(settings);
        var tier = ParseTier(settings.LocalModelTier) ?? throw new LocalModelVerificationException("Unknown local model tier");
        return await Default.FetchSelectedModelAsync(Definition(tier), RuntimeManifest, settings, request, timeoutSeconds).ConfigureAwait(false);
    }

    internal async Task<NimCoachFetch> FetchSelectedModelAsync(LocalModelDefinition model, LocalModelRuntimeManifest runtime, AppSettings settings, object request, int timeoutSeconds = 120)
    {
        settings = ProviderGateway.Snapshot(settings);
        var watch = Stopwatch.StartNew();
        await analysisGate.WaitAsync().ConfigureAwait(false);
        try
        {
            try
            {
                await StartServerForAnalysisAsync(model, runtime,
                    TimeSpan.FromSeconds(Math.Clamp(timeoutSeconds, 30, 180))).ConfigureAwait(false);
                var fetch = await ProviderGateway.FetchAsync(settings, request, timeoutSeconds).ConfigureAwait(false);
                return fetch with { Seconds = watch.Elapsed.TotalSeconds };
            }
            catch (Exception e)
            {
                string error = e is OperationCanceledException ? "Local AI cancelled" : e is LocalModelVerificationException ? e.Message : $"Local AI: {e.GetType().Name}";
                return new NimCoachFetch("", error, watch.Elapsed.TotalSeconds);
            }
            finally { await StopServerAsync().ConfigureAwait(false); }
        }
        finally { analysisGate.Release(); }
    }

    public static void StopDefault()
    {
        if (shared == null) return;
        try { shared.CancelDownload(); shared.StopServerAsync().GetAwaiter().GetResult(); } catch { }
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        CancelDownload();
        bool downloadsDrained = false;
        try
        {
            downloadsDrained = downloadGate.Wait(TimeSpan.FromSeconds(5));
            if (downloadsDrained) downloadGate.Release();
        }
        catch { }
        try { StopServerAsync().GetAwaiter().GetResult(); } catch { }
        bool analysisDrained = false;
        try
        {
            analysisDrained = analysisGate.Wait(TimeSpan.FromSeconds(5));
            if (analysisDrained) analysisGate.Release();
        }
        catch { }
        if (downloadsDrained) { http.Dispose(); downloadGate.Dispose(); }
        if (analysisDrained) analysisGate.Dispose();
        serverGate.Dispose();
        if (ReferenceEquals(shared, this)) shared = null;
    }
}

sealed class OwnedLlamaProcess : ILocalModelProcess
{
    readonly Process process;
    readonly StringBuilder diagnostics = new();
    public bool HasExited { get { try { return process.HasExited; } catch { return true; } } }
    public string Diagnostics { get { lock (diagnostics) return diagnostics.ToString(); } }
    public OwnedLlamaProcess(ProcessStartInfo info)
    {
        process = new Process { StartInfo = info, EnableRaisingEvents = true };
        process.OutputDataReceived += (_, e) => Append(e.Data);
        process.ErrorDataReceived += (_, e) => Append(e.Data);
        process.Start();
        process.BeginOutputReadLine(); process.BeginErrorReadLine();
    }
    void Append(string? line)
    {
        if (line == null) return;
        lock (diagnostics)
        {
            if (diagnostics.Length > 12000) diagnostics.Remove(0, 6000);
            diagnostics.AppendLine(line.Length > 500 ? line[..500] : line);
        }
    }
    public void Kill(bool entireProcessTree) { try { process.Kill(entireProcessTree); } catch { } }
    public async Task WaitForExitAsync(CancellationToken cancellationToken = default) => await process.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
    public void Dispose() => process.Dispose();
}
