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
            "26.3",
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
