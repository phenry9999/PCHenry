using System.Net.Http.Headers;
using System.Text.Json;
using Microsoft.Identity.Client;

// Register an app at https://entra.microsoft.com (App registrations):
//  - Supported account types: "Personal Microsoft accounts only" (or any directory + personal)
//  - Authentication > Add platform > Mobile and desktop > https://login.microsoftonline.com/common/oauth2/nativeclient
//  - Authentication > "Allow public client flows" = Yes
//  - API permissions > Microsoft Graph > Delegated > Tasks.Read
// Then pass the Application (client) ID as args[0] or set TODO_CLIENT_ID.
const string ListName = "Family";
const string TaskTitle = "Sensual Love game for mir and I";
const string OutputPath = @"c:\temp\SensualLoveGameForMirAndI.txt";
string[] scopes = { "Tasks.Read" };

var clientId = args.Length > 0 ? args[0] : Environment.GetEnvironmentVariable("TODO_CLIENT_ID");
if (string.IsNullOrWhiteSpace(clientId))
{
    Console.Error.WriteLine("Usage: TodoSubtasksExport <client-id>  (or set TODO_CLIENT_ID)");
    return 1;
}

var app = PublicClientApplicationBuilder.Create(clientId)
    .WithAuthority("https://login.microsoftonline.com/consumers")
    .WithDefaultRedirectUri()
    .Build();

AuthenticationResult auth;
try
{
    auth = await app.AcquireTokenWithDeviceCode(scopes, dc =>
    {
        Console.WriteLine(dc.Message);
        return Task.CompletedTask;
    }).ExecuteAsync();
}
catch (MsalException ex)
{
    Console.Error.WriteLine($"Sign-in failed: {ex.Message}");
    return 2;
}

using var http = new HttpClient { BaseAddress = new Uri("https://graph.microsoft.com/v1.0/") };
http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", auth.AccessToken);

async Task<List<JsonElement>> GetAllAsync(string url)
{
    var items = new List<JsonElement>();
    string? next = url;
    while (next != null)
    {
        using var resp = await http.GetAsync(next);
        resp.EnsureSuccessStatusCode();
        using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync());
        foreach (var e in doc.RootElement.GetProperty("value").EnumerateArray())
            items.Add(e.Clone());
        next = doc.RootElement.TryGetProperty("@odata.nextLink", out var nl) ? nl.GetString() : null;
    }
    return items;
}

var lists = await GetAllAsync("me/todo/lists");
var list = lists.FirstOrDefault(l =>
    string.Equals(l.GetProperty("displayName").GetString(), ListName, StringComparison.OrdinalIgnoreCase));
if (list.ValueKind == JsonValueKind.Undefined)
{
    Console.Error.WriteLine($"List '{ListName}' not found. Lists: " +
        string.Join(", ", lists.Select(l => l.GetProperty("displayName").GetString())));
    return 3;
}
var listId = list.GetProperty("id").GetString();

var tasks = await GetAllAsync($"me/todo/lists/{listId}/tasks");
var task = tasks.FirstOrDefault(t =>
    string.Equals(t.GetProperty("title").GetString()?.Trim(), TaskTitle, StringComparison.OrdinalIgnoreCase));
if (task.ValueKind == JsonValueKind.Undefined)
{
    Console.Error.WriteLine($"Task '{TaskTitle}' not found in '{ListName}'.");
    return 4;
}
var taskId = task.GetProperty("id").GetString();

var steps = await GetAllAsync($"me/todo/lists/{listId}/tasks/{taskId}/checklistItems");
var open = steps
    .Where(s => !s.GetProperty("isChecked").GetBoolean())
    .Select(s => s.GetProperty("displayName").GetString() ?? "")
    .ToList();

Directory.CreateDirectory(Path.GetDirectoryName(OutputPath)!);
await File.WriteAllLinesAsync(OutputPath, open);
Console.WriteLine($"Saved {open.Count} uncompleted subtasks to {OutputPath}");
return 0;
