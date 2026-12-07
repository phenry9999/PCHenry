using Microsoft.Identity.Client;
using System.Globalization;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text.Json;

namespace TodoSubtasksExport;

public class Program {
    private const string ClientId = "409cee26-59c8-427a-8e2b-f1c1a8cf6772";
    private const string ListId = "AQMkADAwATE2MTQwLTk2OWYtYTliMC0wMAItMDAKAC4AAAN3kSN5J9cdS5FPF_B5CunpAAEAE7NXWKqEu0SmARY19NmvFgAAAgESAAAA";
    private const string GoogleListName = "Tasks.MigratedFromTodo";
    private static readonly string[] Scopes = { "Tasks.Read" };

    private static HttpClient _http = null!;

    private static async Task<int> Main(string[] args) {
        try {
            var clientId = args.Length > 0 ? args[0] : ClientId;

            var app = PublicClientApplicationBuilder.Create(clientId)
                .WithAuthority("https://login.microsoftonline.com/consumers")
                .WithDefaultRedirectUri()
                .Build();

            EnableTokenCache(app.UserTokenCache);

            AuthenticationResult auth;
            try {
                var account = (await app.GetAccountsAsync()).FirstOrDefault();
                try {
                    if (account == null) throw new MsalUiRequiredException("no_account", "No cached account.");
                    auth = await app.AcquireTokenSilent(Scopes, account).ExecuteAsync();
                }
                catch (MsalUiRequiredException) {
                    Console.WriteLine("No usable cached token; signing in with device code.");
                    auth = await app.AcquireTokenWithDeviceCode(Scopes, dc => {
                        Console.WriteLine(dc.Message);
                        return Task.CompletedTask;
                    }).ExecuteAsync();
                }
            }
            catch (MsalException ex) {
                Console.Error.WriteLine($"Sign-in failed: {ex.Message}");
                return 2;
            }

            _http = new HttpClient { BaseAddress = new Uri("https://graph.microsoft.com/v1.0/") };
            Console.WriteLine($"Signed in as: {auth.Account.Username}");
            _http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", auth.AccessToken);

            using (var probe = await _http.GetAsync($"me/todo/lists/{ListId}")) {
                var pt = await probe.Content.ReadAsStringAsync();
                if (!probe.IsSuccessStatusCode) {
                    Console.Error.WriteLine($"List by id failed: {(int)probe.StatusCode} {pt}");
                    return 3;
                }
                using var pd = JsonDocument.Parse(pt);
                Console.WriteLine("List name: " + pd.RootElement.GetProperty("displayName").GetString());
            }

            var tasks = await GetAllAsync($"me/todo/lists/{ListId}/tasks?$filter=status ne 'completed'&$top=100");
            Console.WriteLine($"Found {tasks.Count} open tasks. First titles:");

            foreach (var t in tasks.Take(5))
                Console.WriteLine("  " + t.GetProperty("title").GetString());

            var items = new List<(string Title, string Notes, DateTime? Due)>();
            foreach (var t in tasks) {
                var title = (t.TryGetProperty("importance", out var imp) && imp.GetString() == "high" ? "★ " : "")
                            + (t.GetProperty("title").GetString()?.Trim() ?? "");
                if (title.Trim('★', ' ').Length == 0) continue;

                var lines = new List<string>();

                var taskId = t.GetProperty("id").GetString();
                var steps = await GetAllAsync($"me/todo/lists/{ListId}/tasks/{taskId}/checklistItems");
                foreach (var s in steps.Where(s => !s.GetProperty("isChecked").GetBoolean()))
                    lines.Add("- " + s.GetProperty("displayName").GetString());

                if (t.TryGetProperty("recurrence", out var rec) && rec.ValueKind == JsonValueKind.Object)
                    lines.Add(DescribeRecurrence(rec));

                if (t.TryGetProperty("body", out var body) && body.TryGetProperty("content", out var content)) {
                    var notes = content.GetString()?.Trim() ?? "";
                    if (notes.Length > 0) lines.Add(notes);
                }

                DateTime? due = null;
                if (t.TryGetProperty("dueDateTime", out var d) && d.ValueKind == JsonValueKind.Object
                    && DateTime.TryParse(d.GetProperty("dateTime").GetString(), CultureInfo.InvariantCulture,
                        DateTimeStyles.None, out var parsed))
                    due = parsed.Date;

                var text = string.Join("\n", lines);
                if (text.Length > 8192) text = text[..8192];
                items.Add((title, text, due));
            }

            var google = await GoogleTasksWriter.ConnectAsync();
            var googleListId = await google.GetOrCreateListAsync(GoogleListName);
            var added = await google.AddTasksAsync(googleListId, items);
            Console.WriteLine($"Added {added} new tasks to Google Tasks list '{GoogleListName}'.");
            return 0;
        }
        finally {
            Console.ReadLine();
        }
    }

    private static string DescribeRecurrence(JsonElement rec) {
        var p = rec.GetProperty("pattern");
        var type = p.GetProperty("type").GetString() ?? "";
        var interval = p.TryGetProperty("interval", out var i) ? i.GetInt32() : 1;
        var unit = type.ToLowerInvariant() switch {
            "daily" => "day",
            "weekly" => "week",
            "absolutemonthly" or "relativemonthly" => "month",
            "absoluteyearly" or "relativeyearly" => "year",
            _ => type
        };
        var text = "Repeats: every " + (interval > 1 ? $"{interval} {unit}s" : unit);
        if (p.TryGetProperty("daysOfWeek", out var days) && days.ValueKind == JsonValueKind.Array && days.GetArrayLength() > 0)
            text += " on " + string.Join(", ", days.EnumerateArray().Select(x => x.GetString()));
        if (p.TryGetProperty("dayOfMonth", out var dom) && dom.ValueKind == JsonValueKind.Number && dom.GetInt32() > 0)
            text += $" (day {dom.GetInt32()})";
        return text;
    }

    private static readonly string CachePath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "TodoSubtasksExport", "msal.cache");

    private static void EnableTokenCache(ITokenCache cache) {
        var path = CachePath;
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);

        cache.SetBeforeAccess(args => {
            if (File.Exists(path))
                args.TokenCache.DeserializeMsalV3(ProtectedData.Unprotect(File.ReadAllBytes(path), null, DataProtectionScope.CurrentUser));
        });
        cache.SetAfterAccess(args => {
            if (args.HasStateChanged)
                File.WriteAllBytes(path, ProtectedData.Protect(args.TokenCache.SerializeMsalV3(), null, DataProtectionScope.CurrentUser));
        });
    }

    private static async Task<List<JsonElement>> GetAllAsync(string url) {
        var items = new List<JsonElement>();
        string? next = url;
        while (next != null) {
            using var resp = await _http.GetAsync(next);
            var text = await resp.Content.ReadAsStringAsync();
            if (!resp.IsSuccessStatusCode) throw new Exception($"{(int)resp.StatusCode} {text}");
            using var doc = JsonDocument.Parse(text);
            foreach (var e in doc.RootElement.GetProperty("value").EnumerateArray())
                items.Add(e.Clone());
            next = doc.RootElement.TryGetProperty("@odata.nextLink", out var nl) ? nl.GetString() : null;
        }
        return items;
    }
}