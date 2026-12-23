using Microsoft.Win32;

namespace Giorgio.Services;

/// <summary>Uruchamianie z systemem Windows przez klucz Run bieżącego użytkownika.</summary>
public sealed class StartupService(string baseKeyPath = @"SOFTWARE\Microsoft\Windows\CurrentVersion")
{
    /// <summary>Uruchomienie w tle: bez otwierania okna menedżera.</summary>
    public const string BackgroundArgument = "--background";

    private const string ValueName = "Giorgio";

    private readonly string _runKeyPath = baseKeyPath + @"\Run";

    /// <summary>Tu Menedżer zadań zapisuje, które programy użytkownik wyłączył z autostartu.</summary>
    private readonly string _approvedKeyPath = baseKeyPath + @"\Explorer\StartupApproved\Run";

    private static string Command => $"\"{Environment.ProcessPath}\" {BackgroundArgument}";

    /// <returns>False także wtedy, gdy wpis wskazuje inną kopię programu albo jest wyłączony w Menedżerze zadań.</returns>
    public bool IsEnabled()
    {
        using var run = Registry.CurrentUser.OpenSubKey(_runKeyPath);
        if (!string.Equals(run?.GetValue(ValueName) as string, Command, StringComparison.OrdinalIgnoreCase))
            return false;

        // Nieparzysty pierwszy bajt oznacza wpis wyłączony.
        using var approved = Registry.CurrentUser.OpenSubKey(_approvedKeyPath);
        return approved?.GetValue(ValueName) is not byte[] { Length: > 0 } state || state[0] % 2 == 0;
    }

    /// <exception cref="UnauthorizedAccessException">Zasady systemu blokują zmianę rejestru.</exception>
    public void SetEnabled(bool enabled)
    {
        using var run = Registry.CurrentUser.CreateSubKey(_runKeyPath);
        if (!enabled)
        {
            run.DeleteValue(ValueName, throwOnMissingValue: false);
            return;
        }

        run.SetValue(ValueName, Command);
        using var approved = Registry.CurrentUser.OpenSubKey(_approvedKeyPath, writable: true);
        approved?.DeleteValue(ValueName, throwOnMissingValue: false);
    }
}
