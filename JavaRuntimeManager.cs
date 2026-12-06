using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

namespace StoneLauncher.Core;

public sealed class JavaRuntimeManager
{
    private readonly HttpClient _httpClient;

    public JavaRuntimeManager(HttpClient httpClient)
    {
        _httpClient = httpClient ?? throw new ArgumentNullException(nameof(httpClient));
    }

    public async Task<string> EnsureJavaForGameVersionAsync(
        string gameDirectory,
        string gameVersion,
        string? configuredJavaPath,
        IProgress<string> progress,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(progress);

        int requiredMajor = ResolveRequiredJavaMajor(gameVersion);

        // Jeśli użytkownik w Ustawieniach wskazał konkretny istniejący plik Javy,
        // który pasuje do wymaganej wersji głównej (np. 25 dla 26.3, 21 dla 1.21.x), używamy go.
        if (!string.IsNullOrWhiteSpace(configuredJavaPath) &&
            !string.Equals(configuredJavaPath, "javaw.exe", StringComparison.OrdinalIgnoreCase) &&
            !configuredJavaPath.Contains("Program Files (x86)", StringComparison.OrdinalIgnoreCase) &&
            File.Exists(configuredJavaPath) &&
            IsJavaMajorMatching(configuredJavaPath, requiredMajor))
        {
            return configuredJavaPath;
        }

        // 1. Sprawdzamy dedykowany folder runtime w .stone_minecraft\runtime\temurin-{major}-x64
        string runtimeRoot = Path.Combine(gameDirectory, "runtime", $"temurin-{requiredMajor}-x64");
        string? existingRuntimeJavaw = FindJavawInFolder(runtimeRoot);
        if (!string.IsNullOrWhiteSpace(existingRuntimeJavaw))
        {
            progress.Report($"[Java] Używam lokalnego środowiska Java {requiredMajor}: {existingRuntimeJavaw}");
            return existingRuntimeJavaw;
        }

        // 2. Sprawdzamy 64-bitowe instalacje w C:\Program Files pasujące do wymaganej wersji
        string systemJava = LauncherConfig.FindBestJavaExecutable(gameDirectory, gameVersion);
        if (File.Exists(systemJava) &&
            !systemJava.Contains("Program Files (x86)", StringComparison.OrdinalIgnoreCase) &&
            IsJavaMajorMatching(systemJava, requiredMajor))
        {
            progress.Report($"[Java] Znaleziono systemową Javę {requiredMajor}: {systemJava}");
            return systemJava;
        }

        // 3. Automatyczne pobranie i wypakowanie brakującej 64-bitowej Javy z Adoptium (Temurin)
        progress.Report($"[Java] Pobieranie 64-bitowej Javy {requiredMajor} do .stone_minecraft\\runtime...");

        string downloadUrl =
            $"https://api.adoptium.net/v3/binary/latest/{requiredMajor}/ga/windows/x64/jre/hotspot/normal/eclipse?project=jdk";

        string tempZip = Path.Combine(Path.GetTempPath(), $"stone_java_{requiredMajor}_{Guid.NewGuid():N}.zip");
        Directory.CreateDirectory(runtimeRoot);

        try
        {
            using HttpResponseMessage response = await _httpClient.GetAsync(
                downloadUrl,
                HttpCompletionOption.ResponseHeadersRead,
                cancellationToken);
            response.EnsureSuccessStatusCode();

            await using (FileStream fs = File.Create(tempZip))
            {
                await response.Content.CopyToAsync(fs, cancellationToken);
            }

            progress.Report($"[Java] Wypakowywanie Javy {requiredMajor} (to potrwa tylko chwilę)...");
            ZipFile.ExtractToDirectory(tempZip, runtimeRoot, overwriteFiles: true);
        }
        catch
        {
            // Sprzątamy niekompletny katalog przy błędzie pobierania/wypakowania
            if (Directory.Exists(runtimeRoot))
            {
                try { Directory.Delete(runtimeRoot, recursive: true); } catch { }
            }
            throw;
        }
        finally
        {
            if (File.Exists(tempZip))
            {
                try { File.Delete(tempZip); } catch { }
            }
        }

        string? unpackedJavaw = FindJavawInFolder(runtimeRoot);
        if (string.IsNullOrWhiteSpace(unpackedJavaw))
            throw new FileNotFoundException($"Nie udało się odnaleźć javaw.exe po wypakowaniu Javy {requiredMajor}.");

        progress.Report($"[Java] Gotowe! Zainstalowano Javę {requiredMajor}: {unpackedJavaw}");
        return unpackedJavaw;
    }

    public static int ResolveRequiredJavaMajor(string? gameVersion)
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

    private static bool IsJavaMajorMatching(string javaExePath, int major)
    {
        return javaExePath.Contains($"-{major}", StringComparison.OrdinalIgnoreCase) ||
               javaExePath.Contains($"jdk-{major}", StringComparison.OrdinalIgnoreCase) ||
               javaExePath.Contains($"jre-{major}", StringComparison.OrdinalIgnoreCase) ||
               javaExePath.Contains($"jre{major}", StringComparison.OrdinalIgnoreCase) ||
               javaExePath.Contains($"temurin-{major}", StringComparison.OrdinalIgnoreCase) ||
               javaExePath.Contains($"\\{major}\\", StringComparison.OrdinalIgnoreCase);
    }

    private static string? FindJavawInFolder(string folder)
    {
        if (!Directory.Exists(folder))
            return null;

        return Directory.EnumerateFiles(folder, "javaw.exe", new EnumerationOptions
        {
            RecurseSubdirectories = true,
            MaxRecursionDepth = 5,
            IgnoreInaccessible = true
        }).FirstOrDefault();
    }
}
