using System;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using StoneLauncher.Core;

namespace StoneLauncher;

public partial class MainWindow : Window
{
    private static readonly HttpClient SharedHttpClient = new()
    {
        Timeout = TimeSpan.FromMinutes(2)
    };

    private readonly string _gameDirectory;
    private readonly LauncherConfig _config;
    private readonly ModLoaderManager _modLoaderManager;
    private readonly GameRunnerService _gameRunnerService;
    private CancellationTokenSource? _cts;

    public MainWindow()
    {
        InitializeComponent();

        _gameDirectory = LauncherConfig.GetDefaultGameDirectory();
        _config = LauncherConfig.LoadOrCreate(_gameDirectory);

        // Podmień PlaceholderUrlResolver na własną implementację IModLoaderInstallerUrlResolver
        IModLoaderInstallerUrlResolver urlResolver = new PlaceholderUrlResolver();
        _modLoaderManager = new ModLoaderManager(SharedHttpClient, urlResolver);
        _gameRunnerService = new GameRunnerService();

        ApplyConfigToUi();
    }

    private void ApplyConfigToUi()
    {
        UsernameTextBox.Text = _config.Username;
        VersionComboBox.Text = _config.GameVersion;
        ServerTextBox.Text = _config.ServerAddress ?? string.Empty;
        RamSlider.Value = Math.Clamp(_config.RamMb, RamSlider.Minimum, RamSlider.Maximum);
        JavaPathTextBox.Text = _config.JavaExePath;

        foreach (ComboBoxItem item in LoaderComboBox.Items)
        {
            if (string.Equals(item.Content?.ToString(), _config.Loader, StringComparison.OrdinalIgnoreCase))
            {
                LoaderComboBox.SelectedItem = item;
                break;
            }
        }
    }

    private LauncherConfig ReadConfigFromUi()
    {
        string selectedLoader = (LoaderComboBox.SelectedItem as ComboBoxItem)?.Content?.ToString() ?? "Vanilla";
        return new LauncherConfig
        {
            Username = string.IsNullOrWhiteSpace(UsernameTextBox.Text) ? "ALANABRELEK" : UsernameTextBox.Text.Trim(),
            GameVersion = string.IsNullOrWhiteSpace(VersionComboBox.Text) ? "26.3" : VersionComboBox.Text.Trim(),
            Loader = selectedLoader,
            ServerAddress = string.IsNullOrWhiteSpace(ServerTextBox.Text) ? null : ServerTextBox.Text.Trim(),
            RamMb = (int)Math.Round(RamSlider.Value),
            JavaExePath = JavaPathTextBox.Text.Trim()
        };
    }

    private async void LaunchButton_Click(object sender, RoutedEventArgs e)
    {
        LauncherConfig current = ReadConfigFromUi();
        current.Save(_gameDirectory);

        _cts?.Dispose();
        _cts = new CancellationTokenSource();

        SetBusyState(true, $"Przygotowywanie {current.GameVersion} ({current.Loader})...");
        var progress = new Progress<string>(AppendConsoleLine);

        try
        {
            await _modLoaderManager.EnsureInstalledAsync(
                minecraftRootDir: _gameDirectory,
                javaExePath: current.JavaExePath,
                loaderName: current.Loader,
                gameVersion: current.GameVersion,
                statusProgress: progress,
                cancellationToken: _cts.Token);

            // Tutaj podepnij własne budowanie argumentów gry/classpath dla wybranej wersji i loadera
            string[] customArgs = ["--username", current.Username, "--gameDir", _gameDirectory];

            var launchRequest = new LaunchRequest(
                GameDirectory: _gameDirectory,
                JavaExePath: current.JavaExePath,
                VersionId: current.GameVersion,
                LoaderType: current.Loader,
                Username: current.Username,
                RamMb: current.RamMb,
                ServerAddress: current.ServerAddress,
                GameAndJvmArguments: customArgs);

            AppendConsoleLine($"Uruchamianie {current.GameVersion} ({current.Loader}) jako {current.Username} ({current.RamMb} MB)...");
            int exitCode = await _gameRunnerService.RunAsync(launchRequest, progress, _cts.Token);
            AppendConsoleLine($"Gra zakończyła działanie (kod wyjścia: {exitCode}).");
            StatusTextBlock.Text = $"Zakończono (kod {exitCode})";
        }
        catch (OperationCanceledException)
        {
            AppendConsoleLine("Operacja anulowana przez użytkownika.");
            StatusTextBlock.Text = "Anulowano";
        }
        catch (Exception ex)
        {
            AppendConsoleLine($"[BŁĄD] {ex.Message}");
            StatusTextBlock.Text = "Wystąpił błąd";
            MessageBox.Show(ex.Message, "Stone Launcher", MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally
        {
            SetBusyState(false, StatusTextBlock.Text);
            _cts?.Dispose();
            _cts = null;
        }
    }

    private void CancelButton_Click(object sender, RoutedEventArgs e)
    {
        _cts?.Cancel();
    }

    private void BrowseJava_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Filter = "Pliki wykonywalne Javy (javaw.exe;java.exe)|javaw.exe;java.exe|Wszystkie pliki (*.*)|*.*",
            Title = "Wybierz javaw.exe lub java.exe"
        };

        if (dialog.ShowDialog() == true)
        {
            JavaPathTextBox.Text = dialog.FileName;
        }
    }

    private void OpenGameFolder_Click(object sender, RoutedEventArgs e)
    {
        Directory.CreateDirectory(_gameDirectory);
        Process.Start(new ProcessStartInfo
        {
            FileName = _gameDirectory,
            UseShellExecute = true
        });
    }

    private void OpenLogsFolder_Click(object sender, RoutedEventArgs e)
    {
        string logsDir = Path.Combine(_gameDirectory, "logs");
        Directory.CreateDirectory(logsDir);
        Process.Start(new ProcessStartInfo
        {
            FileName = logsDir,
            UseShellExecute = true
        });
    }

    private void ClearLogs_Click(object sender, RoutedEventArgs e)
    {
        ConsoleTextBox.Clear();
    }

    private void AppendConsoleLine(string line)
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(() => AppendConsoleLine(line));
            return;
        }

        ConsoleTextBox.AppendText($"{line}{Environment.NewLine}");
        ConsoleTextBox.ScrollToEnd();
        StatusTextBlock.Text = line;
    }

    private void SetBusyState(bool isBusy, string status)
    {
        LaunchButton.IsEnabled = !isBusy;
        CancelButton.IsEnabled = isBusy;
        ActivityProgressBar.IsIndeterminate = isBusy;
        StatusTextBlock.Text = status;
    }

    private sealed class PlaceholderUrlResolver : IModLoaderInstallerUrlResolver
    {
        public Task<string> ResolveInstallerUrlAsync(
            ModLoaderKind loader,
            string gameVersion,
            CancellationToken cancellationToken)
        {
            throw new NotSupportedException(
                $"Podepnij źródło URL instalatora dla {loader} ({gameVersion}) w IModLoaderInstallerUrlResolver.");
        }
    }
}
