using Giorgio.Models;

namespace Giorgio.Views;

/// <summary>Przesunięcie widgeta względem ostatnio zapisanego miejsca, w pikselach fizycznych.</summary>
/// <param name="CanSnap">Czy wyrównać do siatki; strzałki służą do dokładnego ustawiania, więc jej nie używają.</param>
/// <param name="IsFinished">Koniec przesuwania: położenie trzeba zapisać.</param>
public sealed record WidgetMove(int DeltaX, int DeltaY, bool CanSnap, bool IsFinished);

/// <summary>Okno widgeta na pulpicie. Zgłasza kliknięcia i przesunięcia, a decyzje podejmuje menedżer widgetów.</summary>
public interface IWidgetWindow
{
    IntPtr Handle { get; }
    bool IsVisible { get; }

    /// <summary>Użytkownik właśnie przesuwa widget, więc nie należy ustawiać go z zewnątrz.</summary>
    bool IsBeingMoved { get; }

    /// <summary>Kliknięcie przy zablokowanych pozycjach; argumentem jest rodzaj kliknięcia.</summary>
    event EventHandler<ClickTrigger>? Clicked;

    event EventHandler<WidgetMove>? Moving;

    /// <summary>Przeciąganie przerwane przez system; okno trzeba odstawić na zapisane miejsce.</summary>
    event EventHandler? MoveCancelled;

    event EventHandler? DpiMessageReceived;

    /// <summary>Pokazuje okno (jeśli jest ukryte) w podanym miejscu.</summary>
    void ShowAt(PixelRect rect);
    void Hide();
    void Close();

    /// <summary>Ustawia okno tuż nad ikonami pulpitu, jeśli system zmienił kolejność okien.</summary>
    /// <returns>False, gdy okno już tam było.</returns>
    bool RestoreZOrder();
}
