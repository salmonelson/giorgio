namespace Giorgio.Models;

public enum WidgetType
{
    /// <summary>Same elementy: obrazki i pokazy slajdów.</summary>
    ImageShortcut,
    ClockImage,
    NoteList,
    Calendar,
    MediaPlayer,

    /// <summary>Samodzielny obrazek o dowolnym obrysie, bez kształtu, elementów i efektów.</summary>
    Cutout
}

public enum DisconnectedMonitorBehavior
{
    Hide,
    MoveToPrimary
}

public enum DisplayTopology
{
    Unknown,
    Internal,
    Clone,
    Extend,
    External
}

public enum ShapeKind
{
    Rectangle,
    Ellipse,
    Polygon,
    Star,
    CustomPath,
    UploadedSvg
}

public enum ElementKind
{
    Image,

    /// <summary>Obrazki z folderu pokazywane po kolei.</summary>
    Slideshow,

    /// <summary>Okładka odtwarzanego utworu.</summary>
    Cover,
    Text,

    /// <summary>Główna treść widgeta: zegar, lista, kalendarz albo odtwarzacz.</summary>
    Content
}

public enum MediaPartKind
{
    Cover,
    Title,
    Artist,
    Progress,
    Previous,
    SeekBack,
    PlayPause,
    SeekForward,
    Next,
    Volume
}

public enum TextPlacement
{
    Left,
    Center,
    Right
}

public enum ClickActionKind
{
    None,
    OpenFolder,
    OpenFile,
    OpenUri,
    OpenSpotify
}

public enum HoverEffect
{
    None,
    Shadow
}

public enum ClickTrigger
{
    SingleClick,
    DoubleClick
}

public enum PaletteKind
{
    Standard,
    Wallpaper,
    Widgets
}

public enum ImageEffect
{
    None,
    Blur,
    Pixelate,
    FrostedGlass,
    LiquidGlass
}

public enum EffectScope
{
    Widget,

    /// <summary>Kolor tła albo tapeta oraz elementy należące do tła; reszta pozostaje ostra.</summary>
    Background
}

public enum AnimationTrigger
{
    /// <summary>Trwa, dopóki mysz jest nad widgetem.</summary>
    Hover,
    Click
}

public enum AnimationKind
{
    /// <summary>Pojawienie się lub zanik efektu całego widgeta.</summary>
    WidgetEffect,

    /// <summary>Ruch elementu po ścieżce.</summary>
    Motion,

    /// <summary>Zmiana wyglądu elementu.</summary>
    ElementChange
}

public enum ElementChange
{
    Opacity,
    Blur,
    Scale,
    Rotation
}

public enum SlideTransition
{
    None,
    Fade,
    Push,
    Cover,
    Wipe,
    Zoom,

    /// <summary>Za każdym razem inne przejście.</summary>
    Random
}

public enum ClockStyle
{
    Digital,
    Analog
}

public enum DialMarks
{
    None,
    Ticks,
    Numbers,
    RomanNumbers
}

/// <summary>Część treści widgeta z własnym kolorem.</summary>
public enum ContentColor
{
    Header,
    DayNames,
    Weekend,
    TodayMark,
    TodayNumber,
    Events,
    Bullets,
    CounterMark,
    CounterNumber,
    Title,
    Artist,
    Progress,
    ProgressTrack,
    Buttons,
    DialMarks
}

public enum EventRepeat
{
    None,
    Daily,
    Weekly,
    Monthly,
    Yearly
}
