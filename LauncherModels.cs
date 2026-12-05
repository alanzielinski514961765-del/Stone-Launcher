using System;
using System.IO;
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

    public static LauncherConfig LoadOrCreate(string gameDirectory)
    {
        Directory.CreateDirectory(gameDirectory);
        string path = GetConfigPath(gameDirectory);

        if (!File.Exists(path))
        {
            var fresh = new LauncherConfig
            {
                JavaExePath = FindBestJavaExecutable()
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
                loaded.JavaExePath = FindBestJavaExecutable();
            }
            return loaded;
        }
        catch
        {
            return new LauncherConfig
            {
                JavaExePath = FindBestJavaExecutable()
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

    public static string FindBestJavaExecutable()
    {
        string[] candidates =
        [
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Java", "jdk-21", "bin", "javaw.exe"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Java", "jdk-17", "bin", "javaw.exe"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Eclipse Adoptium", "jdk-21.0.5.11-hotspot", "bin", "javaw.exe")
        ];

        foreach (string candidate in candidates)
        {
            if (File.Exists(candidate))
                return candidate;
        }

        string programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        if (Directory.Exists(programFiles))
        {
            foreach (string exe in Directory.EnumerateFiles(programFiles, "javaw.exe", new EnumerationOptions
                     {
                         RecurseSubdirectories = true,
                         MaxRecursionDepth = 4,
                         IgnoreInaccessible = true
                     }))
            {
                return exe;
            }
        }

        return "javaw.exe";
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
