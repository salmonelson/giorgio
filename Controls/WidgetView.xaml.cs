using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using Giorgio.Models;
using Giorgio.Services;
using Giorgio.ViewModels;

namespace Giorgio.Controls;

/// <summary>Rysuje widget: treść przyciętą do kształtu SVG, a wokół niej obramowanie i cień.</summary>
public partial class WidgetView : UserControl
{
    private static readonly Duration HoverDuration = TimeSpan.FromMilliseconds(150);
    private static readonly ShadowStyle NoShadow = new(0, 0, 0);
    private static readonly ShadowStyle NormalShadow = new(12, 3, 0.5);
    private static readonly ShadowStyle HoverShadow = new(20, 4, 0.75);
    private static readonly Brush FrostGloss = BrushParser.Parse("#29FFFFFF", Colors.White);
    private static readonly Brush FrostGrain = CreateGrain();
    private static readonly Brush LiquidGloss = CreateLiquidGloss();

    /// <summary>
    /// Niewidoczne wypełnienie samego kształtu: dzięki niemu przezroczyste miejsca widgeta są klikalne.
    /// Poza kształtem okno pozostaje całkowicie puste, więc kliknięcia trafiają na pulpit.
    /// </summary>
    private static readonly Brush HitTestBackdrop = BrushParser.Parse("#03000000", Colors.Black);

    private const double MovingOpacity = 0.55;
    private const double MinVisibleBlur = 0.3;
    private const double MinVisibleBlock = 1.5;
    private const double MaxElementBlurDip = 60;

    private readonly Dictionary<Guid, ElementVisual> _visuals = [];
    private readonly Dictionary<Guid, MotionCache> _motions = [];
    private readonly WidgetAnimator _animator;
    private EffectLook _look;
    private WidgetViewModel? _viewModel;
    private bool _isHovered;

    public WidgetView()
    {
        InitializeComponent();
        _animator = new WidgetAnimator(() => ApplyAnimations(isFullUpdate: false));
        // Bez tego trwająca animacja trzymałaby w pamięci widok zamkniętego okna.
        Unloaded += (_, _) => _animator.Reset();
        DataContextChanged += OnDataContextChanged;
        SizeChanged += (_, _) => UpdateVisual();
    }

    /// <summary>Prostokąt opisany na kształcie, we współrzędnych tej kontrolki.</summary>
    public Rect ShapeBounds { get; private set; }

    /// <summary>Włącza efekt najechania. Na pulpicie zmienia się sam, a podgląd w edytorze ustawia go z zewnątrz.</summary>
    public bool IsHovered
    {
        get => _isHovered;
        set
        {
            if (value == _isHovered)
                return;
            _isHovered = value;
            UpdateShadow(animate: SystemParameters.ClientAreaAnimation);
        }
    }

    /// <summary>Uruchamia animacje przypisane do kliknięcia.</summary>
    public void PlayClickAnimations() => _animator.Click();

    /// <summary>Pokazuje jedną animację w podglądzie edytora.</summary>
    public void PreviewAnimation(AnimationPreview preview) => _animator.Preview(preview.AnimationId, preview.FromStart);

    // Podgląd w edytorze nie dostaje myszy, więc animacje nie ruszają elementów w trakcie ich układania.
    protected override void OnMouseEnter(MouseEventArgs e)
    {
        base.OnMouseEnter(e);
        IsHovered = true;
        _animator.SetHovered(true);
    }

    protected override void OnMouseLeave(MouseEventArgs e)
    {
        base.OnMouseLeave(e);
        IsHovered = false;
        _animator.SetHovered(false);
    }

    private void OnDataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (_viewModel is not null)
            PropertyChangedEventManager.RemoveHandler(_viewModel, OnViewModelChanged, string.Empty);
        _viewModel = e.NewValue as WidgetViewModel;
        // Słabe powiązanie: miniatury na mapie znikają bez jawnego odpinania, a widget żyje dłużej od nich.
        if (_viewModel is not null)
            PropertyChangedEventManager.AddHandler(_viewModel, OnViewModelChanged, string.Empty);
        UpdateVisual();
    }

    private void OnViewModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(WidgetViewModel.IsBeingMoved):
                UpdateOpacity();
                break;
            // Zmienia się przy każdym ruchu myszy, a wpływa tylko na tapetę.
            case nameof(WidgetViewModel.Location):
            case nameof(WidgetViewModel.Wallpaper):
            case nameof(WidgetViewModel.DesktopIcons):
                UpdateBackdrop();
                break;
            default:
                UpdateVisual();
                break;
        }
    }

    private void UpdateOpacity()
    {
        if (_viewModel is { } viewModel)
            Frame.Opacity = viewModel.Definition.Opacity * (viewModel.IsBeingMoved ? MovingOpacity : 1);
    }

    private void UpdateVisual()
    {
        // Do czasu wczytania kształtu nie rysujemy nic, żeby nie mignął zastępczy prostokąt.
        var isReady = _viewModel is { } loaded && (loaded.Shape is not null || loaded.ErrorMessage is not null);
        Frame.Visibility = isReady ? Visibility.Visible : Visibility.Hidden;
        if (!isReady)
            return;

        var viewModel = _viewModel!;
        var definition = viewModel.Definition;
        var outset = viewModel.GetOutset(ActualWidth);
        if (ActualWidth <= 2 * outset || ActualHeight <= 2 * outset)
            return;

        Frame.Margin = new Thickness(outset);
        UpdateOpacity();
        UpdateShadow(animate: false);

        var size = new Size(ActualWidth - 2 * outset, ActualHeight - 2 * outset);
        var clip = viewModel.Shape?.CreateClip(size) ?? CreateFallbackShape(size);
        var box = clip.Bounds;
        ShapeBounds = Rect.Offset(box, outset, outset);

        Host.Clip = clip;
        Host.OpacityMask = definition.Shape.UseOpacityMask ? viewModel.Shape?.CreateOpacityMask(size) : null;

        HitArea.Data = clip;
        HitArea.Fill = viewModel.IsCutout ? null : HitTestBackdrop;
        ErrorPanel.Margin = new Thickness(
            box.Left, box.Top, Math.Max(0, size.Width - box.Right), Math.Max(0, size.Height - box.Bottom));

        _animator.Sync(viewModel.IsCutout ? [] : definition.Animations);
        UpdateOutline(clip, viewModel);
        UpdateScene(viewModel, box);
        UpdateElements(viewModel, size);
        ApplyAnimations(isFullUpdate: true);
        ErrorPanel.Visibility = viewModel.ErrorMessage is null ? Visibility.Collapsed : Visibility.Visible;
    }

    /// <summary>Rysuje obramowanie wyłącznie na zewnątrz kształtu, więc nie zasłania ono treści.</summary>
    private void UpdateOutline(Geometry shape, WidgetViewModel viewModel)
    {
        var thickness = WidgetMetrics.GetBorderDip(viewModel.Definition);
        if (thickness <= 0)
        {
            Outline.Data = null;
            Outline.Clip = null;
            return;
        }

        // Linia biegnie środkiem krawędzi, stąd podwójna grubość; wewnętrzną połowę wycinamy.
        Outline.Data = shape;
        Outline.Stroke = viewModel.BorderBrush;
        Outline.StrokeThickness = thickness * 2;
        // Ostry narożnik gwiazdy wystawałby daleko poza okno; w prostokącie mieści się zawsze.
        Outline.StrokeLineJoin = viewModel.Definition.Shape.Kind == ShapeKind.Rectangle ? PenLineJoin.Miter : PenLineJoin.Round;

        // Minimalna zakładka pod treścią zapobiega prześwitującej szczelinie na wygładzonej krawędzi.
        var bounds = shape.Bounds;
        const double overlap = 1.5;
        var inner = shape.Clone();
        inner.Transform = new MatrixTransform(SvgShape.GetMatrix(shape) * new ScaleTransform(
            Math.Max(0, 1 - overlap / bounds.Width), Math.Max(0, 1 - overlap / bounds.Height),
            bounds.X + bounds.Width / 2, bounds.Y + bounds.Height / 2).Value);
        var area = Rect.Inflate(bounds, thickness + 1, thickness + 1);
        Outline.Clip = new CombinedGeometry(GeometryCombineMode.Exclude, new RectangleGeometry(area), inner);
    }

    private void UpdateShadow(bool animate)
    {
        var definition = _viewModel?.Definition;
        var target = definition is null ? NoShadow
            : IsHovered && definition.HoverEffect == HoverEffect.Shadow ? HoverShadow
            : definition.Shape.HasShadow ? NormalShadow
            : NoShadow;

        if (!animate)
        {
            // Efekt kosztuje przy każdym odrysowaniu, więc nieużywany całkiem wyłączamy.
            Frame.Effect = target == NoShadow ? null : target.CreateEffect();
            return;
        }

        if (Frame.Effect is not DropShadowEffect effect)
        {
            if (target == NoShadow)
                return;
            effect = NoShadow.CreateEffect();
            Frame.Effect = effect;
        }

        var fade = new DoubleAnimation(target.Opacity, HoverDuration);
        if (target == NoShadow)
        {
            fade.Completed += (_, _) =>
            {
                if (!IsHovered && ReferenceEquals(Frame.Effect, effect))
                    Frame.Effect = null;
            };
        }

        effect.BeginAnimation(DropShadowEffect.BlurRadiusProperty, new DoubleAnimation(target.BlurRadius, HoverDuration));
        effect.BeginAnimation(DropShadowEffect.ShadowDepthProperty, new DoubleAnimation(target.Depth, HoverDuration));
        effect.BeginAnimation(DropShadowEffect.OpacityProperty, fade);
    }

    /// <summary>Ustawia tło i warstwy efektu. Prostokąt <paramref name="box"/> jest opisany na kształcie.</summary>
    private void UpdateScene(WidgetViewModel viewModel, Rect box)
    {
        foreach (var element in (FrameworkElement[])[ShaderHost, Frost, Gloss, Grain])
        {
            Canvas.SetLeft(element, box.X);
            Canvas.SetTop(element, box.Y);
            element.Width = box.Width;
            element.Height = box.Height;
        }

        // Tło sięga dokładnie do brzegu. Gdyby wystawało, rozmycie wciągałoby jego kolor na krawędzie obrazka.
        foreach (var element in (FrameworkElement[])[EffectBox, Backdrop, IconsBackdrop, BackgroundFill])
        {
            element.Width = box.Width;
            element.Height = box.Height;
        }

        Canvas.SetLeft(ElementLayer, -box.X);
        Canvas.SetTop(ElementLayer, -box.Y);

        BackgroundFill.Fill = viewModel.Background;
    }

    /// <summary>Nakłada na scenę bieżącą postać efektu, także pośrednią, w trakcie animacji.</summary>
    private void ApplyLook(WidgetViewModel viewModel)
    {
        // Podgląd i miniatura mogą być mniejsze niż widget; efekt ma wtedy wyglądać tak samo.
        var scale = GetScale(viewModel);
        var size = new Size(EffectBox.Width, EffectBox.Height);
        var blur = _look.Blur * scale;
        var block = _look.Block * scale;

        // Dalszych części powiększonego obrazka rozmycie i tak nie uwzględni, a kosztowałyby czas.
        var margin = Math.Ceiling(blur);
        Scene.Clip = blur > 0 ? new RectangleGeometry(Rect.Inflate(new Rect(size), margin, margin)) : null;
        SetBlur(BlurHost, blur);

        if (block < MinVisibleBlock)
        {
            if (ShaderHost.Effect is PixelateEffect)
                ShaderHost.Effect = null;
        }
        else
        {
            if (ShaderHost.Effect is not PixelateEffect pixelate)
                ShaderHost.Effect = pixelate = new PixelateEffect();
            SetBlocks(pixelate, size, block);
        }

        UpdateBackdrop();
        SetOverlay(Frost, FrostGloss, _look.Frost);
        SetOverlay(Grain, FrostGrain, _look.Frost);
        SetOverlay(Gloss, LiquidGloss, _look.Gloss);
    }

    private static void SetOverlay(System.Windows.Shapes.Rectangle overlay, Brush brush, double opacity)
    {
        overlay.Fill = opacity > 0 ? brush : null;
        overlay.Opacity = Math.Clamp(opacity, 0, 1);
    }

    private static void SetBlur(UIElement element, double radius)
    {
        if (radius < MinVisibleBlur)
            element.Effect = null;
        else if (element.Effect is BlurEffect blur)
            blur.Radius = Math.Min(100, radius);
        else
            element.Effect = new BlurEffect { Radius = Math.Min(100, radius) };
    }

    /// <summary>Wyrównuje brzegi rozmytej sceny, jeśli jest ona nieprzezroczysta.</summary>
    private void UpdateEdges()
    {
        // Bez koloru i tapety pod spodem przezroczyste miejsca są zamierzone i trzeba je zachować.
        var isOpaque = Backdrop.Fill is not null || BackgroundFill.Fill is SolidColorBrush { Color.A: 255 };
        if (ShaderHost.Effect is PixelateEffect pixelate)
            pixelate.Opaque = isOpaque ? 1 : 0;
        else if (BlurHost.Effect is null || !isOpaque)
            ShaderHost.Effect = null;
        else
            ShaderHost.Effect ??= new UnfadeEffect();
    }

    /// <summary>Podkłada pod scenę fragment tapety i ikony, które widget zasłania na pulpicie.</summary>
    private void UpdateBackdrop()
    {
        // Bez efektu przez przezroczyste tło widać prawdziwy pulpit.
        if (_viewModel is not { Wallpaper: { } wallpaper, Location: { } location } viewModel || ShapeBounds.IsEmpty || _look.IsNone)
        {
            Backdrop.Fill = IconsBackdrop.Fill = null;
            UpdateEdges();
            return;
        }

        var pixelsPerUnit = location.PixelsPerDip / GetScale(viewModel);
        var outset = viewModel.GetOutset(ActualWidth);
        var region = new Rect(
            location.Left - wallpaper.BoundsPx.Left + (ShapeBounds.X - outset) * pixelsPerUnit,
            location.Top - wallpaper.BoundsPx.Top + (ShapeBounds.Y - outset) * pixelsPerUnit,
            Backdrop.Width * pixelsPerUnit, Backdrop.Height * pixelsPerUnit);
        SetPicture(Backdrop, wallpaper.Image, region);
        SetPicture(IconsBackdrop, viewModel.DesktopIcons?.Image, region);
        UpdateEdges();
    }

    /// <param name="region">Widoczny fragment obrazu, w pikselach.</param>
    private static void SetPicture(System.Windows.Shapes.Rectangle target, BitmapSource? image, Rect region)
    {
        if (image is null)
            target.Fill = null;
        else if (target.Fill is ImageBrush brush && ReferenceEquals(brush.ImageSource, image))
            brush.Viewbox = region;
        else
            target.Fill = new ImageBrush(image) { Viewbox = region, ViewboxUnits = BrushMappingMode.Absolute, Stretch = Stretch.Fill };
    }

    private void UpdateElements(WidgetViewModel viewModel, Size size)
    {
        foreach (var id in _visuals.Keys.Except(viewModel.Elements.Select(element => element.Config.Id)).ToList())
        {
            MoveToLayer(_visuals[id].Element, null);
            _visuals.Remove(id);
        }

        var isOnlyBackgroundAffected = viewModel is { CanShowEffect: true, Definition.EffectScope: EffectScope.Background };
        for (var i = 0; i < viewModel.Elements.Count; i++)
        {
            var model = viewModel.Elements[i];
            var config = model.Config;
            if (!_visuals.TryGetValue(config.Id, out var visual) || visual.Kind != config.Kind)
            {
                if (visual is not null)
                    MoveToLayer(visual.Element, null);
                visual = new ElementVisual(config.Kind, CreateElement(config.Kind));
                _visuals[config.Id] = visual;
            }

            var element = visual.Element;
            MoveToLayer(element, config.Text is { CanOverflow: true } ? OuterLayer
                : isOnlyBackgroundAffected && !viewModel.Definition.IsInBackground(config) ? SharpLayer : ElementLayer);
            var frame = viewModel.GetFrame(config);
            var rect = ElementLayout.ToRect(frame, size);
            element.Width = rect.Width;
            element.Height = rect.Height;
            visual.Matrix = ElementLayout.GetMatrix(frame, size);
            Panel.SetZIndex(element, i);
            UpdateElement(element, model, viewModel);
        }
    }

    /// <summary>Przelicza to, co zależy od postępu animacji.</summary>
    /// <param name="isFullUpdate">
    /// Zmieniły się też ustawienia widgeta; w przeciwnym razie wystarczy odświeżyć to, co ma animację.
    /// </param>
    private void ApplyAnimations(bool isFullUpdate)
    {
        if (_viewModel is not { } viewModel)
            return;
        var animations = viewModel.IsCutout ? [] : viewModel.Definition.Animations;
        if (isFullUpdate || animations.Exists(animation => animation.Kind == AnimationKind.WidgetEffect))
        {
            _look = EffectLook.Create(viewModel.Effect, viewModel.Definition.EffectStrength);
            foreach (var animation in animations.Where(animation => animation.Kind == AnimationKind.WidgetEffect))
                _look = _look.MixWith(EffectLook.Create(animation.Effect, animation.EffectStrength), _animator.GetProgress(animation));
            ApplyLook(viewModel);
        }

        foreach (var model in viewModel.Elements)
        {
            var config = model.Config;
            if (!_visuals.TryGetValue(config.Id, out var visual))
                continue;
            var own = animations.FindAll(animation =>
                animation.Kind != AnimationKind.WidgetEffect && animation.ElementId == config.Id);
            if (isFullUpdate || own.Count > 0)
                ApplyAnimations(visual, config, own, viewModel);
        }
    }

    private void ApplyAnimations(
        ElementVisual visual, WidgetElement config, List<AnimationConfig> animations, WidgetViewModel viewModel)
    {
        var scaleToView = GetScale(viewModel);
        var opacity = config.Opacity;
        double blur = 0, scale = 1, rotation = 0;
        var offset = default(Vector);
        foreach (var animation in animations)
        {
            var progress = _animator.GetProgress(animation);
            if (progress == 0)
                continue;
            switch (animation)
            {
                case { Kind: AnimationKind.Motion }:
                    offset += GetMotion(animation, viewModel.Definition)?.GetOffset(progress) * scaleToView ?? default;
                    break;
                case { Change: ElementChange.Opacity }:
                    opacity += (animation.TargetOpacity - opacity) * progress;
                    break;
                case { Change: ElementChange.Blur }:
                    blur += animation.BlurStrength * MaxElementBlurDip * scaleToView * progress;
                    break;
                case { Change: ElementChange.Scale }:
                    scale *= Math.Max(0, 1 + (animation.TargetScale - 1) * progress);
                    break;
                case { Change: ElementChange.Rotation }:
                    rotation += animation.RotationDegrees * progress;
                    break;
            }
        }

        var element = visual.Element;
        var matrix = Matrix.Identity;
        matrix.ScaleAt(scale, scale, element.Width / 2, element.Height / 2);
        matrix.RotateAt(rotation, element.Width / 2, element.Height / 2);
        matrix *= visual.Matrix;
        matrix.Translate(offset.X, offset.Y);
        element.RenderTransform = new MatrixTransform(matrix);
        element.Opacity = Math.Clamp(opacity, 0, 1);
        SetBlur(element, blur);
    }

    private MotionPath? GetMotion(AnimationConfig animation, WidgetDefinition definition)
    {
        var size = new Size(definition.WidthDip, definition.HeightDip);
        if (!_motions.TryGetValue(animation.Id, out var cache) || cache.PathData != animation.PathData || cache.Size != size)
            _motions[animation.Id] = cache = new MotionCache(animation.PathData, size, MotionPath.Create(animation.PathData, size));
        return cache.Path;
    }

    /// <param name="layer">Null usuwa element z widoku.</param>
    private static void MoveToLayer(FrameworkElement element, Canvas? layer)
    {
        if (ReferenceEquals(element.Parent, layer))
            return;
        (element.Parent as Canvas)?.Children.Remove(element);
        layer?.Children.Add(element);
    }

    private static FrameworkElement CreateElement(ElementKind kind) => kind switch
    {
        ElementKind.Content => new ContentControl { Focusable = false },
        ElementKind.Slideshow => new SlideshowView(),
        ElementKind.Text => new TextView(),
        _ => new System.Windows.Shapes.Rectangle { IsHitTestVisible = false }
    };

    private static void UpdateElement(FrameworkElement element, ElementViewModel model, WidgetViewModel viewModel)
    {
        switch (element)
        {
            case ContentControl content:
                content.Content = viewModel.Content;
                break;
            case TextView text:
                text.Update(model.Config.Text ?? new TextConfig());
                break;
            case SlideshowView slideshow:
                slideshow.DataContext = model.Slideshow;
                break;
            case System.Windows.Shapes.Rectangle picture:
                var image = viewModel.GetImage(model);
                var (scaleX, scaleY) = (model.Config.FlipHorizontal ? -1 : 1, model.Config.FlipVertical ? -1 : 1);
                if (picture.Fill is not ImageBrush brush || !ReferenceEquals(brush.ImageSource, image))
                {
                    picture.Fill = image is null ? null : new ImageBrush(image)
                    {
                        Stretch = Stretch.UniformToFill,
                        RelativeTransform = new ScaleTransform(scaleX, scaleY, 0.5, 0.5)
                    };
                    RenderOptions.SetBitmapScalingMode(picture, BitmapScalingMode.HighQuality);
                }
                else if (brush.RelativeTransform is ScaleTransform flip)
                {
                    (flip.ScaleX, flip.ScaleY) = (scaleX, scaleY);
                }

                break;
        }
    }

    /// <summary>Rozmiar treści w tej kontrolce względem rozmiaru z definicji.</summary>
    private double GetScale(WidgetViewModel viewModel) =>
        (ActualWidth - 2 * viewModel.GetOutset(ActualWidth)) / viewModel.Definition.WidthDip;

    private static void SetBlocks(PixelateEffect effect, Size size, double block)
    {
        var blocks = new Point(size.Width / block, size.Height / block);
        // Niepełne bloki rozkładają się równo po obu stronach.
        static double GetPhase(double count) => (Math.Ceiling(count) - count) / 2;
        (effect.Blocks, effect.Phase) = (blocks, new Point(GetPhase(blocks.X), GetPhase(blocks.Y)));
    }

    /// <summary>Delikatne odbicie światła na całej powierzchni szkła, bez wyróżniania krawędzi.</summary>
    private static Brush CreateLiquidGloss()
    {
        static GradientStop Stop(byte alpha, double offset) => new(Color.FromArgb(alpha, 255, 255, 255), offset);
        var brush = new LinearGradientBrush(
            [Stop(0x48, 0), Stop(0x18, 0.3), Stop(0x00, 0.55), Stop(0x08, 0.8), Stop(0x20, 1)], new Point(0, 0), new Point(1, 1));
        brush.Freeze();
        return brush;
    }

    /// <summary>Drobne ziarno matowego szkła. Stały wzór zamiast losowego nie migocze przy ponownym rysowaniu.</summary>
    private static Brush CreateGrain()
    {
        const int size = 128;
        const int maxAlpha = 14;
        var pixels = new byte[size * size * 4];
        var random = new Random(1);
        for (var i = 0; i < pixels.Length; i += 4)
        {
            var alpha = (byte)random.Next(maxAlpha);
            pixels[i + 3] = alpha;
            if (random.Next(2) == 0)
                pixels[i] = pixels[i + 1] = pixels[i + 2] = alpha;
        }

        var brush = new ImageBrush(BitmapSource.Create(size, size, 96, 96, PixelFormats.Pbgra32, null, pixels, size * 4))
        {
            TileMode = TileMode.Tile, Viewport = new Rect(0, 0, size, size), ViewportUnits = BrushMappingMode.Absolute
        };
        brush.Freeze();
        return brush;
    }

    private static Geometry CreateFallbackShape(Size size)
    {
        var shape = new RectangleGeometry(new Rect(size), 12, 12);
        shape.Freeze();
        return shape;
    }

    private sealed record ElementVisual(ElementKind Kind, FrameworkElement Element)
    {
        /// <summary>Położenie bez animacji.</summary>
        public Matrix Matrix { get; set; }
    }

    private sealed record MotionCache(string PathData, Size Size, MotionPath? Path);

    private sealed record ShadowStyle(double BlurRadius, double Depth, double Opacity)
    {
        public DropShadowEffect CreateEffect() =>
            new() { BlurRadius = BlurRadius, ShadowDepth = Depth, Opacity = Opacity };
    }
}
