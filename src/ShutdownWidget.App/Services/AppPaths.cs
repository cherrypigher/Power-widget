using System;
using System.Collections.Concurrent;
using System.IO;
using System.Text;
using System.Threading;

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

public sealed class FileLogger : IDisposable
{
    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);
    private readonly BlockingCollection<string> _queue = new(new ConcurrentQueue<string>(), 2048);
    private readonly string _path;
    private readonly Thread _writer;

    public FileLogger(string? path = null)
    {
        _path = path ?? AppPaths.LogFile;
        _writer = new Thread(WriterLoop)
        {
            IsBackground = true,
            Name = "ShutdownWidget.FileLogger",
        };
        _writer.Start();
    }

    public void Info(string message)
    {
        var line = $"[{DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss.fff zzz}] {message}{Environment.NewLine}";
        // Never block the UI thread on disk I/O; drop lines if the queue is saturated.
        _queue.TryAdd(line);
    }

    public void Dispose()
    {
        try
        {
            _queue.CompleteAdding();
        }
        catch (ObjectDisposedException)
        {
            return;
        }

        _writer.Join(1000);
        _queue.Dispose();
    }

    private void WriterLoop()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
        }
        catch
        {
            return;
        }

        foreach (var line in _queue.GetConsumingEnumerable())
        {
            try
            {
                File.AppendAllText(_path, line, Utf8NoBom);
            }
            catch
            {
                // Logging must never take the widget down.
            }
        }
    }
}
