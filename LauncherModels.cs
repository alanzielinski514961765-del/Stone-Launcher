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
            "1.21.4",
            "1.21.3",
            "1.20.4",
            "1.20.1",
            "1.19.2",
            "1.18.2",
            "1.16.5",
            "1.12.2"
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
            if (string.IsNullOrWhiteSpace(loaded.JavaExePath))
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
        var found = new List<string>();

        var roots = new List<string>();
        if (!string.IsNullOrWhiteSpace(gameDirectory))
        {
            string runtimeDir = Path.Combine(gameDirectory, "runtime");
            if (Directory.Exists(runtimeDir))
                roots.Add(runtimeDir);
        }

        string pf = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        string pf86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
        string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);

        foreach (string r in new[]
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
            if (Directory.Exists(r))
                roots.Add(r);
        }

        foreach (string root in roots)
        {
            foreach (string exe in Directory.EnumerateFiles(root, "javaw.exe", new EnumerationOptions
                     {
                         RecurseSubdirectories = true,
                         MaxRecursionDepth = 6,
                         IgnoreInaccessible = true
                     }))
            {
                if (File.Exists(exe))
                    found.Add(exe);
            }
        }

        if (found.Count > 0)
        {
            string? matchingMajor = found.FirstOrDefault(p =>
                p.Contains($"-{preferredMajor}", StringComparison.OrdinalIgnoreCase) ||
                p.Contains($"jdk-{preferredMajor}", StringComparison.OrdinalIgnoreCase) ||
                p.Contains($"jre{preferredMajor}", StringComparison.OrdinalIgnoreCase) ||
                p.Contains($"java-{preferredMajor}", StringComparison.OrdinalIgnoreCase) ||
                p.Contains($"\\{preferredMajor}\\", StringComparison.OrdinalIgnoreCase));

            return matchingMajor ?? found[0];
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
