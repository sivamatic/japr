using System.Text.RegularExpressions;

namespace Japr.Core;

/// <summary>Port of engine/dictation_engine/context.py. Keep the two in sync.</summary>
public static class Categorizer
{
    public static readonly string[] Categories = { "email", "work_messaging", "personal_messaging", "code", "document", "other" };

    static readonly Dictionary<string, HashSet<string>> Apps = new()
    {
        ["email"] = new() { "outlook", "olk", "thunderbird", "mail", "superhuman", "spark", "com.google.android.gm", "com.microsoft.office.outlook" },
        ["work_messaging"] = new() { "teams", "ms-teams", "msteams", "slack", "webex", "zoom", "com.microsoft.teams", "com.slack" },
        ["personal_messaging"] = new() { "whatsapp", "telegram", "signal", "messages", "discord", "messenger", "com.whatsapp",
            "org.telegram.messenger", "org.thoughtcrime.securesms", "com.google.android.apps.messaging", "com.discord" },
        ["code"] = new() { "code", "cursor", "windsurf", "zed", "devenv", "idea64", "pycharm64", "rider64", "windowsterminal", "wt",
            "powershell", "pwsh", "cmd", "conhost", "iterm2", "terminal", "warp", "ghostty", "alacritty", "sublime_text", "xcode",
            "android studio", "studio64" },
        ["document"] = new() { "winword", "word", "notion", "obsidian", "onenote", "pages", "evernote", "com.microsoft.office.word",
            "notion.id", "md.obsidian" },
    };

    static readonly (Regex Pattern, string Category)[] Urls =
    {
        (new Regex(@"mail\.google\.|outlook\.(live|office|office365)\.com|mail\.yahoo\."), "email"),
        (new Regex(@"app\.slack\.com|teams\.(microsoft|live)\.com"), "work_messaging"),
        (new Regex(@"web\.whatsapp\.com|messenger\.com|web\.telegram\.org|discord\.com"), "personal_messaging"),
        (new Regex(@"github\.com|gitlab\.|dev\.azure\.com|vscode\.dev|codespaces"), "code"),
        (new Regex(@"docs\.google\.com|notion\.so|office\.com|sharepoint\.com|loop\.microsoft"), "document"),
    };

    public static readonly HashSet<string> Browsers = new() { "chrome", "msedge", "firefox", "brave", "arc", "safari", "opera", "vivaldi",
        "com.android.chrome", "org.mozilla.firefox" };

    public static string NormaliseApp(string? app)
    {
        if (string.IsNullOrWhiteSpace(app)) return "";
        var name = app.Trim().Replace('\\', '/');
        name = name[(name.LastIndexOf('/') + 1)..].ToLowerInvariant();
        return name.EndsWith(".exe") || name.EndsWith(".app") ? name[..^4] : name;
    }

    public static string Categorize(string? app, string? title = null, string? url = null)
    {
        var name = NormaliseApp(app);
        foreach (var (category, names) in Apps)
            if (names.Contains(name)) return category;

        var haystack = (url ?? "").ToLowerInvariant();
        if (haystack.Length == 0 && (Browsers.Contains(name) || name.Length == 0))
            haystack = (title ?? "").ToLowerInvariant();
        foreach (var (pattern, category) in Urls)
            if (pattern.IsMatch(haystack)) return category;

        if (!string.IsNullOrEmpty(title) && Browsers.Contains(name))
        {
            var t = title.ToLowerInvariant();
            if (t.Contains("gmail") || t.Contains("outlook")) return "email";
            if (t.Contains("slack") || t.Contains("teams")) return "work_messaging";
            if (t.Contains("whatsapp")) return "personal_messaging";
        }
        return "other";
    }
}
