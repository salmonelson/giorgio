namespace Giorgio.Services;

/// <summary>Zapis, który przerwany w dowolnej chwili pozostawia poprzednią zawartość pliku.</summary>
public static class AtomicFile
{
    public static string GetBackupPath(string path) => path + ".bak";

    /// <summary>Zapisuje plik, a jego poprzednią wersję zachowuje jako .bak.</summary>
    public static void Write(string path, byte[] content)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temporary = path + ".tmp";
        using (var stream = new FileStream(temporary, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            stream.Write(content);
            stream.Flush(flushToDisk: true);
        }

        if (File.Exists(path))
            File.Copy(path, GetBackupPath(path), overwrite: true);
        File.Move(temporary, path, overwrite: true);
    }
}
