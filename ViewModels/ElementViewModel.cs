using System.Windows.Media.Imaging;
using Giorgio.Models;

namespace Giorgio.ViewModels;

/// <summary>Element widgeta razem z wczytanymi zasobami.</summary>
/// <param name="Image">Wczytany obrazek; null dla innych elementów i przy braku pliku.</param>
public sealed record ElementViewModel(WidgetElement Config, BitmapImage? Image, SlideshowContentViewModel? Slideshow);
