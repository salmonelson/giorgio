using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace Giorgio.Services;

/// <summary>
/// Jeden wątek do rysowania poza ekranem. RenderTargetBitmap wymaga wątku z Dispatcherem,
/// a w puli każdy wątek dostawałby własny, nigdy niezamykany.
/// </summary>
public sealed class RenderWorker : IDisposable
{
    private readonly Dispatcher _dispatcher;

    public RenderWorker()
    {
        var started = new TaskCompletionSource<Dispatcher>();
        var thread = new Thread(() =>
        {
            started.SetResult(Dispatcher.CurrentDispatcher);
            Dispatcher.Run();
        })
        {
            Name = "Giorgio.Render",
            IsBackground = true
        };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        _dispatcher = started.Task.GetAwaiter().GetResult();
    }

    /// <summary>Wykonuje pracę w wątku rysującym. Przekazywane i zwracane obiekty WPF muszą być zamrożone.</summary>
    public Task<T> RunAsync<T>(Func<T> work) => _dispatcher.InvokeAsync(work).Task;

    /// <summary>Rysuje w pikselach na przezroczystym tle. Wywoływać tylko wewnątrz <see cref="RunAsync"/>.</summary>
    public static BitmapSource Render(int width, int height, Action<DrawingContext> draw)
    {
        var visual = new DrawingVisual();
        RenderOptions.SetBitmapScalingMode(visual, BitmapScalingMode.HighQuality);
        using (var context = visual.RenderOpen())
            draw(context);
        var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        bitmap.Freeze();
        return bitmap;
    }

    public void Dispose() => _dispatcher.BeginInvokeShutdown(DispatcherPriority.Send);
}
