using Google.Apis.Auth.OAuth2;
using Google.Apis.Services;
using Google.Apis.Tasks.v1;
using Google.Apis.Tasks.v1.Data;
using Google.Apis.Util.Store;

namespace TodoSubtasksExport;

public class GoogleTasksWriter {
    private static readonly string Dir = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "TodoSubtasksExport");

    private readonly TasksService _service;
    private GoogleTasksWriter(TasksService service) => _service = service;

    public static async Task<GoogleTasksWriter> ConnectAsync() {
        using var stream = File.OpenRead(Path.Combine(Dir, "google_client_secret.json"));
        var cred = await GoogleWebAuthorizationBroker.AuthorizeAsync(
            GoogleClientSecrets.FromStream(stream).Secrets,
            new[] { TasksService.Scope.Tasks },
            "user",
            CancellationToken.None,
            new FileDataStore(Path.Combine(Dir, "google-token"), true));
        return new GoogleTasksWriter(new TasksService(new BaseClientService.Initializer {
            HttpClientInitializer = cred,
            ApplicationName = "TodoExport"
        }));
    }

    public async Task<string> GetOrCreateListAsync(string name) {
        string? page = null;
        do {
            var req = _service.Tasklists.List();
            req.PageToken = page;
            var res = await req.ExecuteAsync();
            var hit = res.Items?.FirstOrDefault(l => string.Equals(l.Title, name, StringComparison.OrdinalIgnoreCase));
            if (hit != null) return hit.Id;
            page = res.NextPageToken;
        } while (page != null);
        return (await _service.Tasklists.Insert(new TaskList { Title = name }).ExecuteAsync()).Id;
    }

    // Skips tasks whose title + due date already exist in the list.
    public async Task<int> AddTasksAsync(string listId, IEnumerable<(string Title, string Notes, DateTime? Due)> items) {
        var existing = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        string? page = null;
        do {
            var req = _service.Tasks.List(listId);
            req.ShowCompleted = true;
            req.ShowHidden = true;
            req.MaxResults = 100;
            req.PageToken = page;
            var res = await req.ExecuteAsync();
            foreach (var t in res.Items ?? new List<Google.Apis.Tasks.v1.Data.Task>())
                existing.Add(Key(t.Title, t.Due));
            page = res.NextPageToken;
        } while (page != null);

        var added = 0;
        foreach (var (title, notes, due) in items) {
            var dueText = due?.ToString("yyyy-MM-dd") + (due == null ? null : "T00:00:00.000Z");
            if (!existing.Add(Key(title, dueText))) continue;
            await _service.Tasks.Insert(new Google.Apis.Tasks.v1.Data.Task {
                Title = title,
                Notes = notes.Length > 0 ? notes : null,
                Due = dueText
            }, listId).ExecuteAsync();
            added++;
        }
        return added;
    }

    private static string Key(string? title, string? due) =>
        (title ?? "").Trim() + "|" + (due is { Length: >= 10 } ? due[..10] : "");
}