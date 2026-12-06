using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace StoneLauncher.Core;

public enum ModLoaderKind
{
    Vanilla,
    Fabric,
    Forge,
    NeoForge
}

public sealed class LauncherConfig
{
    public string Username { get; set; } = "ALANABRELEK";
    public string GameVersion { get; set; } = "1.21.3";
    public string Loader { get; set; } = "Forge";
    public string? ServerAddress { get; set; }
    public int RamMb { get; set; } = 3072;
    public string JavaExePath { get; set; } = string.Empty;

    public static string GetDefaultGameDirectory()
    {
        string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        return Path.Combine(appData, ".stone_minecraft");
    }

    public static string GetConfigPath(string gameDirectory) =>
        Path.Combine(gameDirectory, "launcher_config.json");

    public static List<string> LoadAvailableVersions(string gameDirectory)
    {
        var versions = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "26.3",
            "26.2",
            "26.1",
            "1.21.4",
            "1.21.3",
            "1.21.2",
            "1.21.1",
            "1.21",
            "1.20.6",
            "1.20.4",
            "1.20.2",
            "1.20.1",
            "1.19.4",
            "1.19.2",
            "1.18.2",
            "1.17.1",
            "1.16.5",
            "1.15.2",
            "1.14.4",
            "1.12.2",
            "1.8.9"
        };

        string versionsDir = Path.Combine(gameDirectory, "versions");
        if (Directory.Exists(versionsDir))
        {
            foreach (string dir in Directory.GetDirectories(versionsDir))
            {
                string folderName = Path.GetFileName(dir);
                if (!string.IsNullOrWhiteSpace(folderName))
                {
                    versions.Add(folderName);
                }
            }
        }

        return versions
            .OrderByDescending(v => v, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public static LauncherConfig LoadOrCreate(string gameDirectory)
    {
        Directory.CreateDirectory(gameDirectory);
        string path = GetConfigPath(gameDirectory);

        if (!File.Exists(path))
        {
            var fresh = new LauncherConfig
            {
                JavaExePath = FindBestJavaExecutable(gameDirectory, "1.21.3")
            };
            fresh.Save(gameDirectory);
            return fresh;
        }

        try
        {
            string json = File.ReadAllText(path);
            var loaded = JsonSerializer.Deserialize<LauncherConfig>(json) ?? new LauncherConfig();
            if (string.IsNullOrWhiteSpace(loaded.JavaExePath) ||
                loaded.JavaExePath.Contains("Program Files (x86)", StringComparison.OrdinalIgnoreCase))
            {
                loaded.JavaExePath = FindBestJavaExecutable(gameDirectory, loaded.GameVersion);
            }
            return loaded;
        }
        catch
        {
            return new LauncherConfig
            {
                JavaExePath = FindBestJavaExecutable(gameDirectory, "1.21.3")
            };
        }
    }

    public void Save(string gameDirectory)
    {
        Directory.CreateDirectory(gameDirectory);
        string path = GetConfigPath(gameDirectory);
        var options = new JsonSerializerOptions { WriteIndented = true };
        File.WriteAllText(path, JsonSerializer.Serialize(this, options));
    }

    public static string FindBestJavaExecutable(string? gameDirectory = null, string? gameVersion = null)
    {
        int preferredMajor = GuessPreferredJavaMajor(gameVersion);
        var found64Bit = new List<string>();

        string programFiles64 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        var searchRoots = new List<string>();

        if (!string.IsNullOrWhiteSpace(gameDirectory))
        {
            string runtimeDir = Path.Combine(gameDirectory, "runtime");
            if (Directory.Exists(runtimeDir))
                searchRoots.Add(runtimeDir);
        }

        foreach (string folder in new[]
                 {
                     Path.Combine(programFiles64, "Java"),
                     Path.Combine(programFiles64, "Eclipse Adoptium"),
                     Path.Combine(programFiles64, "Microsoft"),
                     Path.Combine(programFiles64, "BellSoft"),
                     Path.Combine(programFiles64, "Zulu")
                 })
        {
            if (Directory.Exists(folder))
                searchRoots.Add(folder);
        }

        foreach (string root in searchRoots)
        {
            foreach (string exe in Directory.EnumerateFiles(root, "javaw.exe", new EnumerationOptions
                     {
                         RecurseSubdirectories = true,
                         MaxRecursionDepth = 6,
                         IgnoreInaccessible = true
                     }))
            {
                if (File.Exists(exe) && !exe.Contains("Program Files (x86)", StringComparison.OrdinalIgnoreCase))
                    found64Bit.Add(exe);
            }
        }

        if (found64Bit.Count > 0)
        {
            string? exactMajor = found64Bit.FirstOrDefault(p =>
                p.Contains($"-{preferredMajor}", StringComparison.OrdinalIgnoreCase) ||
                p.Contains($"jdk-{preferredMajor}", StringComparison.OrdinalIgnoreCase) ||
                p.Contains($"jre{preferredMajor}", StringComparison.OrdinalIgnoreCase) ||
                p.Contains($"java-{preferredMajor}", StringComparison.OrdinalIgnoreCase) ||
                p.Contains($"\\{preferredMajor}\\", StringComparison.OrdinalIgnoreCase));

            return exactMajor ?? found64Bit[0];
        }

        string fallback64 = Path.Combine(programFiles64, "Java", "bin", "javaw.exe");
        return File.Exists(fallback64) ? fallback64 : "javaw.exe";
    }

    private static int GuessPreferredJavaMajor(string? gameVersion)
    {
        if (string.IsNullOrWhiteSpace(gameVersion))
            return 21;

        string clean = gameVersion.Split('-', '_')[0];
        string[] parts = clean.Split('.', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length < 2)
            return 21;

        if (!int.TryParse(parts[0], out int major) || !int.TryParse(parts[1], out int minor))
            return 21;

        if (major >= 26)
            return 25;
        if (major > 1 || (major == 1 && minor >= 21))
            return 21;
        if (minor >= 18)
            return 17;
        return 8;
    }

    public static void ValidateJavaExecutable(string javaExePath)
    {
        if (string.IsNullOrWhiteSpace(javaExePath))
            throw new FileNotFoundException("Nie podano ścieżki do pliku wykonywalnego Javy.");

        bool hasPathSeparator = javaExePath.Contains(Path.DirectorySeparatorChar) ||
                                javaExePath.Contains(Path.AltDirectorySeparatorChar);

        if (hasPathSeparator && !File.Exists(javaExePath))
            throw new FileNotFoundException("Nie znaleziono pliku wykonywalnego Javy pod wskazaną ścieżką.", javaExePath);
    }
}

public sealed record LaunchRequest(
    string GameDirectory,
    string JavaExePath,
    string VersionId,
    string LoaderType,
    string Username,
    int RamMb,
    string? ServerAddress,
    string[] GameAndJvmArguments
);

public interface IModLoaderInstallerUrlResolver
{
    Task<string> ResolveInstallerUrlAsync(
        ModLoaderKind loader,
        string gameVersion,
        CancellationToken cancellationToken);
}

public sealed record ModrinthModItem(
    string ProjectId,
    string Slug,
    string Title,
    string Description,
    string Author,
    long Downloads
)
{
    public string MetaSummary => $"Autor: {Author} • Pobrań: {Downloads:N0}";
}

public sealed class MojangVanillaService
{
    private const string VersionManifestUrl =
        "https://piston-meta.mojang.com/mc/game/version_manifest_v2.json";

    private const string ResourcesBaseUrl =
        "https://resources.download.minecraft.net";

    private readonly HttpClient _httpClient;

    public MojangVanillaService(HttpClient httpClient)
    {
        _httpClient = httpClient ?? throw new ArgumentNullException(nameof(httpClient));
    }

    public async Task<List<string>> FetchReleaseVersionsAsync(CancellationToken cancellationToken = default)
    {
        string manifestJson = await _httpClient.GetStringAsync(VersionManifestUrl, cancellationToken);
        using JsonDocument doc = JsonDocument.Parse(manifestJson);

        var list = new List<string>();
        if (!doc.RootElement.TryGetProperty("versions", out JsonElement versionsEl) ||
            versionsEl.ValueKind != JsonValueKind.Array)
        {
            return list;
        }

        foreach (JsonElement ver in versionsEl.EnumerateArray())
        {
            string? id = ver.TryGetProperty("id", out JsonElement idEl) ? idEl.GetString() : null;
            string? type = ver.TryGetProperty("type", out JsonElement typeEl) ? typeEl.GetString() : null;

            if (!string.IsNullOrWhiteSpace(id) &&
                string.Equals(type, "release", StringComparison.OrdinalIgnoreCase))
            {
                list.Add(id);
            }
        }

        return list;
    }

    public async Task EnsureVanillaInstalledAsync(
        string minecraftRootDir,
        string versionId,
        IProgress<string> progress,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(progress);

        string versionDir = Path.Combine(minecraftRootDir, "versions", versionId);
        string versionJsonPath = Path.Combine(versionDir, $"{versionId}.json");
        string versionJarPath = Path.Combine(versionDir, $"{versionId}.jar");

        Directory.CreateDirectory(versionDir);

        if (!File.Exists(versionJsonPath))
        {
            progress.Report($"[Vanilla] Pobieranie manifestu wersji {versionId} z Mojanga...");
            string manifestJson = await _httpClient.GetStringAsync(VersionManifestUrl, cancellationToken);
            using JsonDocument manifestDoc = JsonDocument.Parse(manifestJson);

            string? versionUrl = null;
            if (manifestDoc.RootElement.TryGetProperty("versions", out JsonElement versionsEl) &&
                versionsEl.ValueKind == JsonValueKind.Array)
            {
                foreach (JsonElement v in versionsEl.EnumerateArray())
                {
                    string? id = v.TryGetProperty("id", out JsonElement idEl) ? idEl.GetString() : null;
                    if (string.Equals(id, versionId, StringComparison.OrdinalIgnoreCase) &&
                        v.TryGetProperty("url", out JsonElement urlEl))
                    {
                        versionUrl = urlEl.GetString();
                        break;
                    }
                }
            }

            if (string.IsNullOrWhiteSpace(versionUrl))
                throw new InvalidOperationException($"Nie znaleziono wersji Vanilla {versionId} w manifeście Mojanga.");

            string detailsJson = await _httpClient.GetStringAsync(versionUrl, cancellationToken);
            await File.WriteAllTextAsync(versionJsonPath, detailsJson, cancellationToken);
        }

        string versionContent = await File.ReadAllTextAsync(versionJsonPath, cancellationToken);
        using JsonDocument versionDoc = JsonDocument.Parse(versionContent);
        JsonElement root = versionDoc.RootElement;

        if (!File.Exists(versionJarPath) &&
            root.TryGetProperty("downloads", out JsonElement dlEl) &&
            dlEl.TryGetProperty("client", out JsonElement clientEl) &&
            clientEl.TryGetProperty("url", out JsonElement clientUrlEl))
        {
            string? clientUrl = clientUrlEl.GetString();
            if (!string.IsNullOrWhiteSpace(clientUrl))
            {
                progress.Report($"[Vanilla] Pobieranie {versionId}.jar...");
                await DownloadFileAsync(clientUrl, versionJarPath, cancellationToken);
            }
        }

        string librariesRoot = Path.Combine(minecraftRootDir, "libraries");
        if (root.TryGetProperty("libraries", out JsonElement libsEl) && libsEl.ValueKind == JsonValueKind.Array)
        {
            int totalLibs = libsEl.GetArrayLength();
            int currentIdx = 0;

            foreach (JsonElement lib in libsEl.EnumerateArray())
            {
                currentIdx++;
                if (!IsLibraryAllowedOnWindows(lib))
                    continue;

                if (lib.TryGetProperty("downloads", out JsonElement libDl) &&
                    libDl.TryGetProperty("artifact", out JsonElement artEl) &&
                    artEl.TryGetProperty("path", out JsonElement pathEl) &&
                    artEl.TryGetProperty("url", out JsonElement urlEl))
                {
                    string? relPath = pathEl.GetString();
                    string? libUrl = urlEl.GetString();
                    if (!string.IsNullOrWhiteSpace(relPath) && !string.IsNullOrWhiteSpace(libUrl))
                    {
                        string dest = Path.Combine(librariesRoot, relPath.Replace('/', Path.DirectorySeparatorChar));
                        if (!File.Exists(dest))
                        {
                            progress.Report($"[Vanilla] Biblioteki ({currentIdx}/{totalLibs}): {Path.GetFileName(dest)}");
                            await DownloadFileAsync(libUrl, dest, cancellationToken);
                        }
                    }
                }
            }
        }

        if (root.TryGetProperty("assetIndex", out JsonElement assetIdxEl) &&
            assetIdxEl.TryGetProperty("id", out JsonElement assetIdEl) &&
            assetIdxEl.TryGetProperty("url", out JsonElement assetUrlEl))
        {
            string? assetId = assetIdEl.GetString();
            string? assetUrl = assetUrlEl.GetString();

            if (!string.IsNullOrWhiteSpace(assetId) && !string.IsNullOrWhiteSpace(assetUrl))
            {
                string indexesDir = Path.Combine(minecraftRootDir, "assets", "indexes");
                Directory.CreateDirectory(indexesDir);
                string indexPath = Path.Combine(indexesDir, $"{assetId}.json");

                if (!File.Exists(indexPath))
                {
                    progress.Report($"[Vanilla] Pobieranie indeksu zasobów {assetId}...");
                    await DownloadFileAsync(assetUrl, indexPath, cancellationToken);
                }

                await DownloadAssetObjectsAsync(minecraftRootDir, indexPath, progress, cancellationToken);
            }
        }

        progress.Report($"[Vanilla] Wersja {versionId} gotowa do startu.");
    }

    private async Task DownloadAssetObjectsAsync(
        string minecraftRootDir,
        string indexPath,
        IProgress<string> progress,
        CancellationToken cancellationToken)
    {
        string indexContent = await File.ReadAllTextAsync(indexPath, cancellationToken);
        using JsonDocument doc = JsonDocument.Parse(indexContent);

        if (!doc.RootElement.TryGetProperty("objects", out JsonElement objectsEl) ||
            objectsEl.ValueKind != JsonValueKind.Object)
        {
            return;
        }

        var missingHashes = new List<string>();
        foreach (JsonProperty prop in objectsEl.EnumerateObject())
        {
            if (prop.Value.TryGetProperty("hash", out JsonElement hashEl))
            {
                string? hash = hashEl.GetString();
                if (!string.IsNullOrWhiteSpace(hash) && hash.Length >= 2)
                {
                    string prefix = hash[..2];
                    string objPath = Path.Combine(minecraftRootDir, "assets", "objects", prefix, hash);
                    if (!File.Exists(objPath))
                    {
                        missingHashes.Add(hash);
                    }
                }
            }
        }

        if (missingHashes.Count == 0)
            return;

        progress.Report($"[Vanilla] Pobieranie brakujących plików zasobów ({missingHashes.Count})...");

        using var gate = new SemaphoreSlim(6, 6);
        int done = 0;

        var tasks = missingHashes.Select(async hash =>
        {
            await gate.WaitAsync(cancellationToken);
            try
            {
                string prefix = hash[..2];
                string dir = Path.Combine(minecraftRootDir, "assets", "objects", prefix);
                Directory.CreateDirectory(dir);
                string dest = Path.Combine(dir, hash);
                if (!File.Exists(dest))
                {
                    string url = $"{ResourcesBaseUrl}/{prefix}/{hash}";
                    await DownloadFileAsync(url, dest, cancellationToken);
                }

                int current = Interlocked.Increment(ref done);
                if (current % 50 == 0 || current == missingHashes.Count)
                {
                    progress.Report($"[Vanilla] Zasoby: {current}/{missingHashes.Count}");
                }
            }
            finally
            {
                gate.Release();
            }
        });

        await Task.WhenAll(tasks);
    }

    private async Task DownloadFileAsync(string url, string destPath, CancellationToken cancellationToken)
    {
        string? folder = Path.GetDirectoryName(destPath);
        if (!string.IsNullOrWhiteSpace(folder))
            Directory.CreateDirectory(folder);

        using HttpResponseMessage resp = await _httpClient.GetAsync(
            url,
            HttpCompletionOption.ResponseHeadersRead,
            cancellationToken);
        resp.EnsureSuccessStatusCode();

        await using FileStream fs = File.Create(destPath);
        await resp.Content.CopyToAsync(fs, cancellationToken);
    }

    private static bool IsLibraryAllowedOnWindows(JsonElement lib)
    {
        if (!lib.TryGetProperty("rules", out JsonElement rulesEl) || rulesEl.ValueKind != JsonValueKind.Array)
            return true;

        bool allowed = false;
        foreach (JsonElement rule in rulesEl.EnumerateArray())
        {
            string? action = rule.TryGetProperty("action", out JsonElement actEl) ? actEl.GetString() : null;
            bool matchesOs = true;

            if (rule.TryGetProperty("os", out JsonElement osEl) &&
                osEl.TryGetProperty("name", out JsonElement osNameEl))
            {
                string? osName = osNameEl.GetString();
                matchesOs = string.Equals(osName, "windows", StringComparison.OrdinalIgnoreCase);
            }

            if (matchesOs)
            {
                allowed = string.Equals(action, "allow", StringComparison.OrdinalIgnoreCase);
            }
        }

        return allowed;
    }
}
