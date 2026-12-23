namespace Giorgio.Services;

/// <summary>Usługi potrzebne do pokazania widgeta, wspólne dla pulpitu i podglądu w edytorze.</summary>
public sealed record WidgetServices(
    SvgShapeService Shapes,
    ImageLoaderService Images,
    AssetStorageService Assets,
    RenderWorker RenderWorker,
    WallpaperService Wallpapers,
    DesktopIconsService DesktopIcons,
    MediaControlService Media,
    ClickActionService ClickActions,
    CalendarStore Calendar,
    Logger Logger);
