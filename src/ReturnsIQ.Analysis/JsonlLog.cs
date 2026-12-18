using System.Text.Json;

namespace ReturnsIQ.Analysis;

public static class JsonlLog
{
    private static readonly object Gate = new();
    private static readonly JsonSerializerOptions Opts = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    /// <summary>Set once at startup (e.g. data/logs). When null, logging is off.</summary>
    public static string? LogDirectory { get; set; }

    public static void Write(string fileName, object record)
    {
        if (LogDirectory is null) return;
        try
        {
            Directory.CreateDirectory(LogDirectory);
            var line = JsonSerializer.Serialize(record, Opts);
            lock (Gate) File.AppendAllText(Path.Combine(LogDirectory, fileName), line + Environment.NewLine);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Logging must never take the application down.
        }
    }
}