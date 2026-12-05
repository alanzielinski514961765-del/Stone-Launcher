using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using CmlLib.Core;
using CmlLib.Core.Auth;
using CmlLib.Core.ProcessBuilder;

namespace StoneLauncher
{
    public partial class MainWindow : Window
    {
        private readonly string _stoneDirectory;
        private readonly string _configPath;
        private static readonly HttpClient Http = CreateModrinthClient();

        public MainWindow()
        {
            InitializeComponent();

            string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            _stoneDirectory = Path.Combine(appData, ".stone_minecraft");
            _configPath = Path.Combine(_stoneDirectory, "launcher_config.json");

            Directory.CreateDirectory(_stoneDirectory);
            Directory.CreateDirectory(Path.Combine(_stoneDirectory, "mods"));
            Directory.CreateDirectory(Path.Combine(_stoneDirectory, "resourcepacks"));
            Directory.CreateDirectory(Path.Combine(_stoneDirectory, "shaderpacks"));
            Directory.CreateDirectory(Path.Combine(_stoneDirectory, "modpacks"));

            TxtDataDir.Text = $"Katalog:\n{_stoneDirectory}";
            LoadConfig();
            TryLoadStoneBackground();
            UpdateRamLabels();
            UpdateSummary();
            SetActiveNavButton("Play");
        }

        private static HttpClient CreateModrinthClient()
        {
            var client = new HttpClient
            {
                Timeout = TimeSpan.FromSeconds(20)
            };
            client.DefaultRequestHeaders.UserAgent.ParseAdd("StoneLauncher/1.2 (github.com)");
            return client;
        }

        private void LoadConfig()
        {
            try
            {
                if (!File.Exists(_configPath))
                    return;

                string json = File.ReadAllText(_configPath);
                var cfg = JsonSerializer.Deserialize<LauncherConfig>(json);
                if (cfg == null)
                    return;

                if (!string.IsNullOrWhiteSpace(cfg.Nickname))
                    TxtNickname.Text = cfg.Nickname;

                if (cfg.RamMb >= 1024 && cfg.RamMb <= 16384)
                    SliderRam.Value = cfg.RamMb;

                if (!string.IsNullOrWhiteSpace(cfg.SelectedVersion))
                {
                    foreach (ComboBoxItem item in CmbVersion.Items)
                    {
                        if (string.Equals(item.Content?.ToString(), cfg.SelectedVersion, StringComparison.OrdinalIgnoreCase))
                        {
                            CmbVersion.SelectedItem = item;
                            break;
                        }
                    }
                }
            }
            catch
            {
            }
        }

        private void SaveConfig()
        {
            try
            {
                var cfg = new LauncherConfig
                {
                    Nickname = string.IsNullOrWhiteSpace(TxtNickname.Text) ? "StonePlayer" : TxtNickname.Text.Trim(),
                    RamMb = (int)SliderRam.Value,
                    SelectedVersion = (CmbVersion.SelectedItem as ComboBoxItem)?.Content?.ToString() ?? "1.21.4"
                };

                string json = JsonSerializer.Serialize(cfg, new JsonSerializerOptions { WriteIndented = true });
                File.WriteAllText(_configPath, json);
            }
            catch
            {
            }
        }

        private void TryLoadStoneBackground()
        {
            string[] candidates =
            [
                Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "stone_bg.png"),
                Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "stone_bg.jpg")
            ];

            foreach (string path in candidates)
            {
                if (File.Exists(path))
                {
                    var bitmap = new BitmapImage();
                    bitmap.BeginInit();
                    bitmap.UriSource = new Uri(path, UriKind.Absolute);
                    bitmap.CacheOption = BitmapCacheOption.OnLoad;
                    bitmap.EndInit();
                    StoneBackgroundImage.Source = bitmap;
                    break;
                }
            }
        }

        private void SliderRam_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            if (!IsLoaded)
                return;

            UpdateRamLabels();
            UpdateSummary();
            SaveConfig();
        }

        private void TxtNickname_LostFocus(object sender, RoutedEventArgs e)
        {
            UpdateSummary();
            SaveConfig();
        }

        private void UpdateRamLabels()
        {
            int ramMb = (int)SliderRam.Value;
            double ramGb = ramMb / 1024.0;
            TxtRamValue.Text = $"{ramMb} MB ({ramGb:0.0} GB)";
        }

        private void UpdateSummary()
        {
            int ramMb = (int)SliderRam.Value;
            string nick = string.IsNullOrWhiteSpace(TxtNickname.Text) ? "StonePlayer" : TxtNickname.Text.Trim();
            TxtRamSummary.Text = $"RAM: {ramMb} MB";
            TxtNickPreview.Text = $"Gracz: {nick}";
        }

        private void SetActiveNavButton(string activeTab)
        {
            var activeBg = (Brush)FindResource("BgCard");
            var activeBorder = (Brush)FindResource("BorderSubtle");
            var activeFg = (Brush)FindResource("TextPrimary");
            var inactiveFg = (Brush)FindResource("TextMuted");

            ApplyNavStyle(BtnTabPlay, activeTab == "Play", activeBg, activeBorder, activeFg, inactiveFg);
            ApplyNavStyle(BtnTabModrinth, activeTab == "Modrinth", activeBg, activeBorder, activeFg, inactiveFg);
            ApplyNavStyle(BtnTabSettings, activeTab == "Settings", activeBg, activeBorder, activeFg, inactiveFg);
        }

        private static void ApplyNavStyle(Button btn, bool active, Brush activeBg, Brush activeBorder, Brush activeFg, Brush inactiveFg)
        {
            btn.Background = active ? activeBg : Brushes.Transparent;
            btn.BorderBrush = active ? activeBorder : Brushes.Transparent;
            btn.Foreground = active ? activeFg : inactiveFg;
        }

        private void ShowTab(string tabName)
        {
            PanelPlay.Visibility = tabName == "Play" ? Visibility.Visible : Visibility.Collapsed;
            PanelModrinth.Visibility = tabName == "Modrinth" ? Visibility.Visible : Visibility.Collapsed;
            PanelSettings.Visibility = tabName == "Settings" ? Visibility.Visible : Visibility.Collapsed;
            SetActiveNavButton(tabName);
        }

        private void BtnTabPlay_Click(object sender, RoutedEventArgs e)
        {
            UpdateSummary();
            ShowTab("Play");
        }

        private void BtnTabModrinth_Click(object sender, RoutedEventArgs e)
        {
            ShowTab("Modrinth");
        }

        private void BtnTabSettings_Click(object sender, RoutedEventArgs e)
        {
            ShowTab("Settings");
        }

        private void TxtSearchQuery_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter)
            {
                BtnSearchModrinth_Click(sender, e);
            }
        }

        private async void BtnSearchModrinth_Click(object sender, RoutedEventArgs e)
        {
            string query = TxtSearchQuery.Text.Trim();
            string loader = (CmbLoader.SelectedItem as ComboBoxItem)?.Content?.ToString() ?? "Wszystkie";
            string version = CmbGameVersion.Text.Trim();

            BtnSearchModrinth.IsEnabled = false;
            TxtStatus.Text = "Szukam w Modrinth...";

            try
            {
                string url = BuildModrinthSearchUrl(query, loader, version);
                string json = await Http.GetStringAsync(url);
                List<ModrinthProjectItem> results = ParseModrinthResults(json);

                LstModrinthResults.ItemsSource = results;
                TxtStatus.Text = results.Count > 0
                    ? $"Znaleziono {results.Count} projektów."
                    : "Brak wyników dla podanych filtrów.";
            }
            catch (Exception ex)
            {
                TxtStatus.Text = $"Błąd Modrinth: {ex.Message}";
            }
            finally
            {
                BtnSearchModrinth.IsEnabled = true;
            }
        }

        private async void BtnDownloadProject_Click(object sender, RoutedEventArgs e)
        {
            if (sender is not Button btn || btn.Tag is not ModrinthProjectItem item)
                return;

            string loader = (CmbLoader.SelectedItem as ComboBoxItem)?.Content?.ToString() ?? "Wszystkie";
            string version = CmbGameVersion.Text.Trim();

            btn.IsEnabled = false;
            TxtStatus.Text = $"Pobieram listę wersji dla: {item.Title}...";

            try
            {
                string versionsUrl = $"https://api.modrinth.com/v2/project/{Uri.EscapeDataString(item.ProjectId)}/version";
                var queryParts = new List<string>();

                if (!string.Equals(loader, "Wszystkie", StringComparison.OrdinalIgnoreCase) &&
                    !string.Equals(loader, "Vanilla", StringComparison.OrdinalIgnoreCase))
                {
                    string loadersParam = $"[\"{loader.ToLowerInvariant()}\"]";
                    queryParts.Add("loaders=" + Uri.EscapeDataString(loadersParam));
                }

                if (!string.IsNullOrWhiteSpace(version) &&
                    !string.Equals(version, "Wszystkie", StringComparison.OrdinalIgnoreCase))
                {
                    string versionsParam = $"[\"{version}\"]";
                    queryParts.Add("game_versions=" + Uri.EscapeDataString(versionsParam));
                }

                if (queryParts.Count > 0)
                {
                    versionsUrl += "?" + string.Join("&", queryParts);
                }

                string versionsJson = await Http.GetStringAsync(versionsUrl);
                using var doc = JsonDocument.Parse(versionsJson);

                if (doc.RootElement.ValueKind != JsonValueKind.Array || doc.RootElement.GetArrayLength() == 0)
                {
                    TxtStatus.Text = $"Brak pliku pasującego do filtrów dla {item.Title}.";
                    return;
                }

                JsonElement latestRelease = doc.RootElement[0];
                if (!latestRelease.TryGetProperty("files", out JsonElement filesEl) ||
                    filesEl.ValueKind != JsonValueKind.Array ||
                    filesEl.GetArrayLength() == 0)
                {
                    TxtStatus.Text = $"Projekt {item.Title} nie udostępnił pliku do pobrania.";
                    return;
                }

                JsonElement targetFile = filesEl[0];
                foreach (JsonElement f in filesEl.EnumerateArray())
                {
                    if (f.TryGetProperty("primary", out JsonElement prim) && prim.ValueKind == JsonValueKind.True)
                    {
                        targetFile = f;
                        break;
                    }
                }

                string fileUrl = GetString(targetFile, "url", "");
                string fileName = GetString(targetFile, "filename", $"{item.Slug}.jar");

                if (string.IsNullOrWhiteSpace(fileUrl))
                {
                    TxtStatus.Text = $"Brak bezpośredniego linku dla {item.Title}.";
                    return;
                }

                string targetFolder = ResolveTargetFolder(item.ProjectType, fileName);
                Directory.CreateDirectory(targetFolder);
                string destinationPath = Path.Combine(targetFolder, fileName);

                TxtStatus.Text = $"Pobieranie {fileName}...";
                byte[] fileBytes = await Http.GetByteArrayAsync(fileUrl);
                await File.WriteAllBytesAsync(destinationPath, fileBytes);

                TxtStatus.Text = $"Pobrano: {fileName} -> {Path.GetFileName(targetFolder)}";
            }
            catch (Exception ex)
            {
                TxtStatus.Text = $"Błąd pobierania: {ex.Message}";
            }
            finally
            {
                btn.IsEnabled = true;
            }
        }

        private string ResolveTargetFolder(string projectType, string fileName)
        {
            if (fileName.EndsWith(".mrpack", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(projectType, "modpack", StringComparison.OrdinalIgnoreCase))
            {
                return Path.Combine(_stoneDirectory, "modpacks");
            }

            if (string.Equals(projectType, "resourcepack", StringComparison.OrdinalIgnoreCase))
            {
                return Path.Combine(_stoneDirectory, "resourcepacks");
            }

            if (string.Equals(projectType, "shader", StringComparison.OrdinalIgnoreCase))
            {
                return Path.Combine(_stoneDirectory, "shaderpacks");
            }

            return Path.Combine(_stoneDirectory, "mods");
        }

        private static string BuildModrinthSearchUrl(string query, string loader, string version)
        {
            var encodedQuery = Uri.EscapeDataString(query);
            var facetGroups = new List<string>();

            if (!string.Equals(loader, "Wszystkie", StringComparison.OrdinalIgnoreCase))
            {
                string apiLoader = loader.ToLowerInvariant();
                facetGroups.Add($"[\"categories:{apiLoader}\"]");
            }

            if (!string.IsNullOrWhiteSpace(version) &&
                !string.Equals(version, "Wszystkie", StringComparison.OrdinalIgnoreCase))
            {
                facetGroups.Add($"[\"versions:{version}\"]");
            }

            string url = $"https://api.modrinth.com/v2/search?query={encodedQuery}&limit=30";
            if (facetGroups.Count > 0)
            {
                string facetsJson = "[" + string.Join(",", facetGroups) + "]";
                url += "&facets=" + Uri.EscapeDataString(facetsJson);
            }

            return url;
        }

        private static List<ModrinthProjectItem> ParseModrinthResults(string json)
        {
            var items = new List<ModrinthProjectItem>();
            using var doc = JsonDocument.Parse(json);

            if (!doc.RootElement.TryGetProperty("hits", out JsonElement hitsElement) ||
                hitsElement.ValueKind != JsonValueKind.Array)
            {
                return items;
            }

            foreach (JsonElement hit in hitsElement.EnumerateArray())
            {
                string projectId = GetString(hit, "project_id", "");
                string title = GetString(hit, "title", "Bez nazwy");
                string description = GetString(hit, "description", "");
                string projectType = GetString(hit, "project_type", "mod");
                string slug = GetString(hit, "slug", "");
                string author = GetString(hit, "author", "nieznany");
                int downloads = hit.TryGetProperty("downloads", out JsonElement dl) && dl.TryGetInt32(out int dVal)
                    ? dVal
                    : 0;

                var loaders = new List<string>();
                if (hit.TryGetProperty("categories", out JsonElement cats) && cats.ValueKind == JsonValueKind.Array)
                {
                    foreach (JsonElement c in cats.EnumerateArray())
                    {
                        string? val = c.GetString();
                        if (!string.IsNullOrWhiteSpace(val))
                        {
                            loaders.Add(val);
                        }
                    }
                }

                string latestVersion = "brak";
                if (hit.TryGetProperty("versions", out JsonElement vers) &&
                    vers.ValueKind == JsonValueKind.Array &&
                    vers.GetArrayLength() > 0)
                {
                    latestVersion = vers[0].GetString() ?? "brak";
                }

                string loaderText = loaders.Count > 0 ? string.Join(", ", loaders.Take(4)) : "brak";
                items.Add(new ModrinthProjectItem
                {
                    ProjectId = string.IsNullOrWhiteSpace(projectId) ? slug : projectId,
                    Title = title,
                    Description = description,
                    ProjectType = projectType,
                    ProjectTypeLabel = projectType.ToUpperInvariant(),
                    Slug = slug,
                    MetaSummary = $"Autor: {author} | Pobrań: {downloads:N0} | Najnowsza: {latestVersion} | Tagi: {loaderText}"
                });
            }

            return items;
        }

        private static string GetString(JsonElement obj, string propName, string fallback)
        {
            if (obj.TryGetProperty(propName, out JsonElement el) && el.ValueKind == JsonValueKind.String)
            {
                return el.GetString() ?? fallback;
            }
            return fallback;
        }

        private void BtnOpenFolder_Click(object sender, RoutedEventArgs e)
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = _stoneDirectory,
                UseShellExecute = true
            });
        }

        private async void BtnLaunch_Click(object sender, RoutedEventArgs e)
        {
            SaveConfig();

            string nick = string.IsNullOrWhiteSpace(TxtNickname.Text) ? "StonePlayer" : TxtNickname.Text.Trim();
            int ramMb = (int)SliderRam.Value;
            string version = (CmbVersion.SelectedItem as ComboBoxItem)?.Content?.ToString() ?? "1.21.4";

            BtnLaunch.IsEnabled = false;
            TxtStatus.Text = $"Sprawdzam i pobieram pliki wersji {version}...";

            try
            {
                var mcPath = new MinecraftPath(_stoneDirectory);
                var launcher = new MinecraftLauncher(mcPath);

                launcher.FileProgressChanged += (_, args) =>
                {
                    Dispatcher.Invoke(() =>
                    {
                        TxtStatus.Text = $"Pobieranie ({version}): {args.Name} ({args.ProgressedFileCount}/{args.TotalFileCount})";
                    });
                };

                await launcher.InstallAsync(version);

                TxtStatus.Text = $"Budowanie procesu dla '{nick}' ({ramMb} MB)...";

                var launchOption = new MLaunchOption
                {
                    Session = MSession.CreateOfflineSession(nick),
                    MaximumRamMb = ramMb
                };

                var process = await launcher.BuildProcessAsync(version, launchOption);
                process.Start();

                TxtStatus.Text = $"Uruchomiono Minecraft {version} jako {nick} ({ramMb} MB).";
            }
            catch (Exception ex)
            {
                TxtStatus.Text = $"Błąd uruchamiania: {ex.Message}";
            }
            finally
            {
                BtnLaunch.IsEnabled = true;
            }
        }
    }

    public sealed class ModrinthProjectItem
    {
        public string ProjectId { get; init; } = "";
        public string Title { get; init; } = "";
        public string Description { get; init; } = "";
        public string ProjectType { get; init; } = "";
        public string ProjectTypeLabel { get; init; } = "";
        public string Slug { get; init; } = "";
        public string MetaSummary { get; init; } = "";
    }

    public sealed class LauncherConfig
    {
        public string Nickname { get; set; } = "StonePlayer";
        public int RamMb { get; set; } = 4096;
        public string SelectedVersion { get; set; } = "1.21.4";
    }
}
