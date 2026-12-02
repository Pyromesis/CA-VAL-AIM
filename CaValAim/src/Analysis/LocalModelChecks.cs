using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Text.Json;
using CaValAim.Core;

namespace CaValAim.Analysis;

/// <summary>Offline regression checks for the optional local model manager. No real network or server process is used.</summary>
public static class LocalModelChecks
{
    const string AbcHash = "ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad";

    /// <summary>Runs all checks and returns the number of failures.</summary>
    public static int Run(Action<string> report) =>
        Task.Run(() => RunAsync(report, Path.Combine(Path.GetTempPath(), "CaValAim.LocalModelChecks." + Guid.NewGuid().ToString("N"))))
            .GetAwaiter().GetResult();

    /// <summary>Runs all checks with an explicit disposable fixture directory.</summary>
    public static async Task<int> RunAsync(Action<string> report, string testDirectory)
    {
        int failures = 0;
        void Check(bool ok, string label)
        {
            if (!ok) failures++;
            report($"  {(ok ? "PASS" : "FAIL")} local models: {label}");
        }

        string game = Path.Combine(testDirectory, "game");
        var handler = new RecordingHandler();
        FakeProcess? process = null;
        ProcessStartInfo? serverStart = null;
        using var manager = new LocalModelManager(game, handler, startInfo =>
        {
            serverStart = startInfo;
            process = new FakeProcess();
            return process;
        }, TimeSpan.FromMilliseconds(1));

        try
        {
            CheckCatalog(Check);
            CheckPaths(Check, testDirectory);

            Check(!Directory.Exists(manager.RootDirectory) && Path.GetFileName(manager.RootDirectory) == "local-ai",
                "construction creates nothing; all optional payloads belong to the release-excluded local-ai folder");
            Directory.CreateDirectory(manager.GetModelFolder(LocalModelTier.Light));
            File.WriteAllText(manager.GetModelPath(LocalModelTier.Light) + ".part", "unfinished");
            var partialStatus = await manager.CheckModelAsync(LocalModelTier.Light);
            Check(!partialStatus.Ready && handler.Requests.Count == 0,
                "a .part file is not an installed model and status checks never use the network");

            var model = FixtureModel();
            handler.Responder = request => request.RequestUri!.AbsoluteUri switch
            {
                "https://models.invalid/fixture.gguf" => Bytes("abc"),
                "https://huggingface.co/fixtures/local/resolve/main/LICENSE" => Text(ApacheLicense),
                _ => new HttpResponseMessage(HttpStatusCode.NotFound),
            };
            var downloaded = await manager.DownloadModelAsync(model);
            Check(downloaded.Ready && File.Exists(manager.GetModelPath(model)) && File.Exists(manager.GetLicensePath(model))
                    && handler.Requests.Count == 2 && !File.Exists(manager.GetModelPath(model) + ".part"),
                "an explicit model download installs the verified GGUF and its Apache 2.0 LICENSE atomically");
            await manager.DownloadModelAsync(model);
            Check(handler.Requests.Count == 2, "verified model and license files are reused without another download");

            byte[] zip = RuntimeZip("bin/llama-server.exe", "abc");
            var runtime = FixtureRuntime("fixture", zip);
            handler.Responder = request => request.RequestUri!.AbsoluteUri switch
            {
                "https://runtime.invalid/fixture.zip" => Bytes(zip),
                "https://runtime.invalid/fixture.LICENSE" => Text(MitLicense),
                _ => new HttpResponseMessage(HttpStatusCode.NotFound),
            };
            string serverPath = await manager.DownloadRuntimeAsync(runtime);
            Check(File.Exists(serverPath) && await manager.CheckRuntimeAsync(runtime)
                    && serverPath == Path.Combine(manager.GetRuntimeDirectory(runtime), "bin", "llama-server.exe")
                    && File.Exists(Path.Combine(manager.GetRuntimeDirectory(runtime), "LICENSE.llama.cpp.txt"))
                    && !File.Exists(manager.GetRuntimeArchivePath(runtime)) && handler.Requests.Count == 4,
                "the separate runtime ZIP is size/hash verified, safely extracted and installed with its MIT LICENSE");
            await manager.DownloadRuntimeAsync(runtime);
            Check(handler.Requests.Count == 4, "an already verified llama-server runtime is not downloaded again");

            using (var cancelledCheck = new CancellationTokenSource())
            {
                cancelledCheck.Cancel();
                var cancellation = await Throws<OperationCanceledException>(() => manager.CheckRuntimeAsync(runtime, cancelledCheck.Token));
                Check(cancellation != null, "runtime verification propagates cancellation instead of reporting a valid install as invalid");
            }

            int beforeHealth = handler.Requests.Count;
            handler.Responder = request => request.RequestUri!.AbsoluteUri == "http://127.0.0.1:8765/health"
                ? Text("{}") : new HttpResponseMessage(HttpStatusCode.NotFound);
            Uri endpoint = await manager.StartServerForAnalysisAsync(model, runtime, TimeSpan.FromSeconds(1));
            string Argument(string name) => serverStart!.ArgumentList[serverStart.ArgumentList.IndexOf(name) + 1];
            Check(endpoint.AbsoluteUri == "http://127.0.0.1:8765/" && serverStart != null && process != null
                    && serverStart.FileName == serverPath && !serverStart.UseShellExecute && serverStart.CreateNoWindow
                    && Argument("--host") == "127.0.0.1" && Argument("--port") == "8765"
                    && Argument("--ctx-size") == "4096" && Argument("--n-gpu-layers") == "99"
                    && Argument("--model") == manager.GetModelPath(model)
                    && handler.Requests.Count == beforeHealth + 1
                    && handler.Requests[^1].RequestUri!.AbsoluteUri == "http://127.0.0.1:8765/health",
                "local analysis starts llama-server with the required loopback/model/GPU arguments and polls /health");
            var runningProcess = process;
            await manager.StopServerAsync();
            Check(runningProcess is { Killed: true, KilledTree: true, Disposed: true } && !manager.IsServerRunning,
                "stopping local analysis kills the whole server tree, waits for exit and disposes it");

            var stuck = new StuckProcess();
            using (var stoppingManager = new LocalModelManager(game, handler, _ => stuck, TimeSpan.FromMilliseconds(1)))
            {
                await stoppingManager.StartServerForAnalysisAsync(model, runtime, TimeSpan.FromSeconds(1));
                var stopwatch = Stopwatch.StartNew();
                await stoppingManager.StopServerAsync();
                stopwatch.Stop();
                Check(stuck.Disposed && stuck.WaitCancelled && stopwatch.Elapsed < TimeSpan.FromSeconds(8),
                    "a non-exiting server cannot hang shutdown; its bounded wait is cancelled and the process is disposed");
            }

            var secondModel = model with { Id = "second-fixture-model" };
            Directory.CreateDirectory(manager.GetModelFolder(secondModel));
            File.Copy(manager.GetModelPath(model), manager.GetModelPath(secondModel), overwrite: true);
            File.Copy(manager.GetLicensePath(model), manager.GetLicensePath(secondModel), overwrite: true);
            await manager.StartServerForAnalysisAsync(model, runtime, TimeSpan.FromSeconds(1));
            var healthRequested = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var releaseHealth = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            handler.AsyncResponder = async request =>
            {
                if (request.RequestUri!.AbsoluteUri != "http://127.0.0.1:8765/health")
                    return new HttpResponseMessage(HttpStatusCode.NotFound);
                healthRequested.TrySetResult();
                await releaseHealth.Task.ConfigureAwait(false);
                return Text("{}");
            };
            var secondStart = manager.StartServerForAnalysisAsync(secondModel, runtime, TimeSpan.FromSeconds(5));
            await Task.WhenAny(healthRequested.Task, Task.Delay(TimeSpan.FromSeconds(2)));
            Check(healthRequested.Task.IsCompleted, "the stop/startup race fixture reaches the second health poll");
            var stopDuringStartup = manager.StopServerAsync();
            var earlyStop = await Task.WhenAny(stopDuringStartup, Task.Delay(TimeSpan.FromMilliseconds(150)));
            Check(earlyStop != stopDuringStartup,
                "stopping waits for an in-flight startup instead of killing its process before the health poll completes");
            Check(!process!.Killed,
                "a concurrent stop cannot kill the new process before startup releases the gate");
            releaseHealth.TrySetResult();
            try { await secondStart; }
            catch (Exception e) { Check(false, "an in-flight startup survives a concurrent stop request: " + e.GetType().Name); }
            await stopDuringStartup;
            Check(!manager.IsServerRunning, "the queued stop still shuts down the server after startup finishes");
            handler.AsyncResponder = null;

            var sharedField = typeof(LocalModelManager).GetField("shared", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic)!;
            object? previousShared = sharedField.GetValue(null);
            using var loopback = new LoopbackCoach();
            using (var sharedManager = new LocalModelManager(game, new HttpClientHandler(), _ => new FakeProcess(), TimeSpan.FromMilliseconds(1)))
            {
                sharedField.SetValue(null, sharedManager);
                try
                {
                    var privacySettings = new AppSettings { AiProvider = "local", LocalModelTier = "light" };
                    loopback.HealthDelay = TimeSpan.FromMilliseconds(400);
                    var privacyCall = FetchModel(sharedManager, model, runtime, privacySettings, new { fixture = "snapshot" });
                    await Task.Delay(75);
                    privacySettings.AiProvider = "unknown";
                    var privacyFetch = await privacyCall;
                    Check(privacyFetch.Error.Length == 0 && privacyFetch.Content.Contains("Measured loopback", StringComparison.Ordinal),
                        "provider and credentials are snapshotted at request initiation and cannot switch to hosted AI during local startup" +
                        (privacyFetch.Error.Length == 0 ? "" : $" [actual: {privacyFetch.Error}]"));

                    loopback.HealthDelay = TimeSpan.Zero;
                    loopback.CompletionDelay = TimeSpan.FromMilliseconds(400);
                    var firstSettings = new AppSettings { AiProvider = "local", LocalModelTier = "light" };
                    var secondSettings = new AppSettings { AiProvider = "local", LocalModelTier = "light" };
                    var firstCall = FetchModel(sharedManager, model, runtime, firstSettings, new { fixture = "first" });
                    var secondCall = FetchModel(sharedManager, model, runtime, secondSettings, new { fixture = "second" });
                    var overlaps = await Task.WhenAll(firstCall, secondCall);
                    Check(loopback.MaxActive == 1 && overlaps.All(fetch => fetch.Error.Length == 0),
                        "overlapping local analyses are serialized so one request cannot kill another request's llama-server" +
                        $" [actual: maxActive={loopback.MaxActive}, errors={string.Join(" | ", overlaps.Select(fetch => fetch.Error))}]");
                }
                finally { sharedField.SetValue(null, previousShared); }
            }

            var badSize = FixtureRuntime("bad-size", zip);
            badSize = badSize with { Archive = badSize.Archive with { Size = zip.Length - 1 } };
            handler.Responder = _ => Bytes(zip);
            var sizeError = await Throws<LocalModelVerificationException>(() => manager.DownloadRuntimeAsync(badSize));
            Check(sizeError != null && !Directory.Exists(manager.GetRuntimeDirectory(badSize))
                    && !File.Exists(manager.GetRuntimeArchivePath(badSize) + ".part"),
                "an oversized runtime response is rejected and never promoted from .part");

            var badHash = FixtureRuntime("bad-hash", zip);
            badHash = badHash with { Archive = badHash.Archive with { Sha256 = new string('0', 64) } };
            handler.Responder = _ => Bytes(zip);
            var hashError = await Throws<LocalModelVerificationException>(() => manager.DownloadRuntimeAsync(badHash));
            Check(hashError != null && !Directory.Exists(manager.GetRuntimeDirectory(badHash))
                    && !File.Exists(manager.GetRuntimeArchivePath(badHash) + ".part"),
                "a same-size hash mismatch is rejected and never promoted from .part");

            var cancel = FixtureRuntime("cancel", zip);
            handler.Responder = _ => new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StreamContent(new BlockingStream(zip)),
            };
            using (var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(30)))
            {
                var cancelled = await Throws<OperationCanceledException>(() => manager.DownloadRuntimeAsync(cancel, cancellationToken: cts.Token));
                Check(cancelled != null && !Directory.Exists(manager.GetRuntimeDirectory(cancel))
                        && !File.Exists(manager.GetRuntimeArchivePath(cancel) + ".part"),
                    "cancelling an in-progress runtime download leaves no accepted runtime or partial archive");
            }

            var disposeRuntime = FixtureRuntime("dispose-during-download", zip);
            handler.Responder = _ => new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StreamContent(new BlockingStream(zip)),
            };
            var disposingManager = new LocalModelManager(game, handler);
            var activeDownload = disposingManager.DownloadRuntimeAsync(disposeRuntime);
            for (int i = 0; i < 200 && !disposingManager.IsDownloading; i++) await Task.Delay(5);
            disposingManager.Dispose();
            var completedDownload = await Task.WhenAny(activeDownload, Task.Delay(TimeSpan.FromSeconds(2)));
            Exception? disposalError = null;
            try { await activeDownload; }
            catch (OperationCanceledException) { }
            catch (Exception e) { disposalError = e; }
            Check(completedDownload == activeDownload && disposalError == null,
                "disposing during a download cancels and awaits its cleanup before releasing HTTP and semaphore resources");

            var missingRuntime = FixtureRuntime("missing", zip);
            int beforeMissingCheck = handler.Requests.Count;
            var missingStatus = await manager.CheckRuntimeAsync(missingRuntime);
            var missingError = await Throws<LocalModelVerificationException>(() =>
                manager.StartServerForAnalysisAsync(model, missingRuntime, TimeSpan.FromSeconds(1)));
            Check(!missingStatus && missingError != null && handler.Requests.Count == beforeMissingCheck,
                "analysis does not silently download a missing runtime or accept missing files");

            var traversal = FixtureRuntime("bad-manifest-path", zip) with { ServerEntryName = "../escape.exe" };
            int beforeTraversal = handler.Requests.Count;
            var traversalError = await Throws<ArgumentException>(() => manager.DownloadRuntimeAsync(traversal));
            Check(traversalError != null && handler.Requests.Count == beforeTraversal
                    && !File.Exists(Path.Combine(testDirectory, "escape.exe")),
                "runtime manifest path traversal is rejected before any request or file write");

            byte[] slipZip = RuntimeZip("../escape.exe", "bad");
            var zipSlip = FixtureRuntime("zip-slip", slipZip);
            handler.Responder = request => request.RequestUri!.AbsoluteUri == zipSlip.Archive.Url
                ? Bytes(slipZip) : Text(MitLicense);
            var zipSlipError = await Throws<LocalModelVerificationException>(() => manager.DownloadRuntimeAsync(zipSlip));
            Check(zipSlipError != null && !File.Exists(Path.Combine(testDirectory, "escape.exe"))
                    && !Directory.Exists(manager.GetRuntimeDirectory(zipSlip)),
                "a verified but malicious ZIP cannot escape the staging directory");

            File.WriteAllText(serverPath, "tampered");
            Check(!await manager.CheckRuntimeAsync(runtime),
                "the local extraction inventory detects a modified llama-server without network access");

            var storageError = LocalModelManager.StorageFailure(@"C:\Program Files\CA-VAL-AIM\local-ai",
                new UnauthorizedAccessException("denied"));
            Check(storageError.Message.Contains("Program Files", StringComparison.OrdinalIgnoreCase)
                    && storageError.Message.Contains("portable", StringComparison.OrdinalIgnoreCase)
                    && storageError.Message.Contains("per-user", StringComparison.OrdinalIgnoreCase)
                    && storageError.Message.Contains("administrator", StringComparison.OrdinalIgnoreCase)
                    && !storageError.Message.Contains("AppData", StringComparison.OrdinalIgnoreCase),
                "Program Files failures request a writable portable/per-user game folder or explicit administrator action, never a silent fallback");
        }
        catch (Exception e)
        {
            Check(false, "unexpected check exception: " + e);
        }
        finally
        {
            try { if (Directory.Exists(testDirectory)) Directory.Delete(testDirectory, recursive: true); } catch { }
        }
        return failures;
    }

    static void CheckCatalog(Action<bool, string> Check)
    {
        var catalog = LocalModelManager.Catalog;
        Check(catalog.Count == 3 && catalog.Select(m => m.Tier).SequenceEqual(new[]
                { LocalModelTier.Light, LocalModelTier.Medium, LocalModelTier.Large })
                && catalog.Select(m => m.Files.Count).SequenceEqual(new[] { 1, 1, 2 }),
            "catalog offers exactly light, medium and split large models");
        Check(FileIs(catalog[0].Files[0], "qwen2.5-0.5b-instruct-q4_k_m.gguf", 491400032,
                "74a4da8c9fdbcd15bd1f6d01d621410d31c6fc00986f5eb687824e7b93d7a9db",
                "https://huggingface.co/Qwen/Qwen2.5-0.5B-Instruct-GGUF/resolve/main/qwen2.5-0.5b-instruct-q4_k_m.gguf")
                && catalog[0].Repository == "Qwen/Qwen2.5-0.5B-Instruct-GGUF"
                && catalog[0].LicenseUrl == "https://huggingface.co/Qwen/Qwen2.5-0.5B-Instruct-GGUF/resolve/main/LICENSE",
            "light manifest has the exact GGUF size, SHA-256, URL and LICENSE URL");
        Check(FileIs(catalog[1].Files[0], "qwen2.5-1.5b-instruct-q4_k_m.gguf", 1117320736,
                "6a1a2eb6d15622bf3c96857206351ba97e1af16c30d7a74ee38970e434e9407e",
                "https://huggingface.co/Qwen/Qwen2.5-1.5B-Instruct-GGUF/resolve/main/qwen2.5-1.5b-instruct-q4_k_m.gguf")
                && catalog[1].Repository == "Qwen/Qwen2.5-1.5B-Instruct-GGUF"
                && catalog[1].LicenseUrl == "https://huggingface.co/Qwen/Qwen2.5-1.5B-Instruct-GGUF/resolve/main/LICENSE",
            "medium manifest has the exact GGUF size, SHA-256, URL and LICENSE URL");
        Check(FileIs(catalog[2].Files[0], "qwen2.5-7b-instruct-q4_k_m-00001-of-00002.gguf", 3993201344,
                "dfce12e3862a5283ccfb88221b48480e58745165de856439950d0f22590580db",
                "https://huggingface.co/Qwen/Qwen2.5-7B-Instruct-GGUF/resolve/main/qwen2.5-7b-instruct-q4_k_m-00001-of-00002.gguf")
                && FileIs(catalog[2].Files[1], "qwen2.5-7b-instruct-q4_k_m-00002-of-00002.gguf", 689872288,
                "539cf93f78e887edea1c04e2d7d8cdaca9d01dae9c9025bcb8accbe29df3d72a",
                "https://huggingface.co/Qwen/Qwen2.5-7B-Instruct-GGUF/resolve/main/qwen2.5-7b-instruct-q4_k_m-00002-of-00002.gguf")
                && catalog[2].Repository == "Qwen/Qwen2.5-7B-Instruct-GGUF"
                && catalog[2].LicenseUrl == "https://huggingface.co/Qwen/Qwen2.5-7B-Instruct-GGUF/resolve/main/LICENSE",
            "large manifest has both exact split sizes, SHA-256 hashes, URLs and LICENSE URL");
        Check(catalog.All(m => m.LicenseId == "Apache-2.0" && m.Files.All(f => f.Size > 0 && f.Sha256.Length == 64)),
            "every model declares Apache 2.0 and positive sizes with full hashes; no runtime binary is bundled in the model catalog");

        var runtime = LocalModelManager.RuntimeManifest;
        Check(runtime.Version == "b12868" && runtime.ServerEntryName == "llama-server.exe"
                && FileIs(runtime.Archive, "llama-b12868-bin-win-vulkan-x64.zip", 39467608,
                "1f752e73e83deb161133ab79538883525cfc18d8c84a37c4fb61f072ced213e0",
                "https://github.com/ggml-org/llama.cpp/releases/download/b12868/llama-b12868-bin-win-vulkan-x64.zip")
                && runtime.LicenseUrl == "https://raw.githubusercontent.com/ggml-org/llama.cpp/b12868/LICENSE"
                && runtime.LicenseId == "MIT",
            "pinned b12868 Vulkan runtime has the verified official ZIP metadata and pinned MIT LICENSE URL");
    }

    static void CheckPaths(Action<bool, string> Check, string root)
    {
        bool contained = LocalModelManager.ArtifactPath(root, "model.gguf") == Path.Combine(Path.GetFullPath(root), "model.gguf");
        string[] invalid = { "", ".", "..", "../model", @"..\model", "dir/model", @"dir\model", "/model", @"C:\model", "bad:name" };
        foreach (string name in invalid)
        {
            try { LocalModelManager.ArtifactPath(root, name); contained = false; } catch (ArgumentException) { }
        }
        Check(contained, "artifact paths stay in their managed folder and reject rooted, nested, empty and traversal names");
    }

    static bool FileIs(LocalModelFile file, string name, long size, string hash, string url) =>
        file.FileName == name && file.Size == size && file.Sha256 == hash && file.Url == url;

    static Task<NimCoachFetch> FetchModel(LocalModelManager manager, LocalModelDefinition model, LocalModelRuntimeManifest runtime, AppSettings settings, object request)
    {
        var method = typeof(LocalModelManager).GetMethod("FetchSelectedModelAsync",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public);
        if (method == null) return Task.FromResult(new NimCoachFetch("", "missing model-specific analysis path", 0));
        return (Task<NimCoachFetch>)method.Invoke(manager, new object[] { model, runtime, settings, request, 120 })!;
    }

    static LocalModelDefinition FixtureModel() => new(LocalModelTier.Light, "Offline fixture", "fixture-model", "fixtures/local",
        new[] { new LocalModelFile("fixture.gguf", 3, AbcHash, "https://models.invalid/fixture.gguf") });

    static LocalModelRuntimeManifest FixtureRuntime(string version, byte[] archive) => new(version,
        new LocalModelFile(version + ".zip", archive.Length, Convert.ToHexString(SHA256.HashData(archive)).ToLowerInvariant(),
            "https://runtime.invalid/" + version + ".zip"),
        "llama-server.exe", "https://runtime.invalid/" + version + ".LICENSE");

    static byte[] RuntimeZip(string serverEntry, string serverText)
    {
        using var memory = new MemoryStream();
        using (var zip = new ZipArchive(memory, ZipArchiveMode.Create, leaveOpen: true))
        {
            void Entry(string name, string text)
            {
                var entry = zip.CreateEntry(name);
                using var writer = new StreamWriter(entry.Open(), Encoding.ASCII);
                writer.Write(text);
            }
            Entry(serverEntry, serverText);
            Entry("bin/ggml.dll", "fixture dll");
        }
        return memory.ToArray();
    }

    static HttpResponseMessage Bytes(string text) => Bytes(Encoding.ASCII.GetBytes(text));
    static HttpResponseMessage Bytes(byte[] bytes) => new(HttpStatusCode.OK) { Content = new ByteArrayContent(bytes) };
    static HttpResponseMessage Text(string text) => new(HttpStatusCode.OK) { Content = new StringContent(text, Encoding.UTF8) };

    static async Task<T?> Throws<T>(Func<Task> action) where T : Exception
    {
        try { await action(); return null; } catch (T e) { return e; }
    }

    const string ApacheLicense = "Apache License\nVersion 2.0, January 2004\nhttps://www.apache.org/licenses/\n";
    const string MitLicense = "MIT License\n\nPermission is hereby granted, free of charge, to any person obtaining a copy\n";

    sealed class RecordingHandler : HttpMessageHandler
    {
        public List<HttpRequestMessage> Requests { get; } = new();
        public Func<HttpRequestMessage, HttpResponseMessage> Responder { get; set; } = _ => new(HttpStatusCode.NotFound);
        public Func<HttpRequestMessage, Task<HttpResponseMessage>>? AsyncResponder { get; set; }
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests.Add(request);
            if (AsyncResponder != null) return await AsyncResponder(request).ConfigureAwait(false);
            return Responder(request);
        }
    }

    sealed class FakeProcess : ILocalModelProcess
    {
        public bool HasExited { get; private set; }
        public string Diagnostics => "";
        public bool Killed { get; private set; }
        public bool KilledTree { get; private set; }
        public bool Disposed { get; private set; }
        public void Kill(bool entireProcessTree) { Killed = true; KilledTree = entireProcessTree; HasExited = true; }
        public Task WaitForExitAsync(CancellationToken cancellationToken) => Task.CompletedTask;
        public void Dispose() => Disposed = true;
    }

    sealed class StuckProcess : ILocalModelProcess
    {
        public bool HasExited => false;
        public string Diagnostics => "fixture ignores Kill";
        public bool Disposed { get; private set; }
        public bool WaitCancelled { get; private set; }
        public void Kill(bool entireProcessTree) { }
        public async Task WaitForExitAsync(CancellationToken cancellationToken)
        {
            try { await Task.Delay(TimeSpan.FromSeconds(10), cancellationToken); }
            catch (OperationCanceledException) { WaitCancelled = true; throw; }
        }
        public void Dispose() => Disposed = true;
    }

    /// <summary>Real loopback-only HTTP fixture for provider snapshots and overlapping local analyses.</summary>
    sealed class LoopbackCoach : IDisposable
    {
        readonly HttpListener listener = new();
        readonly object sync = new();
        int active;
        public int MaxActive { get; private set; }
        public TimeSpan HealthDelay { get; set; }
        public TimeSpan CompletionDelay { get; set; } = TimeSpan.FromMilliseconds(250);

        public LoopbackCoach()
        {
            listener.Prefixes.Add("http://127.0.0.1:8765/");
            listener.Start();
            _ = Receive();
        }

        async Task Receive()
        {
            while (listener.IsListening)
            {
                HttpListenerContext context;
                try { context = await listener.GetContextAsync(); }
                catch (HttpListenerException) { break; }
                catch (ObjectDisposedException) { break; }
                _ = Respond(context);
            }
        }

        async Task Respond(HttpListenerContext context)
        {
            string path = context.Request.Url!.AbsolutePath;
            if (path == "/health")
            {
                if (HealthDelay > TimeSpan.Zero) await Task.Delay(HealthDelay);
                Write(context, "{}");
                return;
            }
            if (path != "/v1/chat/completions") { Write(context, "not found", 404); return; }
            lock (sync) { active++; MaxActive = Math.Max(MaxActive, active); }
            try
            {
                await Task.Delay(CompletionDelay);
                string content = "{\"summary\":\"Measured loopback\",\"evidence\":[\"fixture\"],\"tasks\":[]}";
                string json = "{\"choices\":[{\"message\":{\"role\":\"assistant\",\"content\":" + JsonSerializer.Serialize(content) + "}}]}";
                Write(context, json);
            }
            finally { lock (sync) active--; }
        }

        static void Write(HttpListenerContext context, string text, int status = 200)
        {
            try
            {
                byte[] bytes = Encoding.UTF8.GetBytes(text);
                context.Response.StatusCode = status;
                context.Response.ContentType = "application/json";
                context.Response.ContentLength64 = bytes.Length;
                context.Response.OutputStream.Write(bytes, 0, bytes.Length);
                context.Response.Close();
            }
            catch { }
        }

        public void Dispose() { try { listener.Stop(); } catch { } listener.Close(); }
    }

    /// <summary>Returns one small chunk, then waits until the download's cancellation token fires.</summary>
    sealed class BlockingStream : Stream
    {
        readonly byte[] data;
        bool sent;
        public BlockingStream(byte[] data) => this.data = data;
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => data.Length;
        public override long Position { get => 0; set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            if (!sent)
            {
                sent = true;
                data.CopyTo(buffer);
                return data.Length;
            }
            await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
            return 0;
        }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
