using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace StoneLauncher.Core;

public sealed class GameRunnerService
{
    private readonly SemaphoreSlim _downloadGate = new(4, 4);

    public async Task<int> RunAsync(
        LaunchRequest request,
        IProgress<string> logOutput,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(logOutput);

        LauncherConfig.ValidateJavaExecutable(request.JavaExePath);

        Directory.CreateDirectory(request.GameDirectory);
        string logsDir = Path.Combine(request.GameDirectory, "logs");
        Directory.CreateDirectory(logsDir);

        string sessionLogPath = Path.Combine(
            logsDir,
            $"stone_launch_{DateTime.Now:yyyy-MM-dd_HH-mm-ss}.log");

        int safeMaxRam = Math.Clamp(request.RamMb, 1024, 12288);
        int minRam = Math.Min(safeMaxRam, 1024);

        var argsBuilder = new StringBuilder();
        argsBuilder.Append($"-Xms{minRam}M -Xmx{safeMaxRam}M ");

        foreach (string arg in request.GameAndJvmArguments)
        {
            if (!string.IsNullOrWhiteSpace(arg))
            {
                argsBuilder.Append(arg.Contains(' ') ? $"\"{arg}\" " : $"{arg} ");
            }
        }

        if (!string.IsNullOrWhiteSpace(request.ServerAddress))
        {
            argsBuilder.Append($"--server {request.ServerAddress.Trim()} ");
        }

        var psi = new ProcessStartInfo
        {
            FileName = request.JavaExePath,
            Arguments = argsBuilder.ToString().Trim(),
            WorkingDirectory = request.GameDirectory,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true
        };
        psi.EnvironmentVariables.Remove("_JAVA_OPTIONS");
        psi.EnvironmentVariables.Remove("JAVA_TOOL_OPTIONS");

        await using var logFileStream = new FileStream(
            sessionLogPath,
            FileMode.Create,
            FileAccess.Write,
            FileShare.ReadWrite);
        await using var logWriter = new StreamWriter(logFileStream, Encoding.UTF8) { AutoFlush = true };

        await logWriter.WriteLineAsync(
            $"=== Stone Launcher | Wersja: {request.VersionId} ({request.LoaderType}) | Nick: {request.Username} | RAM: {safeMaxRam} MB ===");

        using var process = new Process { StartInfo = psi, EnableRaisingEvents = true };

        process.OutputDataReceived += (_, e) =>
        {
            if (e.Data is null) return;
            logOutput.Report(e.Data);
            _ = WriteLineSafeAsync(logWriter, e.Data);
        };

        process.ErrorDataReceived += (_, e) =>
        {
            if (e.Data is null) return;
            string line = $"[ERR] {e.Data}";
            logOutput.Report(line);
            _ = WriteLineSafeAsync(logWriter, line);
        };

        if (!process.Start())
            throw new InvalidOperationException("Nie udało się uruchomić procesu Javy.");

        process.BeginOutputReadLine();
        process.BeginErrorReadLine();

        try
        {
            await process.WaitForExitAsync(cancellationToken);
        }
        catch (OperationCanceledException)
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
            }
            throw;
        }

        await logWriter.WriteLineAsync($"=== Zakończono z kodem wyjścia: {process.ExitCode} ===");
        return process.ExitCode;
    }

    public async Task RunThrottledDownloadAsync(
        Func<CancellationToken, Task> downloadAction,
        CancellationToken cancellationToken = default)
    {
        await _downloadGate.WaitAsync(cancellationToken);
        try
        {
            await downloadAction(cancellationToken);
        }
        finally
        {
            _downloadGate.Release();
        }
    }

    private static async Task WriteLineSafeAsync(StreamWriter writer, string line)
    {
        try
        {
            await writer.WriteLineAsync(line);
        }
        catch
        {
            // Ignorujemy błędy zapisu przy nagłym zamknięciu strumienia
        }
    }
}
