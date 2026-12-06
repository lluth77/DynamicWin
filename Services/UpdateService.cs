using System;
using System.Reflection;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows;

namespace DynamicIsland;

public sealed record UpdateCheckResult(bool Available, string Version, string Url, string Message);

public static class UpdateService
{
    static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(12) };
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
            s.LastUpdateCheckUtc = DateTime.UtcNow; s.Save();
            bool newer = Version.TryParse(latest, out var remote) && Version.TryParse(CurrentVersion, out var current) && remote > current;
            if (newer && App.Island != null)
                Application.Current.Dispatcher.Invoke(() => App.Island.Post(new Card { Key = "update-available", Kind = CardKind.Notification,
                    Title = "Доступно обновление", Subtitle = "Нажмите на уведомление, чтобы открыть страницу релиза.",
                    AppName = "DynamicWin", Glyph = "↑", GlyphIsText = true, Seconds = 0 }));
            return new(newer, latest, url, newer ? "Найдено обновление." : "Установлена актуальная версия.");
        }
        catch (Exception ex) { Log.Write("update check: " + ex.Message); return new(false, CurrentVersion, "", "Не удалось проверить обновления. Проверьте подключение."); }
    }
}
