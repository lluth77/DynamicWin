using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows.Threading;

namespace DynamicIsland;

/// <summary>Запись каталога (addons/index.json).</summary>
public sealed class AddonInfo
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Description { get; set; } = "";
    public string Author { get; set; } = "";
    public string Version { get; set; } = "1.0";
    public string Icon { get; set; } = "🧩";
    /// <summary>Путь к addon.json относительно папки addons/ (по умолчанию «id/addon.json»).</summary>
    public string Manifest { get; set; } = "";
}

public sealed class AddonSource
{
    public string Url { get; set; } = "";
    /// <summary>Путь к значению в JSON-ответе через точку, например «current.temperature_2m» или «rates.RUB».</summary>
    public string Path { get; set; } = "";
    public int RefreshMinutes { get; set; } = 15;
}

/// <summary>Содержимое addon.json. Аддоны описательные: кода нет, только данные.</summary>
public sealed class AddonManifest
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    /// <summary>idle-text — текст на пустом островке; reminder — периодическое напоминание.</summary>
    public string Type { get; set; } = "";
    public string Template { get; set; } = "";
    public AddonSource? Source { get; set; }
    public string Title { get; set; } = "";
    public string Text { get; set; } = "";
    public string Glyph { get; set; } = "";
    public int EveryMinutes { get; set; } = 60;
}

sealed class AddonCatalog { public List<AddonInfo> Addons { get; set; } = new(); }
sealed class AddonRecord { public string Version { get; set; } = ""; public bool Enabled { get; set; } = true; }
sealed class AddonState { public Dictionary<string, AddonRecord> Installed { get; set; } = new(); }

/// <summary>
/// Каталог и запуск аддонов. Каталог лежит в репозитории в папке addons/ (index.json), остров скачивает его по HTTPS.
/// Аддоны только описательные (JSON): показывают текст на пустом островке или шлют напоминания, чужой код не выполняется.
/// </summary>
public sealed class AddonManager
{
    public static readonly AddonManager Instance = new();

    public const string CatalogBase = "https://raw.githubusercontent.com/lluth77/DynamicWin/main/addons/";

    static readonly HttpClient Http = CreateClient();
    static readonly Regex IdRx = new("^[a-z0-9][a-z0-9_-]{0,40}$", RegexOptions.Compiled);
    static readonly Regex ValueRx = new(@"\{value(?::([^}]*))?\}", RegexOptions.Compiled);
    static readonly JsonSerializerOptions Json = new() { PropertyNameCaseInsensitive = true, WriteIndented = true };

    static string Dir => System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "DynamicIsland", "addons");
    static string StatePath => System.IO.Path.Combine(Dir, "state.json");

    AddonState state = new();
    readonly Dictionary<string, AddonManifest> loaded = new();
    readonly Dictionary<string, string> values = new();
    readonly Dictionary<string, DateTime> nextFetch = new();
    readonly Dictionary<string, DateTime> nextRemind = new();
    DispatcherTimer? timer;
    string lastIdle = "\0";

    static HttpClient CreateClient()
    {
        var c = new HttpClient { Timeout = TimeSpan.FromSeconds(10), MaxResponseContentBufferSize = 512 * 1024 };
        c.DefaultRequestHeaders.UserAgent.ParseAdd("DynamicIsland-Addons/1.0");
        return c;
    }

    // ───── запуск ─────

    public void Start()
    {
        LoadState();
        Reload();
        timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        timer.Tick += (_, _) => Tick();
        timer.Start();
        Tick();
    }

    public void Stop() => timer?.Stop();

    void LoadState()
    {
        try
        {
            if (File.Exists(StatePath))
                state = JsonSerializer.Deserialize<AddonState>(File.ReadAllText(StatePath), Json) ?? new();
        }
        catch (Exception ex) { Log.Write("addons state: " + ex.Message); state = new(); }
    }

    void SaveState()
    {
        try
        {
            Directory.CreateDirectory(Dir);
            File.WriteAllText(StatePath, JsonSerializer.Serialize(state, Json));
        }
        catch (Exception ex) { Log.Write("addons save: " + ex.Message); }
    }

    void Reload()
    {
        loaded.Clear();
        nextFetch.Clear();
        nextRemind.Clear();
        foreach (var kv in state.Installed)
        {
            if (!kv.Value.Enabled || !IdRx.IsMatch(kv.Key)) continue;
            try
            {
                string file = System.IO.Path.Combine(Dir, kv.Key + ".json");
                if (!File.Exists(file)) continue;
                var m = JsonSerializer.Deserialize<AddonManifest>(File.ReadAllText(file), Json);
                if (m != null) { m.Id = kv.Key; loaded[kv.Key] = m; }
            }
            catch (Exception ex) { Log.Write("addon load " + kv.Key + ": " + ex.Message); }
        }
    }

    // ───── работа аддонов ─────

    void Tick()
    {
        var now = DateTime.Now;
        var parts = new List<string>();

        foreach (var kv in loaded)
        {
            string id = kv.Key;
            var m = kv.Value;

            if (m.Type == "idle-text" && !string.IsNullOrWhiteSpace(m.Template))
            {
                if (m.Source != null && (!nextFetch.TryGetValue(id, out var nf) || now >= nf))
                {
                    nextFetch[id] = now.AddMinutes(Math.Max(1, m.Source.RefreshMinutes));
                    _ = FetchValueAsync(id, m.Source);
                }
                parts.Add(RenderTemplate(m.Template, id, now));
            }
            else if (m.Type == "reminder")
            {
                if (!nextRemind.TryGetValue(id, out var nr))
                    nextRemind[id] = now.AddMinutes(Math.Max(1, m.EveryMinutes));
                else if (now >= nr)
                {
                    nextRemind[id] = now.AddMinutes(Math.Max(1, m.EveryMinutes));
                    Notify(m);
                }
            }
        }

        string idle = string.Join("  ·  ", parts);
        if (idle.Length > 60) idle = idle.Substring(0, 60);
        if (idle != lastIdle)
        {
            lastIdle = idle;
            App.Island?.SetIdleText(idle);
        }
    }

    string RenderTemplate(string tpl, string id, DateTime now)
    {
        string s = tpl
            .Replace("{time}", now.ToString("HH:mm", CultureInfo.InvariantCulture))
            .Replace("{date}", now.ToString("dd.MM", CultureInfo.InvariantCulture));
        return ValueRx.Replace(s, m => FormatValue(id, m.Groups[1].Success ? m.Groups[1].Value : null));
    }

    string FormatValue(string id, string? fmt)
    {
        if (!values.TryGetValue(id, out var v)) return "–";
        if (fmt != null && double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out var d))
        {
            try { return d.ToString(fmt, CultureInfo.InvariantCulture); } catch { return v; }
        }
        return v;
    }

    async Task FetchValueAsync(string id, AddonSource src)
    {
        try
        {
            if (!IsSafeUrl(src.Url)) return;
            string json = await Http.GetStringAsync(src.Url);
            using var doc = JsonDocument.Parse(json);
            JsonElement el = doc.RootElement;
            foreach (var seg in (src.Path ?? "").Split('.', StringSplitOptions.RemoveEmptyEntries))
            {
                if (el.ValueKind == JsonValueKind.Array && int.TryParse(seg, out int i) && i >= 0 && i < el.GetArrayLength()) el = el[i];
                else if (el.ValueKind == JsonValueKind.Object && el.TryGetProperty(seg, out var next)) el = next;
                else return;
            }
            string v = el.ValueKind == JsonValueKind.String ? (el.GetString() ?? "") : el.GetRawText();
            if (v.Length > 40) v = v.Substring(0, 40);
            values[id] = v;
        }
        catch (Exception ex) { Log.Write("addon fetch " + id + ": " + ex.Message); }
    }

    void Notify(AddonManifest m)
    {
        string name = string.IsNullOrWhiteSpace(m.Name) ? "Аддон" : m.Name;
        App.Island?.Post(new Card
        {
            Key = "addon:" + m.Id, Kind = CardKind.Notification,
            Title = string.IsNullOrWhiteSpace(m.Title) ? name : m.Title, Subtitle = m.Text,
            AppName = name, Glyph = string.IsNullOrEmpty(m.Glyph) ? "A" : m.Glyph, GlyphIsText = true,
            AvatarColor = Palette.Avatar(name), Seconds = AppSettings.Current.NotificationSeconds
        });
    }

    /// <summary>Только HTTPS и обычные имена хостов (без IP-адресов и localhost).</summary>
    static bool IsSafeUrl(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var u)) return false;
        return u.Scheme == Uri.UriSchemeHttps && u.HostNameType == UriHostNameType.Dns
               && u.Host != "localhost" && u.Host.Contains('.');
    }

    // ───── каталог, установка, удаление ─────

    public bool IsInstalled(string id) => state.Installed.ContainsKey(id);
    public bool IsEnabled(string id) => state.Installed.TryGetValue(id, out var r) && r.Enabled;

    public async Task<List<AddonInfo>?> FetchCatalogAsync()
    {
        try
        {
            string json = await Http.GetStringAsync(CatalogBase + "index.json");
            var cat = JsonSerializer.Deserialize<AddonCatalog>(json, Json);
            return cat?.Addons.Where(a => IdRx.IsMatch(a.Id)).ToList() ?? new List<AddonInfo>();
        }
        catch (Exception ex)
        {
            Log.Write("addons catalog: " + ex.Message);
            return null;
        }
    }

    /// <summary>Возвращает null при успехе или текст ошибки.</summary>
    public async Task<string?> InstallAsync(AddonInfo info)
    {
        try
        {
            if (!IdRx.IsMatch(info.Id)) return "Некорректный id аддона";
            string rel = string.IsNullOrWhiteSpace(info.Manifest) ? info.Id + "/addon.json" : info.Manifest;
            if (rel.Contains("..") || rel.Contains(':') || rel.Contains('\\') || rel.StartsWith('/')) return "Некорректный путь к аддону";

            string json = await Http.GetStringAsync(CatalogBase + rel);
            var m = JsonSerializer.Deserialize<AddonManifest>(json, Json);
            if (m == null || (m.Type != "idle-text" && m.Type != "reminder")) return "Этот тип аддона не поддерживается";
            if (m.Source != null && !IsSafeUrl(m.Source.Url)) return "В аддоне небезопасная ссылка";

            m.Id = info.Id;
            if (string.IsNullOrWhiteSpace(m.Name)) m.Name = info.Name;

            Directory.CreateDirectory(Dir);
            File.WriteAllText(System.IO.Path.Combine(Dir, info.Id + ".json"), JsonSerializer.Serialize(m, Json));
            state.Installed[info.Id] = new AddonRecord { Version = info.Version, Enabled = true };
            SaveState();
            Reload();
            Tick();
            return null;
        }
        catch (Exception ex)
        {
            Log.Write("addon install " + info.Id + ": " + ex.Message);
            return "Не удалось скачать аддон";
        }
    }

    public void Remove(string id)
    {
        try { File.Delete(System.IO.Path.Combine(Dir, id + ".json")); } catch { }
        state.Installed.Remove(id);
        values.Remove(id);
        SaveState();
        Reload();
        Tick();
    }

    public void SetEnabled(string id, bool on)
    {
        if (!state.Installed.TryGetValue(id, out var r)) return;
        r.Enabled = on;
        SaveState();
        Reload();
        Tick();
    }
}
