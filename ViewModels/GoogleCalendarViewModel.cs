using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Giorgio.Services;

namespace Giorgio.ViewModels;

/// <summary>Stan połączenia z Kalendarzem Google, wspólny dla menedżera i edytorów.</summary>
public sealed partial class GoogleCalendarViewModel : ObservableObject
{
    private readonly GoogleSyncService _sync;

    public GoogleCalendarViewModel(GoogleSyncService sync)
    {
        _sync = sync;
        _sync.StatusChanged += (_, _) => OnPropertyChanged(string.Empty);
    }

    public bool IsSigningIn => _sync.Status == GoogleSyncStatus.SigningIn;
    public bool IsConnected => _sync.IsConnected && !IsSigningIn;
    public bool CanConnect => _sync.IsConfigured && !IsSigningIn && (!_sync.IsConnected || _sync.Status == GoogleSyncStatus.SignInRequired);
    public string ConnectLabel => _sync.IsConnected ? "Zaloguj ponownie" : "Połącz";

    public string StatusText
    {
        get
        {
            if (!_sync.IsConfigured)
                return "niedostępny w tej kompilacji";
            if (IsSigningIn)
                return "dokończ logowanie w przeglądarce…";
            if (!_sync.IsConnected)
                return _sync.SignInError ?? "niepołączony";
            return $"{_sync.AccountName} · " + (_sync.Status switch
            {
                GoogleSyncStatus.Syncing => "synchronizowanie…",
                GoogleSyncStatus.SignInRequired => _sync.SignInError ?? "wymaga ponownego zalogowania",
                GoogleSyncStatus.Offline => "brak połączenia, spróbuję ponownie",
                _ => _sync.LastSync is { } time ? $"zsynchronizowano {time:HH:mm}" : "połączony"
            });
        }
    }

    public void Disconnect() => _sync.Disconnect();

    [RelayCommand]
    private Task ConnectAsync() => _sync.ConnectAsync();

    [RelayCommand]
    private void CancelSignIn() => _sync.CancelSignIn();

    [RelayCommand]
    private void Synchronize() => _sync.SyncNow();
}
