using System.Text.Json;

namespace TeamTicker.Services;

public sealed class GameStateStore
{
    private readonly string _path;
    private readonly Dictionary<string, string> _sent = new(StringComparer.OrdinalIgnoreCase);
    private static readonly JsonSerializerOptions JsonOpts = new() { WriteIndented = true };

    public GameStateStore(string path)
    {
        _path = path;
        try
        {
            if (File.Exists(path))
            {
                var json = File.ReadAllText(path);
                var data = JsonSerializer.Deserialize<Dictionary<string, string>>(json, JsonOpts);
                if (data != null)
                {
                    foreach (var kv in data) _sent[kv.Key] = kv.Value;
                }
            }
        }
        catch { /* ignore corrupt state */ }
    }

    public bool WasSent(string userName, string league, string teamId, string eventId)
        => _sent.ContainsKey(Key(userName, league, teamId, eventId));

    public void MarkSent(string userName, string league, string teamId, string eventId)
    {
        _sent[Key(userName, league, teamId, eventId)] = DateTimeOffset.UtcNow.ToString("O");
    }

    public void Save()
    {
        var dir = Path.GetDirectoryName(_path);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        File.WriteAllText(_path, JsonSerializer.Serialize(_sent, JsonOpts));
    }

    private static string Key(string userName, string league, string teamId, string eventId)
        => $"{userName}|{league}|{teamId}|{eventId}";
}
