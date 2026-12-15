using System;
using System.IO;
using System.Text;

namespace ShutdownWidget.App.Services;

public static class AppPaths
{
    public static string DataDirectory { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "ShutdownWidget");

    public static string LogDirectory { get; } = Path.Combine(DataDirectory, "logs");

    public static string LogFile { get; } = Path.Combine(LogDirectory, "app.log");

    public static string SettingsFile { get; } = Path.Combine(DataDirectory, "settings.json");
}

public sealed class FileLogger
{
    private readonly object _gate = new();
    private readonly string _path;

    public FileLogger(string? path = null)
    {
        _path = path ?? AppPaths.LogFile;
    }

    public void Info(string message)
    {
        var line = $"[{DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss.fff zzz}] {message}{Environment.NewLine}";
        lock (_gate)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
                File.AppendAllText(_path, line, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            }
            catch
            {
                // Logging must never take the widget down.
            }
        }
    }
}
