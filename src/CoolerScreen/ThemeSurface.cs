using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace CoolerScreen;

/// <summary>A tela redonda: prévia ao vivo e, com Interactive, o editor de arrastar e soltar.</summary>
sealed class ThemeSurface : FrameworkElement
{
    const double Handle = 6, SnapDistance = 5;
    enum DragMode { None, Move, Scale, Stretch }

    readonly DispatcherTimer _animation = new();
    ThemeDoc? _doc;
    Element? _selected;
    IReadOnlyDictionary<int, int>? _values;
    int _frame;
    DragMode _drag;
    Point _origin;
    Rect _startBounds;
    double _startFont, _startWidth, _startHeight;
    readonly List<(Point, Point)> _guides = [];

    public bool Interactive { get; init; }
    public event Action? SelectionChanged;

    public ThemeSurface()
    {
        Focusable = true;
        FocusVisualStyle = null;
        _animation.Tick += (_, _) => { _frame++; InvalidateVisual(); };
        // O tema só anima enquanto aparece, para não gastar CPU na bandeja.
        IsVisibleChanged += (_, _) => UpdateAnimation();
    }

    public ThemeDoc? Doc
    {
        get => _doc;
        set
        {
            if (_doc is not null) _doc.Changed -= OnDocChanged;
            _doc = value;
            if (_doc is not null) _doc.Changed += OnDocChanged;
            _frame = 0;
            Selected = null;
            OnDocChanged();
        }
    }

    public Element? Selected
    {
        get => _selected;
        set
        {
            if (_selected == value) return;
            _selected = value;
            InvalidateVisual();
            SelectionChanged?.Invoke();
        }
    }

    public IReadOnlyDictionary<int, int>? Values { set { _values = value; if (IsVisible) InvalidateVisual(); } }

    void OnDocChanged() { UpdateAnimation(); InvalidateVisual(); }

    void UpdateAnimation()
    {
        bool animate = IsVisible && _doc is not null && ThemeRenderer.FrameCount(_doc) > 1;
        if (animate) _animation.Interval = TimeSpan.FromMilliseconds(Math.Max(30, ThemeRenderer.FrameDelay(_doc!)));
        _animation.IsEnabled = animate;
    }

    double Scale => Math.Min(ActualWidth, ActualHeight) / ThemeRenderer.Size;
    Point Offset => new((ActualWidth - ThemeRenderer.Size * Scale) / 2, (ActualHeight - ThemeRenderer.Size * Scale) / 2);

    /// <summary>Converte um ponto deste controle para pixels da tela.</summary>
    public Point ToScreen(Point p) => new((p.X - Offset.X) / Scale, (p.Y - Offset.Y) / Scale);

    protected override void OnRender(DrawingContext dc)
    {
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize)); // recebe cliques em toda a área
        if (_doc is null || Scale <= 0) return;
        var center = new Point(240, 240);
        dc.PushTransform(new MatrixTransform(Scale, 0, 0, Scale, Offset.X, Offset.Y));
        dc.PushClip(new EllipseGeometry(center, 240, 240));
        ThemeRenderer.DrawStatic(dc, _doc, _frame);
        ThemeRenderer.DrawLive(dc, _doc, _values);
        dc.Pop();
        dc.DrawEllipse(null, new Pen(Ui.Brush("Line"), 3 / Scale), center, 240, 240);

        if (Interactive)
        {
            var guide = new Pen(Ui.Brush("Good"), 1 / Scale);
            foreach (var (a, b) in _guides) dc.DrawLine(guide, a, b);
            if (_selected is { } e)
            {
                var r = ThemeRenderer.Bounds(e);
                var accent = Ui.Brush("Accent");
                dc.DrawRectangle(null, new Pen(accent, 1.5 / Scale), r);
                double h = Handle / Scale;
                dc.DrawRectangle(Brushes.White, new Pen(accent, 1.5 / Scale), new Rect(r.Right - h, r.Bottom - h, 2 * h, 2 * h));
                if (e.Kind != ElementKind.Text)
                    dc.DrawRectangle(Brushes.White, new Pen(accent, 1.5 / Scale), new Rect(StretchX(e, r) - h * .6, r.Y + r.Height / 2 - h, 1.2 * h, 2 * h));
            }
        }
        dc.Pop();
    }

    /// <summary>A alça de largura fica no fim da caixa do número, antes da unidade.</summary>
    static double StretchX(Element e, Rect r) => e.Kind == ElementKind.Value ? e.X + e.Width : r.Right;

    DragMode HitHandle(Point p)
    {
        if (_selected is not { } e) return DragMode.None;
        var r = ThemeRenderer.Bounds(e);
        double reach = (Handle + 4) / Scale;
        if (Math.Abs(p.X - r.Right) <= reach && Math.Abs(p.Y - r.Bottom) <= reach) return DragMode.Scale;
        if (e.Kind != ElementKind.Text && Math.Abs(p.X - StretchX(e, r)) <= reach && Math.Abs(p.Y - r.Y - r.Height / 2) <= reach) return DragMode.Stretch;
        return DragMode.None;
    }

    Element? HitElement(Point p) => _doc?.Elements.Reverse().FirstOrDefault(e =>
    {
        var r = ThemeRenderer.Bounds(e);
        r.Inflate(3, 3);
        if (!r.Contains(p)) return false;
        if (e.Kind is not (ElementKind.Ring or ElementKind.Gauge)) return true;
        // Anel só conta no traço, senão ele cobre tudo que está dentro.
        double dx = (p.X - e.X - e.Width / 2) / (e.Width / 2), dy = (p.Y - e.Y - e.Height / 2) / (e.Height / 2);
        double distance = Math.Sqrt(dx * dx + dy * dy);
        return distance <= 1.03 && distance >= 1 - (e.Thickness + 6) / (Math.Min(e.Width, e.Height) / 2);
    });

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs args)
    {
        if (!Interactive || _doc is null) return;
        Focus();
        if (!Press(ToScreen(args.GetPosition(this)))) return;
        CaptureMouse();
        args.Handled = true;
    }

    /// <summary>Começa a arrastar o que estiver no ponto. Falso se não houver nada.</summary>
    public bool Press(Point p)
    {
        _drag = HitHandle(p);
        if (_drag == DragMode.None)
        {
            Selected = HitElement(p);
            if (Selected is null) return false;
            _drag = DragMode.Move;
        }
        _origin = p;
        _startBounds = ThemeRenderer.Bounds(Selected!);
        (_startFont, _startWidth, _startHeight) = (Selected!.FontSize, Selected.Width, Selected.Height);
        return true;
    }

    protected override void OnMouseMove(MouseEventArgs args)
    {
        if (!Interactive) return;
        var p = ToScreen(args.GetPosition(this));
        if (_drag == DragMode.None || Selected is null)
        {
            Cursor = HitHandle(p) switch
            {
                DragMode.Scale => Cursors.SizeNWSE, DragMode.Stretch => Cursors.SizeWE,
                _ => HitElement(p) is null ? Cursors.Arrow : Cursors.SizeAll,
            };
            return;
        }
        Drag(p, !Keyboard.Modifiers.HasFlag(ModifierKeys.Alt), !Keyboard.Modifiers.HasFlag(ModifierKeys.Shift));
    }

    public void Drag(Point p, bool snap, bool keepShape)
    {
        if (Selected is not { } e) return;
        var delta = p - _origin;
        switch (_drag)
        {
            case DragMode.Move:
                MoveTo(e, _startBounds.X + delta.X, _startBounds.Y + delta.Y, snap);
                break;
            case DragMode.Stretch:
                e.Width = _startWidth + delta.X;
                break;
            case DragMode.Scale:
                double factor = Math.Max(0.05, Math.Max((_startBounds.Width + delta.X) / _startBounds.Width, (_startBounds.Height + delta.Y) / _startBounds.Height));
                if (e.HasFont)
                {
                    e.FontSize = _startFont * factor;
                    if (e.IsLiveText) e.Width = _startWidth * e.FontSize / _startFont;
                }
                else if (keepShape && e.Kind is not (ElementKind.Box or ElementKind.Bar)) (e.Width, e.Height) = (_startWidth * factor, _startHeight * factor);
                else (e.Width, e.Height) = (_startWidth + delta.X, _startHeight + delta.Y);
                break;
        }
    }

    /// <summary>Move encaixando no centro da tela e no alinhamento dos outros itens.</summary>
    void MoveTo(Element e, double x, double y, bool snap)
    {
        _guides.Clear();
        if (snap)
        {
            var size = ThemeRenderer.Bounds(e).Size;
            var others = _doc!.Elements.Where(o => o != e).Select(ThemeRenderer.Bounds).ToList();
            var xs = others.SelectMany(r => new[] { r.Left, r.X + r.Width / 2, r.Right }).Prepend(240);
            var ys = others.SelectMany(r => new[] { r.Top, r.Y + r.Height / 2, r.Bottom }).Prepend(240);
            if (Snap(x, size.Width, xs) is var (dx, lineX)) { x += dx; _guides.Add((new Point(lineX, 0), new Point(lineX, 480))); }
            if (Snap(y, size.Height, ys) is var (dy, lineY)) { y += dy; _guides.Add((new Point(0, lineY), new Point(480, lineY))); }
        }
        e.X = x;
        e.Y = y;
        InvalidateVisual();
    }

    static (double Delta, double Line)? Snap(double start, double length, IEnumerable<double> lines)
    {
        (double Delta, double Line)? best = null;
        foreach (double line in lines)
            foreach (double edge in (double[])[start + length / 2, start, start + length])
                if (Math.Abs(line - edge) <= SnapDistance && (best is null || Math.Abs(line - edge) < Math.Abs(best.Value.Delta) - 0.01))
                    best = (line - edge, line);
        return best;
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs args) => ReleaseMouseCapture();

    protected override void OnLostMouseCapture(MouseEventArgs args) => Release();

    public void Release()
    {
        _drag = DragMode.None;
        _guides.Clear();
        InvalidateVisual();
    }
}
