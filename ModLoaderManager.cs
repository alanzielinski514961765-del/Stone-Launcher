using System;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace StoneLauncher.Core;

public sealed class ModLoaderManager
{
    private readonly HttpClient _httpClient;
    private readonly IModLoaderInstallerUrlResolver _urlResolver;

    public ModLoaderManager(HttpClient httpClient, IModLoaderInstallerUrlResolver urlResolver)
    {
        _httpClient = httpClient ?? throw new ArgumentNullException(nameof(httpClient));
        _urlResolver = urlResolver ?? throw new ArgumentNullException(nameof(urlResolver));
    }

    public static ModLoaderKind ParseLoader(string? loaderName)
    {
        return loaderName?.Trim().ToLowerInvariant() switch
        {
            "forge" => ModLoaderKind.Forge,
            "neoforge" => ModLoaderKind.NeoForge,
            "fabric" => ModLoaderKind.Fabric,
            _ => ModLoaderKind.Vanilla
        };
    }

    public bool IsProfileInstalled(string minecraftRootDir, ModLoaderKind loader, string gameVersion)
    {
        string versionsDir = Path.Combine(minecraftRootDir, "versions");
        if (!Directory.Exists(versionsDir))
            return false;

        if (loader == ModLoaderKind.Vanilla)
        {
            string vanillaJson = Path.Combine(versionsDir, gameVersion, $"{gameVersion}.json");
            return File.Exists(vanillaJson);
        }

        string loaderToken = loader == ModLoaderKind.NeoForge
            ? "neoforge"
            : loader.ToString().ToLowerInvariant();

        foreach (string dir in Directory.GetDirectories(versionsDir))
        {
            string dirName = Path.GetFileName(dir);
            string lowerName = dirName.ToLowerInvariant();

            if (!lowerName.Contains(gameVersion.ToLowerInvariant(), StringComparison.Ordinal))
                continue;

            string jsonPath = Path.Combine(dir, $"{dirName}.json");
            if (!File.Exists(jsonPath))
                continue;

            if (lowerName.Contains(loaderToken, StringComparison.Ordinal) || JsonMatchesLoader(jsonPath, loaderToken))
                return true;
        }

        return false;
    }

    public async Task EnsureInstalledAsync(
        string minecraftRootDir,
        string javaExePath,
        string loaderName,
        string gameVersion,
        IProgress<string> statusProgress,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(statusProgress);

        if (!File.Exists(javaExePath))
            throw new FileNotFoundException("Nie znaleziono pliku wykonywalnego Javy.", javaExePath);

        ModLoaderKind loader = ParseLoader(loaderName);
        if (loader == ModLoaderKind.Vanilla)
            return;

        if (IsProfileInstalled(minecraftRootDir, loader, gameVersion))
        {
            statusProgress.Report($"Profil {loader} dla {gameVersion} jest już zainstalowany.");
            return;
        }

        statusProgress.Report($"Brak profilu {loader} dla {gameVersion} — pobieranie instalatora...");
        string installerUrl = await _urlResolver.ResolveInstallerUrlAsync(loader, gameVersion, cancellationToken);

        Directory.CreateDirectory(minecraftRootDir);
        string installersDir = Path.Combine(minecraftRootDir, "downloads", "installers");
        Directory.CreateDirectory(installersDir);

        string jarPath = Path.Combine(
            installersDir,
            $"{loader.ToString().ToLowerInvariant()}-{gameVersion}-installer.jar");

        using (HttpResponseMessage response = await _httpClient.GetAsync(
                   installerUrl,
                   HttpCompletionOption.ResponseHeadersRead,
                   cancellationToken))
        {
            response.EnsureSuccessStatusCode();
            await using FileStream fs = File.Create(jarPath);
            await response.Content.CopyToAsync(fs, cancellationToken);
        }

        statusProgress.Report($"Instalowanie {loader} {gameVersion} do .stone_minecraft...");
        var psi = new ProcessStartInfo
        {
            FileName = javaExePath,
            Arguments = $"-jar \"{jarPath}\" --installClient \"{minecraftRootDir}\"",
            WorkingDirectory = minecraftRootDir,
            UseShellExecute = false
        };

        using var process = new Process { StartInfo = psi };
        if (!process.Start())
            throw new InvalidOperationException($"Nie udało się uruchomić instalatora {loader}.");

        await process.WaitForExitAsync(cancellationToken);

        if (process.ExitCode != 0)
            throw new InvalidOperationException($"Instalator {loader} zakończył się błędem (kod {process.ExitCode}).");

        if (!IsProfileInstalled(minecraftRootDir, loader, gameVersion))
            throw new InvalidOperationException($"Instalator {loader} zakończył się, ale profil nie pojawił się w folderze versions.");

        statusProgress.Report($"Zainstalowano {loader} dla wersji {gameVersion}.");
    }

    private static bool JsonMatchesLoader(string jsonPath, string loaderToken)
    {
        try
        {
            using FileStream stream = File.OpenRead(jsonPath);
            using JsonDocument doc = JsonDocument.Parse(stream);
            JsonElement root = doc.RootElement;

            if (root.TryGetProperty("id", out JsonElement idProp) &&
                idProp.GetString()?.Contains(loaderToken, StringComparison.OrdinalIgnoreCase) == true)
            {
                return true;
            }

            if (root.TryGetProperty("mainClass", out JsonElement mainClassProp) &&
                mainClassProp.GetString()?.Contains(loaderToken, StringComparison.OrdinalIgnoreCase) == true)
            {
                return true;
            }
        }
        catch
        {
            // Ignorujemy uszkodzone pliki JSON podczas skanowania
        }

        return false;
    }
}
