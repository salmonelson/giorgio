using Giorgio.Interop;

namespace Giorgio.Services;

/// <summary>Pilnuje jednej instancji w sesji użytkownika i przekazuje jej prośbę o pokazanie okna.</summary>
public sealed class SingleInstanceService : IDisposable
{
    private const string MutexName = @"Local\Giorgio.SingleInstance";
    private const string ActivationEventName = @"Local\Giorgio.Activate";

    private readonly EventWaitHandle _activationEvent;
    private readonly Mutex _mutex;
    private RegisteredWaitHandle? _registration;

    private SingleInstanceService(EventWaitHandle activationEvent, Mutex mutex)
    {
        _activationEvent = activationEvent;
        _mutex = mutex;
    }

    /// <returns>Null, gdy aplikacja już działa; została wtedy poproszona o pokazanie okna.</returns>
    public static SingleInstanceService? TryAcquire(string instanceKey)
    {
        // Zdarzenie powstaje przed mutexem: kto zastanie mutex, ma pewność, że zdarzenie już istnieje.
        // Sygnał jest zapamiętywany, więc nie przepada, jeśli pierwsza instancja dopiero się uruchamia.
        var activationEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ActivationEventName + instanceKey);
        var mutex = new Mutex(initiallyOwned: false, MutexName + instanceKey, out var createdNew);
        if (createdNew)
            return new SingleInstanceService(activationEvent, mutex);

        // Tylko proces uruchomiony przez użytkownika może oddać prawo do pierwszego planu.
        User32.AllowSetForegroundWindow(User32.AsfwAny);
        activationEvent.Set();
        mutex.Dispose();
        activationEvent.Dispose();
        return null;
    }

    /// <param name="onActivated">Wywoływane na wątku puli, nie na wątku UI.</param>
    public void ListenForActivation(Action onActivated)
    {
        _registration ??= ThreadPool.RegisterWaitForSingleObject(
            _activationEvent, (_, _) => onActivated(), null, Timeout.Infinite, executeOnlyOnce: false);
    }

    public void Dispose()
    {
        _registration?.Unregister(null);
        _mutex.Dispose();
        _activationEvent.Dispose();
    }
}
