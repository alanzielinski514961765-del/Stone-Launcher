using System;
using System.Collections.Generic;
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

        PopulateVersionsList(_config.GameVersion);
        ApplyConfigToUi();
    }

    private static HttpClient CreateHttpClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromMinutes(2) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("StoneLauncher/1.0 (contact@stonelauncher.local)");
        return client;
    }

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
        string selectedVersion = VersionComboBox.SelectedItem?.ToString() ?? "26.3";

        return new LauncherConfig
        {
            Username = string.IsNullOrWhiteSpace(UsernameTextBox.Text) ? "ALANABRELEK" : UsernameTextBox.Text.Trim(),
            GameVersion = selectedVersion,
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
        if (e.Key == KeyEventArgs.Enter)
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
        AppendConsoleLine("Odświeżono listę wersji z .stone_minecraft\\versions.");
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
}
