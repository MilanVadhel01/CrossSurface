using System.IO;
using CrossSurface.Core.Settings;

namespace CrossSurface.App.Diagnostics;

public sealed class FileLogger : IDisposable
{
    private readonly object _gate = new();
    private StreamWriter? _writer;
    private DateOnly _currentDay;

    public static string LogsDirectory => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "CrossSurface",
        "logs");

    public AppLogLevel MinimumLevel { get; set; } = AppLogLevel.Info;

    public void Log(AppLogLevel level, string message)
    {
        if (level < MinimumLevel) return;

        string line = $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} [{level.ToString().ToUpperInvariant()}] {message}";
        lock (_gate)
        {
            try
            {
                DateOnly today = DateOnly.FromDateTime(DateTime.Now);
                if (_writer == null || _currentDay != today)
                {
                    _writer?.Dispose();
                    Directory.CreateDirectory(LogsDirectory);
                    string file = Path.Combine(LogsDirectory, $"crosssurface-{today:yyyyMMdd}.log");
                    _writer = new StreamWriter(new FileStream(file, FileMode.Append, FileAccess.Write, FileShare.ReadWrite))
                    {
                        AutoFlush = true
                    };
                    _currentDay = today;
                }
                _writer.WriteLine(line);
            }
            catch
            {
            }
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            _writer?.Dispose();
            _writer = null;
        }
    }
}
