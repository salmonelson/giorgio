using Giorgio.Interop;

namespace Giorgio.Services;

/// <summary>Dodaje Giorgia do menu Start. Programu się nie instaluje, więc nikt inny tego nie zrobi.</summary>
public sealed class StartMenuService(ConfigStore configStore, Logger logger)
{
    private static readonly string LinkPath =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), "Giorgio.lnk");

    /// <summary>
    /// Tworzy skrót tylko raz: usuniętego przez użytkownika nie przywraca. Poprawia go,
    /// gdy folder z programem został przeniesiony.
    /// </summary>
    public void EnsureShortcut()
    {
        if (Environment.ProcessPath is not { } program)
            return;
        try
        {
            var isNeeded = File.Exists(LinkPath) ? !File.Exists(ShellLink.ReadTarget(LinkPath)) : !configStore.Current.HasStartMenuShortcut;
            if (isNeeded)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(LinkPath)!);
                ShellLink.Create(LinkPath, program);
            }

            if (configStore.Current.HasStartMenuShortcut)
                return;
            configStore.Current.HasStartMenuShortcut = true;
            configStore.Save();
        }
        catch (Exception ex)
        {
            // Bez skrótu wszystko inne działa.
            logger.Warning("Nie udało się dodać programu do menu Start.", ex);
        }
    }
}
