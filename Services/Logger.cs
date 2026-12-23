using System.Globalization;
using System.Text;

namespace Giorgio.Services;

/// <summary>Prosty log do pliku. Nigdy nie rzuca wyjątków, bo jest wywoływany z procedur obsługi błędów.</summary>
public sealed class Logger(string logFile)
{
    private const long MaxFileSizeBytes = 2 * 1024 * 1024;
    private readonly Lock _gate = new();

    public string LogFile { get; } = logFile;

    public void Info(string message) => Write("INFO", message, null);

    public void Warning(string message, Exception? exception = null) => Write("WARN", message, exception);

    public void Error(string message, Exception? exception = null) => Write("ERROR", message, exception);

    private void Write(string level, string message, Exception? exception)
    {
        try
        {
            var timestamp = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture);
            var entry = $"{timestamp} [{level}] {message}{Environment.NewLine}";
            if (exception is not null)
                entry += exception + Environment.NewLine;

            lock (_gate)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(LogFile)!);
                RotateIfNeeded();

                // Drugie uruchomienie exe może pisać do tego samego pliku, stąd FileShare.ReadWrite.
                using var stream = new FileStream(LogFile, FileMode.Append, FileAccess.Write, FileShare.ReadWrite);
                stream.Write(Encoding.UTF8.GetBytes(entry));
            }
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"Zapis logu nie powiódł się: {ex}");
        }
    }

    private void RotateIfNeeded()
    {
        var file = new FileInfo(LogFile);
        if (!file.Exists || file.Length < MaxFileSizeBytes)
            return;

        try
        {
            File.Move(LogFile, LogFile + ".old", overwrite: true);
        }
        catch (IOException)
        {
            // Plik jest chwilowo otwarty gdzie indziej: dopisujemy dalej, rotacja uda się później.
        }
    }
}
