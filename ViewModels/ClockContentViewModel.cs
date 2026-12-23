using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using Giorgio.Models;
using Giorgio.Services;

namespace Giorgio.ViewModels;

/// <summary>Bieżąca godzina i wygląd zegara.</summary>
public sealed class ClockContentViewModel : ObservableObject, IDisposable
{
    private readonly DispatcherTimer _timer = new();
    private string? _state;

    public ClockContentViewModel(ClockConfig config)
    {
        Face = ClockFace.Create(config);
        _timer.Tick += (_, _) => Update();
        Update();
        _timer.Start();
    }

    public ClockFace Face { get; }

    /// <summary>Pokazywana chwila. Zmienia się tylko wtedy, gdy zmienia się wygląd zegara.</summary>
    public DateTime Time { get; private set; }

    public void Dispose() => _timer.Stop();

    private void Update()
    {
        var now = DateTime.Now;
        // Budzimy się tuż po zmianie sekundy, więc zegar nie spóźnia się ani nie gubi sekund.
        _timer.Interval = TimeSpan.FromMilliseconds(1010 - now.Millisecond);

        var state = Face.GetState(now);
        if (state == _state)
            return;
        _state = state;
        Time = now;
        OnPropertyChanged(nameof(Time));
    }
}
