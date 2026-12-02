using Microsoft.Identity.Client;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text.Json;

namespace TodoSubtasksExport;

public class Program {
    // Entra app registration: "Personal Microsoft accounts", public client flows = Yes, Graph delegated Tasks.Read.
    private const string ClientId = "409cee26-59c8-427a-8e2b-f1c1a8cf6772";
    private const string ListName = "Family";
    // Taken from the to-do.live.com URL of the Family list; Graph doesn't enumerate this list by name.
    private const string FamilyListId = "AQMkADAwATE2MTQwLTk2OWYtYTliMC0wMAItMDAKAC4AAAN3kSN5J9cdS5FPF_B5CunpAAEAQLNwedFSyEeEQIAje3z6lwABdqUJAwAAAA==";
    //private const string TaskTitle = "Sensual Love game for mir and I";
    private const string TaskTitle = "Task Title would go here";
    //private const string OutputPath = @"c:\temp\SensualLoveGameForMirAndI.txt";
    private const string OutputPath = @"c:\temp\TaskTitleNameOfFile.txt";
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
            Console.WriteLine($"Token cache: {CachePath} (exists: {File.Exists(CachePath)})");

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

            var listId = FamilyListId;
            using (var probe = await _http.GetAsync($"me/todo/lists/{listId}")) {
                if (!probe.IsSuccessStatusCode) {
                    Console.Error.WriteLine($"List by id failed: {(int)probe.StatusCode} {await probe.Content.ReadAsStringAsync()}");
                    return 3;
                }
            }
            var tasks = await GetAllAsync($"me/todo/lists/{listId}/tasks");
            var task = tasks.FirstOrDefault(t =>
                string.Equals(t.GetProperty("title").GetString()?.Trim(), TaskTitle, StringComparison.OrdinalIgnoreCase));
            if (task.ValueKind == JsonValueKind.Undefined) {
                Console.Error.WriteLine($"Task '{TaskTitle}' not found in '{ListName}'.");
                return 4;
            }
            var taskId = task.GetProperty("id").GetString();

            var steps = await GetAllAsync($"me/todo/lists/{listId}/tasks/{taskId}/checklistItems");
            var open = steps
                .Where(s => !s.GetProperty("isChecked").GetBoolean())
                .Select(s => "-" + s.GetProperty("displayName").GetString() ?? "")
                .ToList();

            Directory.CreateDirectory(Path.GetDirectoryName(OutputPath)!);
            await File.WriteAllLinesAsync(OutputPath, open);
            Console.WriteLine($"Saved {open.Count} uncompleted subtasks to {OutputPath}");
            return 0;
        }
        finally {
            Console.ReadLine();
        }
    }

    private static readonly string CachePath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "TodoSubtasksExport", "msal.cache");

    // Persists tokens (encrypted for the current Windows user) so sign-in is only needed once.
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
            resp.EnsureSuccessStatusCode();
            using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync());
            foreach (var e in doc.RootElement.GetProperty("value").EnumerateArray())
                items.Add(e.Clone());
            next = doc.RootElement.TryGetProperty("@odata.nextLink", out var nl) ? nl.GetString() : null;
        }
        return items;
    }
}
