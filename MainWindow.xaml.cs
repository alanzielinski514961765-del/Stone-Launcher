using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Microsoft.Win32;
using StoneLauncher.Core;

namespace StoneLauncher;

public partial class MainWindow : Window
{
    private static readonly HttpClient SharedHttpClient = CreateHttpClient();

    private readonly string _gameDirectory;
    private readonly LauncherConfig _config;
    private readonly ModLoaderManager _modLoaderManager;
    private readonly GameRunnerService _gameRunnerService;
    private readonly ModrinthService _modrinthService;
    private readonly MojangVanillaService _mojangVanillaService;
    private readonly JavaRuntimeManager _javaRuntimeManager;
    private CancellationTokenSource? _cts;

    public MainWindow()
    {
        InitializeComponent();

        _gameDirectory = LauncherConfig.GetDefaultGameDirectory();
        _config = LauncherConfig.LoadOrCreate(_gameDirectory);

        IModLoaderInstallerUrlResolver urlResolver = new OfficialModLoaderUrlResolver(SharedHttpClient);
        _modLoaderManager = new ModLoaderManager(SharedHttpClient, urlResolver);
        _gameRunnerService = new GameRunnerService();
        _modrinthService = new ModrinthService(SharedHttpClient);
        _mojangVanillaService = new MojangVanillaService(SharedHttpClient);
        _javaRuntimeManager = new JavaRuntimeManager(SharedHttpClient);

        PopulateVersionsList(_config.GameVersion);
        ApplyConfigToUi();
        ShowView(HomeView);
        _ = SyncMojangVersionsInBackgroundAsync();
    }

    private static HttpClient CreateHttpClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromMinutes(5) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("StoneLauncher/1.0 (contact@stonelauncher.local)");
        return client;
    }

    private async Task SyncMojangVersionsInBackgroundAsync()
    {
        try
        {
            List<string> mojangVersions = await _mojangVanillaService.FetchReleaseVersionsAsync();
            if (mojangVersions.Count == 0)
                return;

            Dispatcher.Invoke(() =>
            {
                string? currentSelected = VersionComboBox.SelectedItem?.ToString() ?? _config.GameVersion;
                var merged = new HashSet<string>(
                    LauncherConfig.LoadAvailableVersions(_gameDirectory),
                    StringComparer.OrdinalIgnoreCase);

                foreach (string v in mojangVersions.Take(40))
                {
                    merged.Add(v);
                }

                List<string> sorted = merged
                    .OrderByDescending(v => v, StringComparer.OrdinalIgnoreCase)
                    .ToList();

                VersionComboBox.ItemsSource = sorted;
                if (!string.IsNullOrWhiteSpace(currentSelected) && sorted.Contains(currentSelected))
                {
                    VersionComboBox.SelectedItem = currentSelected;
                }
            });
        }
        catch
        {
            // Brak internetu przy starcie nie blokuje launchera
        }
    }

    private void ShowView(UIElement activeView)
    {
        HomeView.Visibility = activeView == HomeView ? Visibility.Visible : Visibility.Collapsed;
        ServersView.Visibility = activeView == ServersView ? Visibility.Visible : Visibility.Collapsed;
        ModrinthView.Visibility = activeView == ModrinthView ? Visibility.Visible : Visibility.Collapsed;
        SettingsView.Visibility = activeView == SettingsView ? Visibility.Visible : Visibility.Collapsed;
    }

    private void NavHome_Click(object sender, RoutedEventArgs e) => ShowView(HomeView);
    private void NavServers_Click(object sender, RoutedEventArgs e) => ShowView(ServersView);
    private void NavModrinth_Click(object sender, RoutedEventArgs e) => ShowView(ModrinthView);
    private void NavSettings_Click(object sender, RoutedEventArgs e) => ShowView(SettingsView);

    private void PopulateVersionsList(string? preferredVersion)
    {
        List<string> versions = LauncherConfig.LoadAvailableVersions(_gameDirectory);
        VersionComboBox.ItemsSource = versions;

        if (!string.IsNullOrWhiteSpace(preferredVersion) && versions.Contains(preferredVersion))
        {
            VersionComboBox.SelectedItem = preferredVersion;
        }
        else if (versions.Count > 0)
        {
            VersionComboBox.SelectedIndex = 0;
        }
    }

    private void ApplyConfigToUi()
    {
        UsernameTextBox.Text = _config.Username;
        ServerTextBox.Text = _config.ServerAddress ?? string.Empty;
        UpdateServerLabel(ServerTextBox.Text);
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

    private void UpdateServerLabel(string? server)
    {
        ServerInfoTextBlock.Text = string.IsNullOrWhiteSpace(server)
            ? "Serwer: brak (menu główne gry)"
            : $"Serwer: {server.Trim()}";
    }

    private LauncherConfig ReadConfigFromUi()
    {
        string selectedLoader = (LoaderComboBox.SelectedItem as ComboBoxItem)?.Content?.ToString() ?? "Forge";
        string selectedVersion = VersionComboBox.SelectedItem?.ToString() ?? "1.21.3";
        string? server = string.IsNullOrWhiteSpace(ServerTextBox.Text) ? null : ServerTextBox.Text.Trim();
        UpdateServerLabel(server);

        return new LauncherConfig
        {
            Username = string.IsNullOrWhiteSpace(UsernameTextBox.Text) ? "ALANABRELEK" : UsernameTextBox.Text.Trim(),
            GameVersion = selectedVersion,
            Loader = selectedLoader,
            ServerAddress = server,
            RamMb = (int)Math.Round(RamSlider.Value),
            JavaExePath = JavaPathTextBox.Text.Trim()
        };
    }

    private async void LaunchButton_Click(object sender, RoutedEventArgs e)
    {
        LauncherConfig current = ReadConfigFromUi();

        _cts?.Dispose();
        _cts = new CancellationTokenSource();

        SetBusyState(true, $"Przygotowywanie Javy i plików dla {current.GameVersion} ({current.Loader})...");
        var progress = new Progress<string>(AppendConsoleLine);

        try
        {
            string resolvedJavaExe = await _javaRuntimeManager.EnsureJavaForGameVersionAsync(
                gameDirectory: _gameDirectory,
                gameVersion: current.GameVersion,
                configuredJavaPath: current.JavaExePath,
                progress: progress,
                cancellationToken: _cts.Token);

            current.JavaExePath = resolvedJavaExe;
            JavaPathTextBox.Text = resolvedJavaExe;
            current.Save(_gameDirectory);

            ModLoaderKind loaderKind = ModLoaderManager.ParseLoader(current.Loader);

            if (loaderKind == ModLoaderKind.Vanilla)
            {
                await _mojangVanillaService.EnsureVanillaInstalledAsync(
                    minecraftRootDir: _gameDirectory,
                    versionId: current.GameVersion,
                    progress: progress,
                    cancellationToken: _cts.Token);
            }
            else
            {
                await _modLoaderManager.EnsureInstalledAsync(
                    minecraftRootDir: _gameDirectory,
                    javaExePath: resolvedJavaExe,
                    loaderName: current.Loader,
                    gameVersion: current.GameVersion,
                    statusProgress: progress,
                    cancellationToken: _cts.Token);
            }

            Dispatcher.Invoke(() => PopulateVersionsList(current.GameVersion));

            string[] customArgs = ["--username", current.Username, "--gameDir", _gameDirectory];

            var launchRequest = new LaunchRequest(
                GameDirectory: _gameDirectory,
                JavaExePath: resolvedJavaExe,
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

    private async void SearchModrinth_Click(object sender, RoutedEventArgs e)
    {
        LauncherConfig current = ReadConfigFromUi();
        SearchModrinthButton.IsEnabled = false;
        StatusTextBlock.Text = "Szukanie modów na Modrinth...";

        try
        {
            List<ModrinthModItem> mods = await _modrinthService.SearchModsAsync(
                ModrinthSearchBox.Text,
                current.Loader,
                current.GameVersion);

            ModrinthResultsListBox.ItemsSource = mods;
            StatusTextBlock.Text = $"Znaleziono {mods.Count} modów na Modrinth.";
        }
        catch (Exception ex)
        {
            AppendConsoleLine($"[Modrinth] {ex.Message}");
            StatusTextBlock.Text = "Błąd wyszukiwania Modrinth";
        }
        finally
        {
            SearchModrinthButton.IsEnabled = true;
        }
    }

    private void ModrinthSearchBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Return)
        {
            SearchModrinth_Click(sender, e);
        }
    }

    private async void DownloadModrinthMod_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: ModrinthModItem mod })
            return;

        LauncherConfig current = ReadConfigFromUi();
        StatusTextBlock.Text = $"Pobieranie {mod.Title}...";

        try
        {
            string savedFile = await _modrinthService.DownloadModToModsFolderAsync(
                mod,
                _gameDirectory,
                current.Loader,
                current.GameVersion);

            AppendConsoleLine($"[Modrinth] Pobrano {savedFile} do .stone_minecraft\\mods.");
            StatusTextBlock.Text = $"Pobrano: {savedFile}";
        }
        catch (Exception ex)
        {
            AppendConsoleLine($"[Modrinth] Błąd pobierania {mod.Title}: {ex.Message}");
            StatusTextBlock.Text = "Błąd pobierania moda";
        }
    }

    private void RefreshVersions_Click(object sender, RoutedEventArgs e)
    {
        string? currentSelection = VersionComboBox.SelectedItem?.ToString();
        PopulateVersionsList(currentSelection);
        _ = SyncMojangVersionsInBackgroundAsync();
        AppendConsoleLine("Odświeżono listę wersji.");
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

    private void CancelButton_Click(object sender, RoutedEventArgs e) => _cts?.Cancel();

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

    private void ClearLogs_Click(object sender, RoutedEventArgs e) => ConsoleTextBox.Clear();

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
        StatusTextBlock.Text = status;
    }
}
