using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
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
    public string GameVersion { get; set; } = "26.3";
    public string Loader { get; set; } = "Vanilla";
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
            "1.21.4",
            "1.21.3"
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
                JavaExePath = FindBestJavaExecutable(gameDirectory)
            };
            fresh.Save(gameDirectory);
            return fresh;
        }

        try
        {
            string json = File.ReadAllText(path);
            var loaded = JsonSerializer.Deserialize<LauncherConfig>(json) ?? new LauncherConfig();

            bool needsJavaDiscovery =
                string.IsNullOrWhiteSpace(loaded.JavaExePath) ||
                string.Equals(loaded.JavaExePath.Trim(), "javaw.exe", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(loaded.JavaExePath.Trim(), "java.exe", StringComparison.OrdinalIgnoreCase);

            if (needsJavaDiscovery)
            {
                string discovered = FindBestJavaExecutable(gameDirectory);
                if (!string.IsNullOrWhiteSpace(discovered))
                {
                    loaded.JavaExePath = discovered;
                    loaded.Save(gameDirectory);
                }
                else if (string.IsNullOrWhiteSpace(loaded.JavaExePath))
                {
                    loaded.JavaExePath = "javaw.exe";
                }
            }

            return loaded;
        }
        catch
        {
            return new LauncherConfig
            {
                JavaExePath = FindBestJavaExecutable(gameDirectory)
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

    public static string FindBestJavaExecutable(string? gameDirectory = null)
    {
        var searchRoots = new List<string>();

        if (!string.IsNullOrWhiteSpace(gameDirectory))
        {
            string runtimeDir = Path.Combine(gameDirectory, "runtime");
            if (Directory.Exists(runtimeDir))
                searchRoots.Add(runtimeDir);
        }

        string pf = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        string pf86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
        string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);

        foreach (string dir in new[]
                 {
                     Path.Combine(pf, "Java"),
                     Path.Combine(pf, "Eclipse Adoptium"),
                     Path.Combine(pf, "Microsoft"),
                     Path.Combine(pf, "BellSoft"),
                     Path.Combine(pf, "Zulu"),
                     Path.Combine(pf86, "Java"),
                     Path.Combine(localAppData, "Programs")
                 })
        {
            if (Directory.Exists(dir))
                searchRoots.Add(dir);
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
                if (File.Exists(exe))
                    return exe;
            }
        }

        string? pathEnv = Environment.GetEnvironmentVariable("PATH");
        if (!string.IsNullOrWhiteSpace(pathEnv))
        {
            foreach (string dir in pathEnv.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
            {
                try
                {
                    string candidate = Path.Combine(dir.Trim().Trim('"'), "javaw.exe");
                    if (File.Exists(candidate))
                        return candidate;
                }
                catch
                {
                    // Ignorujemy nieprawidłowe wpisy w PATH
                }
            }
        }

        return "javaw.exe";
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
