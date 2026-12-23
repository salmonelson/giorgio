using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows.Threading;

namespace Giorgio.Services;

/// <summary>
/// Pilnuje kolejności okien: sprawdza ją po zmianie aktywnego okna i po każdym ich przestawieniu.
/// Samo aktywne okno nie wystarcza, bo po „Pokaż pulpit” system zgłasza je nawet z sekundowym opóźnieniem.
/// Sprawdzenie jest powtarzane, bo okna są przestawiane w kilku krokach.
/// Tworzyć w wątku UI.
/// </summary>
public sealed class DesktopOrderWatcher : IDisposable
{
    private const uint EventSystemForeground = 0x0003;
    private const uint EventObjectReorder = 0x8004;
    private const uint WinEventOutOfContext = 0x0000;
    private const uint WinEventSkipOwnProcess = 0x0002;

    /// <summary>Przerwy między sprawdzeniami po zmianie w systemie; pierwsza ogranicza też ich częstość.</summary>
    private static readonly int[] FollowUpDelaysMs = [20, 40, 80, 160, 300, 500];

    /// <summary>Spokojne sprawdzanie w tle na wypadek zmiany, o której system nie powiadomił.</summary>
    private const int IdleDelayMs = 1500;

    // Inny program może uparcie układać okna po swojemu, a odpowiadanie na każdy jego ruch zajęłoby cały procesor.
    // Każda poprawka i każde powiadomienie zużywa więc część cierpliwości (od 0 do 1), a spokój ją przywraca.
    // „Pokaż pulpit” zużywa jej niewiele, nawet użyte kilka razy z rzędu.
    private const double RepairCost = 1 / 30.0;
    private const double EventCost = 1 / 500.0;
    private const double RecoveryPerSecond = 0.2;

    // Pole chroni delegata przed usunięciem przez GC, dopóki system trzyma jego adres.
    private readonly WinEventProc _callback;
    private readonly Func<bool> _repairOrder;
    private readonly Dispatcher _dispatcher = Dispatcher.CurrentDispatcher;
    private readonly DispatcherTimer _timer = new();
    private readonly IntPtr _desktop = GetDesktopWindow();
    private IntPtr[] _hooks = [];
    private DispatcherOperation? _queuedCheck;
    private int _followUpIndex = FollowUpDelaysMs.Length;
    private double _usedPatience;
    private long _lastCheck = Environment.TickCount64;

    /// <param name="repairOrder">Ustawia okna na właściwych miejscach; zwraca false, gdy wszystkie już na nich były.</param>
    public DesktopOrderWatcher(Logger logger, Func<bool> repairOrder)
    {
        _repairOrder = repairOrder;
        _callback = (_, eventId, window, _, _, _, _) =>
        {
            // Kolejność okien najwyższego poziomu zmienia się „w pulpicie”; zmiany wewnątrz programów nas nie dotyczą.
            if (IsListening && (eventId == EventSystemForeground || window == _desktop))
                OnOrderChanged();
        };
        _timer.Tick += (_, _) => Check();
        ScheduleNext();
        StartListening();
        if (!IsListening)
            logger.Warning("Nie można śledzić kolejności okien. Widgety mogą z opóźnieniem wracać po „Pokaż pulpit”.", new Win32Exception());
    }

    private bool IsListening => _hooks.Length > 0;

    private void StartListening() =>
        _hooks =
        [
            .. new[] { EventSystemForeground, EventObjectReorder }.Select(eventId => SetWinEventHook(
                eventId, eventId, IntPtr.Zero, _callback, 0, 0, WinEventOutOfContext | WinEventSkipOwnProcess))
                .Where(hook => hook != IntPtr.Zero)
        ];

    /// <summary>Samo pomijanie powiadomień nie wystarcza: dopóki czekają w kolejce, WPF wstrzymuje mniej pilne zadania.</summary>
    private void StopListening()
    {
        foreach (var hook in _hooks)
            UnhookWinEvent(hook);
        _hooks = [];
    }

    private void OnOrderChanged()
    {
        UsePatience(EventCost);
        if (!IsListening)
            return;

        _followUpIndex = 0;
        // Zdarzenia przychodzą seriami; w trakcie serii sprawdza już uruchomiony zegar.
        if (Environment.TickCount64 - _lastCheck >= FollowUpDelaysMs[0])
            QueueCheck();
        else if (_timer.Interval.TotalMilliseconds > FollowUpDelaysMs[0])
            ScheduleNext();
    }

    /// <summary>
    /// Nie przestawiamy okien w samym powiadomieniu: gdyby inny program odpowiadał na to tym samym,
    /// kolejne powiadomienia przychodziłyby bez końca i aplikacja przestałaby reagować na cokolwiek innego.
    /// </summary>
    private void QueueCheck() => _queuedCheck ??= _dispatcher.BeginInvoke(DispatcherPriority.Normal, Check);

    private void Check()
    {
        _queuedCheck = null;
        var now = Environment.TickCount64;
        if (_repairOrder())
            UsePatience(RepairCost);
        else
            _usedPatience = Math.Max(0, _usedPatience - (now - _lastCheck) / 1000.0 * RecoveryPerSecond);
        _lastCheck = now;

        if (!IsListening && _usedPatience == 0)
            StartListening();
        ScheduleNext();
    }

    private void UsePatience(double cost)
    {
        _usedPatience = Math.Min(1, _usedPatience + cost);
        if (_usedPatience < 1 || !IsListening)
            return;
        // Do odzyskania cierpliwości wystarczą spokojne sprawdzenia w tle.
        StopListening();
        _followUpIndex = FollowUpDelaysMs.Length;
    }

    private void ScheduleNext()
    {
        var delay = _followUpIndex < FollowUpDelaysMs.Length ? FollowUpDelaysMs[_followUpIndex++] : IdleDelayMs;
        _timer.Stop();
        _timer.Interval = TimeSpan.FromMilliseconds(delay);
        _timer.Start();
    }

    public void Dispose()
    {
        _queuedCheck?.Abort();
        _timer.Stop();
        StopListening();
    }

    private delegate void WinEventProc(
        IntPtr hook, uint eventId, IntPtr window, int objectId, int childId, uint threadId, uint time);

    [DllImport("user32.dll")]
    private static extern IntPtr GetDesktopWindow();

    [DllImport("user32.dll")]
    private static extern IntPtr SetWinEventHook(
        uint eventMin, uint eventMax, IntPtr module, WinEventProc callback, uint processId, uint threadId, uint flags);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UnhookWinEvent(IntPtr hook);
}
