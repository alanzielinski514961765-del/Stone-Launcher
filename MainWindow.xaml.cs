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
using Microsoft.Win32;

namespace StoneLauncher
{
    public partial class MainWindow : Window
    {
        private readonly string _stoneDirectory;
        private readonly string _configPath;
        private readonly string _skinsDirectory;
        private static readonly HttpClient Http = CreateHttpClient();

        private List<SavedServerItem> _savedServers = [];
        private string? _selectedServerId;
        private string? _activeSkinPath;

        public MainWindow()
        {
            InitializeComponent();

            string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            _stoneDirectory = Path.Combine(appData, ".stone_minecraft");
            _configPath = Path.Combine(_stoneDirectory, "launcher_config.json");
            _skinsDirectory = Path.Combine(_stoneDirectory, "skins");

            Directory.CreateDirectory(_stoneDirectory);
            Directory.CreateDirectory(_skinsDirectory);
            Directory.CreateDirectory(Path.Combine(_stoneDirectory, "mods"));
            Directory.CreateDirectory(Path.Combine(_stoneDirectory, "resourcepacks"));
            Directory.CreateDirectory(Path.Combine(_stoneDirectory, "shaderpacks"));
            Directory.CreateDirectory(Path.Combine(_stoneDirectory, "modpacks"));

            TxtDataDir.Text = $"Katalog:\n{_stoneDirectory}";
            LoadConfig();
            TryLoadStoneBackground();
            RefreshServersList();
            LoadSkinPreview();
            UpdateRamLabels();
            UpdateSummary();
            SetActiveNavButton("Play");
            _ = LoadAvailableVersionsAsync();
        }

        private static HttpClient CreateHttpClient()
        {
            var client = new HttpClient
            {
                Timeout = TimeSpan.FromSeconds(25)
            };
            client.DefaultRequestHeaders.UserAgent.ParseAdd("StoneLauncher/1.4 (github.com)");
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

                if (!string.IsNullOrWhiteSpace(cfg.SelectedLoader))
                {
                    foreach (ComboBoxItem item in CmbLaunchLoader.Items)
                    {
                        if (string.Equals(item.Content?.ToString(), cfg.SelectedLoader, StringComparison.OrdinalIgnoreCase))
                        {
                            CmbLaunchLoader.SelectedItem = item;
                            break;
                        }
                    }
                }

                if (cfg.SavedServers != null)
                    _savedServers = cfg.SavedServers;

                _selectedServerId = cfg.SelectedServerId;
                _activeSkinPath = cfg.SkinPath;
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
                    SelectedVersion = (CmbVersion.SelectedItem as ComboBoxItem)?.Content?.ToString() ?? "1.21.4",
                    SelectedLoader = (CmbLaunchLoader.SelectedItem as ComboBoxItem)?.Content?.ToString() ?? "Vanilla",
                    SavedServers = _savedServers,
                    SelectedServerId = _selectedServerId,
                    SkinPath = _activeSkinPath
                };

                string json = JsonSerializer.Serialize(cfg, new JsonSerializerOptions { WriteIndented = true });
                File.WriteAllText(_configPath, json);
            }
            catch
            {
            }
        }

        private async Task LoadAvailableVersionsAsync()
        {
            string preferredVersion = (CmbVersion.SelectedItem as ComboBoxItem)?.Content?.ToString() ?? "1.21.4";

            try
            {
                var mcPath = new MinecraftPath(_stoneDirectory);
                var launcher = new MinecraftLauncher(mcPath);
                var versions = await launcher.GetAllVersionsAsync();

                var releaseIds = versions
                    .Where(v => string.Equals(v.Type, "release", StringComparison.OrdinalIgnoreCase))
                    .Select(v => v.Name)
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToList();

                if (releaseIds.Count == 0)
                    return;

                Dispatcher.Invoke(() =>
                {
                    CmbVersion.Items.Clear();
                    foreach (string id in releaseIds)
                    {
                        CmbVersion.Items.Add(new ComboBoxItem { Content = id });
                    }

                    foreach (ComboBoxItem item in CmbVersion.Items)
                    {
                        if (string.Equals(item.Content?.ToString(), preferredVersion, StringComparison.OrdinalIgnoreCase))
                        {
                            CmbVersion.SelectedItem = item;
                            return;
                        }
                    }

                    if (CmbVersion.Items.Count > 0)
                        CmbVersion.SelectedIndex = 0;
                });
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

        private void BtnSelectSkin_Click(object sender, RoutedEventArgs e)
        {
            var dlg = new OpenFileDialog
            {
                Filter = "Plik skina PNG (*.png)|*.png",
                Title = "Wybierz plik skina Minecraft (.png)"
            };

            if (dlg.ShowDialog() != true)
                return;

            try
            {
                string nick = string.IsNullOrWhiteSpace(TxtNickname.Text) ? "StonePlayer" : TxtNickname.Text.Trim();
                string safeNick = string.Concat(nick.Where(ch => char.IsLetterOrDigit(ch) || ch is '_' or '-'));
                if (string.IsNullOrWhiteSpace(safeNick))
                    safeNick = "StonePlayer";

                string storedSkinPath = Path.Combine(_skinsDirectory, $"{safeNick}.png");
                File.Copy(dlg.FileName, storedSkinPath, overwrite: true);
                File.Copy(dlg.FileName, Path.Combine(_stoneDirectory, "skin.png"), overwrite: true);

                _activeSkinPath = storedSkinPath;
                SaveConfig();
                LoadSkinPreview();
                UpdateSummary();
                TxtStatus.Text = $"Zapisano skin dla gracza {nick}.";
            }
            catch (Exception ex)
            {
                TxtStatus.Text = $"Błąd zapisu skina: {ex.Message}";
            }
        }

        private void BtnClearSkin_Click(object sender, RoutedEventArgs e)
        {
            _activeSkinPath = null;
            SaveConfig();
            LoadSkinPreview();
            UpdateSummary();
            TxtStatus.Text = "Usunięto przypisany skin.";
        }

        private void LoadSkinPreview()
        {
            if (!string.IsNullOrWhiteSpace(_activeSkinPath) && File.Exists(_activeSkinPath))
            {
                var bmp = new BitmapImage();
                bmp.BeginInit();
                bmp.UriSource = new Uri(_activeSkinPath, UriKind.Absolute);
                bmp.CacheOption = BitmapCacheOption.OnLoad;
                bmp.EndInit();
                ImgSkinPreview.Source = bmp;
                TxtSkinStatus.Text = "Skin: własny (.png)";
            }
            else
            {
                ImgSkinPreview.Source = null;
                TxtSkinStatus.Text = "Skin: domyślny";
            }
        }

        private void BtnAddServer_Click(object sender, RoutedEventArgs e)
        {
            string name = TxtServerName.Text.Trim();
            string host = TxtServerHost.Text.Trim();
            string portText = TxtServerPort.Text.Trim();

            if (string.IsNullOrWhiteSpace(host))
            {
                TxtStatus.Text = "Podaj adres IP lub domenę serwera.";
                return;
            }

            if (!int.TryParse(portText, out int port) || port <= 0 || port > 65535)
                port = 25565;

            if (string.IsNullOrWhiteSpace(name))
                name = host;

            var item = new SavedServerItem
            {
                Id = Guid.NewGuid().ToString("N"),
                Name = name,
                Host = host,
                Port = port
            };

            _savedServers.Add(item);
            _selectedServerId = item.Id;

            TxtServerName.Clear();
            TxtServerHost.Clear();
            TxtServerPort.Text = "25565";

            SaveConfig();
            RefreshServersList();
            UpdateSummary();
            TxtStatus.Text = $"Zapisano serwer: {item.Name} ({item.AddressDisplay})";
        }

        private void BtnSelectServer_Click(object sender, RoutedEventArgs e)
        {
            if (sender is not Button btn || btn.Tag is not SavedServerItem item)
                return;

            _selectedServerId = _selectedServerId == item.Id ? null : item.Id;
            SaveConfig();
            UpdateSummary();
            TxtStatus.Text = _selectedServerId != null
                ? $"Wybrano serwer: {item.Name} ({item.AddressDisplay})"
                : "Odznaczono serwer.";
        }

        private void BtnDeleteServer_Click(object sender, RoutedEventArgs e)
        {
            if (sender is not Button btn || btn.Tag is not SavedServerItem item)
                return;

            _savedServers.RemoveAll(s => s.Id == item.Id);
            if (_selectedServerId == item.Id)
                _selectedServerId = null;

            SaveConfig();
            RefreshServersList();
            UpdateSummary();
            TxtStatus.Text = $"Usunięto serwer: {item.Name}";
        }

        private void RefreshServersList()
        {
            LstServers.ItemsSource = null;
            LstServers.ItemsSource = _savedServers;
        }

        private SavedServerItem? GetSelectedServer()
        {
            if (string.IsNullOrWhiteSpace(_selectedServerId))
                return null;
            return _savedServers.FirstOrDefault(s => s.Id == _selectedServerId);
        }

        private void CmbVersion_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (!IsLoaded)
                return;
            SaveConfig();
        }

        private void CmbLaunchLoader_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (!IsLoaded)
                return;
            UpdateSummary();
            SaveConfig();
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
            string loader = (CmbLaunchLoader.SelectedItem as ComboBoxItem)?.Content?.ToString() ?? "Vanilla";
            TxtRamSummary.Text = $"RAM: {ramMb} MB • {loader}";
            TxtNickPreview.Text = $"Gracz: {nick}";

            var srv = GetSelectedServer();
            TxtSelectedServerPreview.Text = srv != null
                ? $"Serwer: {srv.Name} ({srv.AddressDisplay})"
                : "Serwer: brak (menu główne gry)";
        }

        private void SetActiveNavButton(string activeTab)
        {
            var activeBg = (Brush)FindResource("BgCard");
            var activeBorder = (Brush)FindResource("BorderSubtle");
            var activeFg = (Brush)FindResource("TextPrimary");
            var inactiveFg = (Brush)FindResource("TextMuted");

            ApplyNavStyle(BtnTabPlay, activeTab == "Play", activeBg, activeBorder, activeFg, inactiveFg);
            ApplyNavStyle(BtnTabServers, activeTab == "Servers", activeBg, activeBorder, activeFg, inactiveFg);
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
            PanelServers.Visibility = tabName == "Servers" ? Visibility.Visible : Visibility.Collapsed;
            PanelModrinth.Visibility = tabName == "Modrinth" ? Visibility.Visible : Visibility.Collapsed;
            PanelSettings.Visibility = tabName == "Settings" ? Visibility.Visible : Visibility.Collapsed;
            SetActiveNavButton(tabName);
        }

        private void BtnTabPlay_Click(object sender, RoutedEventArgs e)
        {
            UpdateSummary();
            ShowTab("Play");
        }

        private void BtnTabServers_Click(object sender, RoutedEventArgs e)
        {
            RefreshServersList();
            ShowTab("Servers");
        }

        private void BtnTabModrinth_Click(object sender, RoutedEventArgs e)
        {
            ShowTab("Modrinth");
        }

        private void BtnTabSettings_Click(object sender, RoutedEventArgs e)
        {
            LoadSkinPreview();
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

        private async Task<string> ResolveVersionForLoaderAsync(MinecraftLauncher launcher, string mcVersion, string loader)
        {
            if (string.Equals(loader, "Vanilla", StringComparison.OrdinalIgnoreCase))
            {
                await launcher.InstallAsync(mcVersion);
                return mcVersion;
            }

            if (string.Equals(loader, "Fabric", StringComparison.OrdinalIgnoreCase))
            {
                await launcher.InstallAsync(mcVersion);
                string profileUrl = $"https://meta.fabricmc.net/v2/versions/loader/{Uri.EscapeDataString(mcVersion)}";
                string json = await Http.GetStringAsync(profileUrl);
                using var doc = JsonDocument.Parse(json);

                if (doc.RootElement.ValueKind != JsonValueKind.Array || doc.RootElement.GetArrayLength() == 0)
                    throw new InvalidOperationException($"Fabric nie obsługuje wersji {mcVersion}.");

                string? loaderVersion = null;
                foreach (JsonElement entry in doc.RootElement.EnumerateArray())
                {
                    if (entry.TryGetProperty("loader", out JsonElement loaderEl) &&
                        loaderEl.TryGetProperty("version", out JsonElement verEl))
                    {
                        loaderVersion = verEl.GetString();
                        break;
                    }
                }

                if (string.IsNullOrWhiteSpace(loaderVersion))
                    throw new InvalidOperationException($"Nie znaleziono wersji Fabric Loader dla {mcVersion}.");

                string fabricProfileJsonUrl = $"https://meta.fabricmc.net/v2/versions/loader/{Uri.EscapeDataString(mcVersion)}/{Uri.EscapeDataString(loaderVersion)}/profile/json";
                string profileJson = await Http.GetStringAsync(fabricProfileJsonUrl);
                using var profDoc = JsonDocument.Parse(profileJson);
                string versionId = profDoc.RootElement.TryGetProperty("id", out JsonElement idEl) && !string.IsNullOrWhiteSpace(idEl.GetString())
                    ? idEl.GetString()!
                    : $"fabric-loader-{loaderVersion}-{mcVersion}";

                string versionDir = Path.Combine(_stoneDirectory, "versions", versionId);
                Directory.CreateDirectory(versionDir);
                await File.WriteAllTextAsync(Path.Combine(versionDir, $"{versionId}.json"), profileJson);

                await launcher.InstallAsync(versionId);
                return versionId;
            }

            if (string.Equals(loader, "Forge", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(loader, "NeoForge", StringComparison.OrdinalIgnoreCase))
            {
                await launcher.InstallAsync(mcVersion);
                var allVersions = await launcher.GetAllVersionsAsync();
                string needle = loader.ToLowerInvariant();

                var matching = allVersions
                    .Where(v => v.Name.Contains(mcVersion, StringComparison.OrdinalIgnoreCase) &&
                               v.Name.Contains(needle, StringComparison.OrdinalIgnoreCase))
                    .Select(v => v.Name)
                    .FirstOrDefault();

                if (!string.IsNullOrWhiteSpace(matching))
                {
                    await launcher.InstallAsync(matching);
                    return matching;
                }

                throw new InvalidOperationException(
                    $"Brak zainstalowanego profilu {loader} dla {mcVersion} w .stone_minecraft\\versions (uruchom instalator {loader} wskazując folder .stone_minecraft).");
            }

            await launcher.InstallAsync(mcVersion);
            return mcVersion;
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
            string loader = (CmbLaunchLoader.SelectedItem as ComboBoxItem)?.Content?.ToString() ?? "Vanilla";
            var selectedServer = GetSelectedServer();

            BtnLaunch.IsEnabled = false;
            TxtStatus.Text = $"Przygotowuję {loader} dla wersji {version}...";

            try
            {
                var mcPath = new MinecraftPath(_stoneDirectory);
                var launcher = new MinecraftLauncher(mcPath);

                launcher.FileProgressChanged += (_, args) =>
                {
                    Dispatcher.Invoke(() =>
                    {
                        TxtStatus.Text = $"Pobieranie ({loader} {version}): {args.Name}";
                    });
                };

                string resolvedVersionId = await ResolveVersionForLoaderAsync(launcher, version, loader);

                TxtStatus.Text = $"Budowanie procesu dla '{nick}' ({ramMb} MB, {loader})...";

                var launchOption = new MLaunchOption
                {
                    Session = MSession.CreateOfflineSession(nick),
                    MaximumRamMb = ramMb
                };

                if (selectedServer != null)
                {
                    launchOption.ServerIp = selectedServer.Host;
                    launchOption.ServerPort = selectedServer.Port;
                }

                var process = await launcher.BuildProcessAsync(resolvedVersionId, launchOption);
                process.Start();

                TxtStatus.Text = selectedServer != null
                    ? $"Uruchomiono {resolvedVersionId} ({selectedServer.AddressDisplay}) jako {nick}."
                    : $"Uruchomiono {resolvedVersionId} jako {nick} ({ramMb} MB).";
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

    public sealed class SavedServerItem
    {
        public string Id { get; set; } = "";
        public string Name { get; set; } = "";
        public string Host { get; set; } = "";
        public int Port { get; set; } = 25565;
        public string AddressDisplay => $"{Host}:{Port}";
    }

    public sealed class LauncherConfig
    {
        public string Nickname { get; set; } = "StonePlayer";
        public int RamMb { get; set; } = 4096;
        public string SelectedVersion { get; set; } = "1.21.4";
        public string SelectedLoader { get; set; } = "Vanilla";
        public List<SavedServerItem> SavedServers { get; set; } = [];
        public string? SelectedServerId { get; set; }
        public string? SkinPath { get; set; }
    }
}
