using System.Diagnostics;
using System.IO.Compression;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace IronLog.Core;

public sealed partial class Store
{
    public Dictionary<string, byte[]> TrainingSnapshots() => Read(db =>
    {
        var options = new JsonSerializerOptions(Format.Json) { WriteIndented = false };
        var data = new Dictionary<string, object> { ["schema_version"] = SchemaVersion };
        void Include(params string[] tables)
        {
            foreach (var table in tables)
                data[table] = db.Rows($"SELECT * FROM {table} ORDER BY rowid");
        }

        Include("workouts", "items", "sets");
        var history = JsonSerializer.SerializeToUtf8Bytes(data, options);
        Include("exercises", "aliases", "import_lines", "plans", "plan_versions", "schedule");
        data["sources"] = db.Rows("SELECT id,name,imported FROM sources ORDER BY rowid");
        var extended = JsonSerializer.SerializeToUtf8Bytes(data, options);
        return new Dictionary<string, byte[]>
        {
            ["workout_history.json"] = history,
            ["workout_history.json.gz"] = Compress(history),
            ["training_backup.json.gz"] = Compress(extended)
        };
    });

    static byte[] Compress(byte[] data)
    {
        using var buffer = new MemoryStream();
        using (var gzip = new GZipStream(buffer, CompressionLevel.SmallestSize, leaveOpen: true))
            gzip.Write(data);
        return buffer.ToArray();
    }
}

public sealed record GitHubBackup(string Owner, string Repository, string RepositoryId, int Minutes)
{
    static string Config(Store store) => Path.Combine(store.Root, "github-backup.json");

    public static GitHubBackup? Load(Store store)
    {
        if (!File.Exists(Config(store))) return null;
        var settings = JsonSerializer.Deserialize<GitHubBackup>(File.ReadAllText(Config(store)), Format.Json)
            ?? throw new InvalidDataException("Пустые настройки GitHub.");
        settings.Validate();
        return settings;
    }

    void Validate()
    {
        if (!Regex.IsMatch(Owner ?? "", @"\A[A-Za-z0-9-]{1,39}\z") ||
            !Regex.IsMatch(Repository ?? "", @"\A[A-Za-z0-9_.-]{1,100}\z") ||
            string.IsNullOrWhiteSpace(RepositoryId) || Minutes is < 0 or > 1440)
            throw new InvalidDataException("Проверьте github-backup.json и интервал от 0 до 1440 минут.");
    }

    public void Save(Store store)
    {
        Validate();
        Store.AtomicFile(Config(store), file => File.WriteAllText(file, JsonSerializer.Serialize(this, Format.Json)));
    }

    async Task<string> Credential(CancellationToken token)
    {
        var start = new ProcessStartInfo("git.exe", "credential-manager get")
        {
            CreateNoWindow = true, UseShellExecute = false, RedirectStandardInput = true,
            RedirectStandardOutput = true, RedirectStandardError = true,
            WorkingDirectory = Environment.SystemDirectory
        };
        start.Environment["GCM_INTERACTIVE"] = "never";
        start.Environment["GIT_TERMINAL_PROMPT"] = "0";
        using var process = Process.Start(start) ?? throw new IOException("Не удалось запустить Git.");
        using var stop = token.Register(() =>
        {
            try { process.Kill(entireProcessTree: true); }
            catch (InvalidOperationException) { }
            catch (System.ComponentModel.Win32Exception) { }
        });
        var errors = process.StandardError.ReadToEndAsync(token);
        await process.StandardInput.WriteLineAsync($"protocol=https\nhost=github.com\nusername={Owner}\n");
        process.StandardInput.Close();
        var result = await process.StandardOutput.ReadToEndAsync(token);
        await process.WaitForExitAsync(token);
        await errors;
        var password = result.Split('\n').FirstOrDefault(line => line.StartsWith("password=", StringComparison.Ordinal));
        if (process.ExitCode != 0 || string.IsNullOrWhiteSpace(password?[9..]))
            throw new InvalidOperationException("Войдите в GitHub через Git Credential Manager.");
        return password[9..].Trim();
    }

    static async Task<JsonElement> Request(HttpClient client, string query, object variables, CancellationToken token)
    {
        using var response = await client.PostAsJsonAsync("https://api.github.com/graphql", new { query, variables }, token);
        response.EnsureSuccessStatusCode();
        var json = await response.Content.ReadFromJsonAsync<JsonElement>(token);
        if (json.TryGetProperty("errors", out _) || !json.TryGetProperty("data", out var data))
            throw new InvalidOperationException("GitHub отклонил запрос. Проверьте права доступа и состояние ветки.");
        return data;
    }

    // Git uses the SHA-1 of a typed, length-prefixed blob for its object ID.
    static string BlobId(byte[] content)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA1);
        hash.AppendData(Encoding.ASCII.GetBytes($"blob {content.Length}\0"));
        hash.AppendData(content);
        return Convert.ToHexStringLower(hash.GetHashAndReset());
    }

    public async Task<bool> SyncAsync(Store store, CancellationToken cancellation)
    {
        Validate();
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        timeout.CancelAfter(TimeSpan.FromSeconds(90));
        var token = timeout.Token;
        using var client = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false });
        client.DefaultRequestHeaders.UserAgent.ParseAdd("IronLog-Backup");
        client.DefaultRequestHeaders.Authorization = new("Bearer", await Credential(token));
        const string inspect = """
            query($owner:String!, $name:String!) {
              viewer { login }
              repository(owner:$owner, name:$name) {
                id visibility defaultBranchRef { id target { oid ... on Commit { tree { entries { name oid } } } } }
              }
            }
            """;
        var data = await Request(client, inspect, new { owner = Owner, name = Repository }, token);
        var repo = data.GetProperty("repository");
        if (repo.ValueKind != JsonValueKind.Object || repo.GetProperty("visibility").GetString() != "PRIVATE" ||
            repo.GetProperty("id").GetString() != RepositoryId ||
            !string.Equals(data.GetProperty("viewer").GetProperty("login").GetString(), Owner, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Отправка остановлена. Проверьте аккаунт и приватность репозитория.");
        var branch = repo.GetProperty("defaultBranchRef");
        if (branch.ValueKind != JsonValueKind.Object)
            throw new InvalidOperationException("Создайте первый коммит в приватном репозитории.");
        var head = branch.GetProperty("target");
        var existing = head.GetProperty("tree").GetProperty("entries").EnumerateArray()
            .ToDictionary(entry => entry.GetProperty("name").GetString()!, entry => entry.GetProperty("oid").GetString());
        var additions = store.TrainingSnapshots()
            .Where(file => existing.GetValueOrDefault(file.Key) != BlobId(file.Value))
            .Select(file => new { path = file.Key, contents = Convert.ToBase64String(file.Value) }).ToArray();
        if (additions.Length == 0) return false;

        const string commit = """
            mutation($input:CreateCommitOnBranchInput!) {
              createCommitOnBranch(input:$input) { commit { oid } }
            }
            """;
        var input = new
        {
            branch = new { id = branch.GetProperty("id").GetString() },
            expectedHeadOid = head.GetProperty("oid").GetString(),
            message = new { headline = "IronLog · резервная копия тренировок" },
            fileChanges = new { additions }
        };
        var saved = await Request(client, commit, new { input }, token);
        return saved.GetProperty("createCommitOnBranch").GetProperty("commit").GetProperty("oid").GetString() != null;
    }
}
