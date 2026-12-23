using System.Windows;
using System.Windows.Controls;
using Giorgio.ViewModels;

namespace Giorgio.Controls;

/// <summary>Łączenie z Kalendarzem Google i stan synchronizacji.</summary>
public partial class GoogleCalendarBar : UserControl
{
    public GoogleCalendarBar() => InitializeComponent();

    private void OnDisconnectClick(object sender, RoutedEventArgs e)
    {
        if (DataContext is GoogleCalendarViewModel calendar
            && MessageBox.Show(Window.GetWindow(this)!, "Rozłączyć Kalendarz Google?\n\nWydarzenia zostaną na koncie Google, ale znikną z Giorgia.",
                "Giorgio", MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes)
        {
            calendar.Disconnect();
        }
    }
}
