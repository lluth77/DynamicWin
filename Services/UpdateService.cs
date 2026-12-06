using System;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Reflection;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;

namespace DynamicIsland;

public sealed record UpdateCheckResult(bool Available, string Version, string Url, string Message);

public static class UpdateService
{
    static readonly HttpClient Http = new() { Timeout = Timeout.InfiniteTimeSpan };
    static string latestAssetUrl = "";
    static string latestVersion = "";
    static UpdateService() { Http.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("DynamicWin", "1.0")); }
    public static string CurrentVersion => Assembly.GetExecutingAssembly().GetName().Version?.ToString(3) ?? "1.1.0";

    public static async Task<UpdateCheckResult> CheckAsync(bool force = false)
    {
        try
        {
            var s = AppSettings.Current;
            if (!force && DateTime.UtcNow - s.LastUpdateCheckUtc < TimeSpan.FromHours(24))
                return new(false, CurrentVersion, "", "Проверка уже выполнялась в последние 24 часа.");
            using var response = await Http.GetAsync("https://api.github.com/repos/lluth77/DynamicWin/releases/latest");
            if (!response.IsSuccessStatusCode) return new(false, CurrentVersion, "", "GitHub не вернул опубликованный релиз.");
            using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            string tag = doc.RootElement.TryGetProperty("tag_name", out var t) ? t.GetString() ?? "" : "";
            string url = doc.RootElement.TryGetProperty("html_url", out var u) ? u.GetString() ?? "https://github.com/lluth77/DynamicWin/releases" : "https://github.com/lluth77/DynamicWin/releases";
            string latest = tag.TrimStart('v', 'V');
            latestAssetUrl = "";
            if (doc.RootElement.TryGetProperty("assets", out var assets) && assets.ValueKind == JsonValueKind.Array)
                foreach (var asset in assets.EnumerateArray())
                    if (asset.TryGetProperty("name", out var n) && n.GetString() == "DynamicIsland-Windows-x64.zip"
                        && asset.TryGetProperty("browser_download_url", out var a))
                        latestAssetUrl = a.GetString() ?? "";
            s.LastUpdateCheckUtc = DateTime.UtcNow; s.Save();
            bool newer = Version.TryParse(latest, out var remote) && Version.TryParse(CurrentVersion, out var current) && remote > current;
            latestVersion = newer ? latest : "";
            if (newer && App.Island != null)
                Application.Current.Dispatcher.Invoke(() => App.Island.Post(new Card { Key = "update-available", Kind = CardKind.Notification,
                    Title = "Доступно обновление", Subtitle = "Нажмите, чтобы скачать и установить " + latest,
                    AppName = "DynamicWin", Glyph = "↑", GlyphIsText = true, Seconds = 0 }));
            return new(newer, latest, url, newer ? (latestAssetUrl.Length > 0 ? "Найдено обновление." : "Релиз найден, но ZIP не прикреплён.") : "Установлена актуальная версия.");
        }
        catch (Exception ex) { Log.Write("update check: " + ex.Message); return new(false, CurrentVersion, "", "Не удалось проверить обновления. Проверьте подключение."); }
    }

    public static async Task InstallLatestAsync()
    {
        string asset = latestAssetUrl;
        string version = latestVersion;
        if (string.IsNullOrWhiteSpace(asset) || string.IsNullOrWhiteSpace(version))
        {
            var result = await CheckAsync(true);
            asset = latestAssetUrl; version = latestVersion;
            if (!result.Available || string.IsNullOrWhiteSpace(asset))
            {
                MessageBox.Show("Не удалось получить ZIP обновления. Откройте страницу релиза и проверьте наличие архива.", "DynamicIsland", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
        }

        string baseDir = AppContext.BaseDirectory;
        string zip = Path.Combine(Path.GetTempPath(), "DynamicIsland-update-" + version + ".zip");
        try
        {
            await Application.Current.Dispatcher.InvokeAsync(() => App.Island?.ShowUpdateStatus(
                "Скачивание обновления", "Подготовка загрузки " + version));

            using (var response = await Http.GetAsync(asset, HttpCompletionOption.ResponseHeadersRead))
            {
                response.EnsureSuccessStatusCode();
                long total = response.Content.Headers.ContentLength ?? -1;
                long received = 0;
                byte[] buffer = new byte[128 * 1024];
                await using var input = await response.Content.ReadAsStreamAsync();
                await using var output = new FileStream(zip, FileMode.Create, FileAccess.Write, FileShare.None, buffer.Length, true);
                int read;
                while ((read = await input.ReadAsync(buffer, 0, buffer.Length)) > 0)
                {
                    await output.WriteAsync(buffer, 0, read);
                    received += read;
                    string amount = received >= 1024 * 1024
                        ? $"{received / 1024d / 1024d:0.0} МБ"
                        : $"{Math.Max(1, received / 1024)} КБ";
                    string percent = total > 0 ? Math.Clamp(received * 100d / total, 0, 100).ToString("0") + "%" : "";
                    await Application.Current.Dispatcher.InvokeAsync(() => App.Island?.ShowUpdateStatus(
                        "Скачивание обновления", "DynamicIsland " + version,
                        amount + (percent.Length > 0 ? " · " + percent : ""),
                        total > 0 ? received / (double)total : -1));
                }
            }

            await Application.Current.Dispatcher.InvokeAsync(() => App.Island?.ShowUpdateStatus(
                "Подготовка установки", "Приложение сейчас закроется и запустится заново.", "100%", 1.0));
            await Task.Delay(1800);

            string helper = Path.Combine(Path.GetTempPath(), "DynamicIsland-Updater-" + version + ".exe");
            using (var archive = ZipFile.OpenRead(zip))
            {
                var helperEntry = archive.GetEntry("DynamicIsland-Updater.exe")
                    ?? throw new InvalidDataException("В архиве отсутствует компонент установки обновлений.");
                helperEntry.ExtractToFile(helper, true);
            }

            var start = new ProcessStartInfo(helper) { UseShellExecute = false, WorkingDirectory = baseDir };
            start.ArgumentList.Add(zip);
            start.ArgumentList.Add(baseDir);
            start.ArgumentList.Add(Environment.ProcessId.ToString());
            Process.Start(start);
            Application.Current.Dispatcher.BeginInvoke(new Action(() => Application.Current.Shutdown()));
        }
        catch (Exception ex)
        {
            Log.Write("update install: " + ex);
            try
            {
                await Application.Current.Dispatcher.InvokeAsync(() => App.Island?.ShowUpdateStatus(
                    "Ошибка обновления", "Старая версия приложения осталась запущенной."));
            }
            catch { }
            MessageBox.Show("Не удалось установить обновление: " + ex.Message, "DynamicIsland", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }
}
