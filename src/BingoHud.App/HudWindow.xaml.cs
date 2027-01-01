using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using BingoHud.Core.Display;
using BingoHud.Core.Settings;
using BingoHud.Core.Time;
using BingoHud.Core.Usage;

namespace BingoHud.App;

/// <summary>
/// The always-on-top readout. Frameless and draggable (AC-19); hands each drop to
/// <see cref="HudMemory"/>, which writes it down so the position survives a restart (AC-22);
/// click-through until the cursor rests on it (AC-21). Shows the lines Core decides, re-read
/// once a second (AC-1 through AC-3). A click that does not move it opens the detail panel
/// (AC-23).
/// </summary>
/// <remarks>
/// Placed from the saved spot at startup and again whenever the monitors change, so a HUD moved
/// off a monitor that was not connected yet goes back once it is (late-monitor-placement). Where
/// it goes is decided in Core; this window lists the monitors and moves.
/// </remarks>
public partial class HudWindow : Window
{
    // A monitor connecting sends several change messages, and the work areas can lag the first.
    // Placing once, this long after the last, places on a settled layout.
    private static readonly TimeSpan MonitorSettle = TimeSpan.FromSeconds(1);

    private static readonly Brush SolidEdge = new SolidColorBrush(Color.FromArgb(0xB0, 0xFF, 0xFF, 0xFF));
    private static readonly Brush Dim = new SolidColorBrush(Color.FromArgb(0x99, 0xFF, 0xFF, 0xFF));

    // Severity colours (AC-4, AC-6). Core decides the severity; this is only how it looks.
    // Critical and rate-limited are also bold, so the step past warning is not colour alone.
    private static readonly Brush WarningBrush = new SolidColorBrush(Color.FromRgb(0xFF, 0xB0, 0x20));
    private static readonly Brush CriticalBrush = new SolidColorBrush(Color.FromRgb(0xFF, 0x5A, 0x4F));
    private static readonly Brush RateLimitedBrush = new SolidColorBrush(Color.FromRgb(0xE0, 0x5A, 0xE8));

    private static Brush? SeverityBrush(Severity severity) => severity switch
    {
        Severity.Normal => null,
        Severity.Warning => WarningBrush,
        Severity.Critical => CriticalBrush,
        Severity.RateLimited => RateLimitedBrush,
        _ => throw new ArgumentOutOfRangeException(nameof(severity), severity, null),
    };

    // The bar (display options AC-8, AC-10). Segment size is fixed, so the bar is the same length
    // whatever the figure; the track shows where the empty part is.
    private const double SegmentWidth = 8;
    private const double SegmentHeight = 11;
    private const double SegmentGap = 2;
    private static readonly Brush Track = new SolidColorBrush(Color.FromArgb(0x40, 0xFF, 0xFF, 0xFF));

    // A live normal bar (display options AC-10), in each product's own colour: Claude's orange,
    // Codex's blue (codex-quota, Decided). Colour means live, so a frozen bar falls back to the
    // labels' dimmed white instead (AC-11). The severity colours are shared, because they say how
    // much trouble a window is in, which must read the same whichever product it belongs to.
    private static readonly Brush ClaudeOrange = new SolidColorBrush(Color.FromRgb(0xD9, 0x77, 0x57));
    private static readonly Brush CodexBlue = new SolidColorBrush(Color.FromRgb(0x4A, 0x90, 0xE2));

    private static Brush LiveBar(Core.Product product) => product switch
    {
        Core.Product.Claude => ClaudeOrange,
        Core.Product.Codex => CodexBlue,
        _ => throw new ArgumentOutOfRangeException(nameof(product), product, null),
    };

    private static FontWeight SeverityWeight(Severity severity) =>
        severity is Severity.Critical or Severity.RateLimited ? FontWeights.SemiBold : FontWeights.Normal;

    private readonly HudMemory _memory;
    private readonly IClock _clock;
    private readonly Func<Hud> _readout;
    private readonly Action _openPanel;
    private readonly DwellPolicy _dwell = new();
    private readonly DispatcherTimer _cursorWatch = new() { Interval = TimeSpan.FromMilliseconds(50) };
    private readonly DispatcherTimer _readoutWatch = new() { Interval = TimeSpan.FromSeconds(1) };
    private readonly DispatcherTimer _monitorWatch = new() { Interval = MonitorSettle };
    private Hud? _shown;
    private IntPtr _hwnd;
    private bool _solid;

    public HudWindow(
        HudMemory memory,
        IClock clock,
        Func<Hud> readout,
        Action openPanel)
    {
        InitializeComponent();
        _memory = memory;
        _clock = clock;
        _readout = readout;
        _openPanel = openPanel;

        // Click-through from the first frame. A click-through window is told nothing about the
        // mouse, so a timer asks the system where the cursor is and DwellPolicy decides.
        SourceInitialized += (_, _) =>
        {
            _hwnd = new WindowInteropHelper(this).Handle;
            NativeMethods.SetClickThrough(_hwnd, on: true);
            _cursorWatch.Start();
            // Here, not in Loaded: Loaded can come first, before _hwnd is stored. A change this
            // early is still placed after Loaded, since the settle timer waits a second and runs
            // at a lower priority.
            HwndSource.FromHwnd(_hwnd).AddHook(WatchMonitors);
        };
        _cursorWatch.Tick += (_, _) => WatchCursor();
        Closed += (_, _) => _cursorWatch.Stop();

        // Rendered once before placement, so Restore measures a real first frame rather than an
        // empty grid; then once a second, which is what moves the countdown and shows a new
        // reading within a second of the loop taking it.
        Render();
        _readoutWatch.Tick += (_, _) => Render();
        Closed += (_, _) => _readoutWatch.Stop();

        // Placed before the first frame when there is something to place it at. Whether it
        // still fits on the current screens needs the rendered size, so that check waits for
        // Loaded and moves the window only if it has to.
        if (memory.Saved is { } p)
        {
            Left = p.Left;
            Top = p.Top;
        }

        Loaded += (_, _) =>
        {
            Restore();
            _readoutWatch.Start();
            // Only after placement: a resize before Loaded is layout settling, not text changing.
            SizeChanged += (_, _) => StayOnScreen();
        };
        _monitorWatch.Tick += (_, _) =>
        {
            _monitorWatch.Stop();
            Restore();
        };
        Closed += (_, _) => _monitorWatch.Stop();
        MouseLeftButtonDown += (_, _) => Press();
    }

    /// <summary>
    /// Whether the HUD is somewhere other than where the user left it because that spot is on no
    /// connected monitor (late-monitor-placement AC-6). Set by each placement, cleared by a drop.
    /// </summary>
    public bool AwayFromSaved { get; private set; }

    /// <summary>
    /// Restarts the settle timer on every monitor change, so the HUD is placed once, a second
    /// after the last of a burst. Lets every message through.
    /// </summary>
    private IntPtr WatchMonitors(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (NativeMethods.IsMonitorChange(message, wParam))
        {
            _monitorWatch.Stop();
            _monitorWatch.Start();
        }

        return IntPtr.Zero;
    }

    /// <summary>
    /// Puts Core's lines on screen, touching the tree only when they differ from what is shown.
    /// A rebuild every second would otherwise cost a layout pass for nothing.
    /// </summary>
    private void Render()
    {
        var hud = _readout();

        // Asked of Core rather than compared here: a record compares its list members by
        // reference, so the obvious equality check would report every reading as changed and
        // rebuild the tree every second. Core owns the comparison because Core is what has tests.
        if (_shown is not null && _shown.SameAs(hud))
        {
            return;
        }

        Lines.Children.Clear();
        Lines.RowDefinitions.Clear();

        // All sections in one grid, so the figures line up from one product to the next. A small
        // gap above each section after the first keeps the products apart without a divider.
        for (var i = 0; i < hud.Sections.Count; i++)
        {
            DrawSection(hud.Sections[i], gapAbove: i > 0);
        }

        // Recorded only once drawn. Recorded first, a draw that failed partway would leave the
        // next tick believing it was already on screen, and it would never be drawn again.
        _shown = hud;
    }

    private const double SectionGap = 6;

    // The grid's columns: the accent, then the line itself.
    private const int AccentColumn = 0;
    private const int LabelColumn = 1;
    private const int BarColumn = 2;
    private const int PercentColumn = 3;
    private const int ResetColumn = 4;

    /// <summary>One product's rows: its lines and mark, or its label and the phrase in their place.</summary>
    private void DrawSection(HudSection section, bool gapAbove)
    {
        var top = gapAbove ? SectionGap : 0;

        if (section.Content is HudContent.Empty empty)
        {
            // Core's words for whichever state left this product with nothing to draw (AC-7,
            // AC-9, AC-10). Labelled with the product like every other line (codex-quota AC-7a),
            // so a phrase can never be read as the other product's.
            var row = NewRow();
            Place(new TextBlock { Text = WindowName.Product(section.Product), Foreground = Dim, Margin = new Thickness(0, top, 0, 0) }, row, LabelColumn);
            var phrase = new TextBlock { Text = empty.Phrase, Foreground = Dim, Margin = new Thickness(10, top, 0, 0) };
            Place(phrase, row, BarColumn);
            Grid.SetColumnSpan(phrase, 3);
            return;
        }

        var reading = (HudContent.Reading)section.Content;
        var firstRow = Lines.RowDefinitions.Count;

        for (var i = 0; i < reading.Lines.Count; i++)
        {
            var line = reading.Lines[i];
            var row = NewRow();
            var lineTop = i == 0 ? top : 0;

            Place(new TextBlock { Text = line.Window, Foreground = Dim, Margin = new Thickness(0, lineTop, 0, 0) }, row, LabelColumn);

            if (line.Bar is { } segments)
            {
                var normal = reading.Frozen ? Dim : LiveBar(section.Product);
                var bar = DrawBar(segments, SeverityBrush(line.Severity) ?? normal);
                bar.Margin = new Thickness(10, lineTop, 0, 0);
                Place(bar, row, BarColumn);
            }

            // No figure for a window whose reset has passed (codex-quota AC-3): its reset column
            // carries Core's words for that instead.
            if (line.Percent is { } figure)
            {
                var percent = new TextBlock
                {
                    Text = figure,
                    FontWeight = SeverityWeight(line.Severity),
                    Margin = new Thickness(10, lineTop, 0, 0),
                };

                // Left to the style's white when normal, rather than set to white here, so there
                // is one place that decides what an unremarkable figure looks like.
                if (SeverityBrush(line.Severity) is { } brush)
                {
                    percent.Foreground = brush;
                }

                Place(percent, row, PercentColumn);
            }

            if (line.Reset is { } reset)
            {
                Place(new TextBlock { Text = reset, Foreground = Dim, Margin = new Thickness(10, lineTop, 0, 0) }, row, ResetColumn);
            }
        }

        // The accent spans the lines only, not the mark below them, so it sits beside the
        // figures it is about.
        DrawAccent(reading.Overall, firstRow, reading.Lines.Count, top);

        if (reading.Mark is { } mark)
        {
            // One row under the product's numbers, spanning them, because the mark qualifies all
            // of them at once. Not dimmed like the reset times beside it: this is the line that
            // says the figures above cannot be taken as current, which makes it the last thing to
            // fade out.
            var row = NewRow();
            var text = new TextBlock { Text = mark, Margin = new Thickness(0, 2, 0, 0) };
            Place(text, row, LabelColumn);
            Grid.SetColumnSpan(text, 4);
        }
    }

    /// <summary>
    /// A product's accent (AC-5): its worst line, beside that product's lines and no others.
    /// Absent while all of them are normal, so the accent appearing is itself the signal.
    /// </summary>
    private void DrawAccent(Severity worst, int firstRow, int rows, double top)
    {
        if (SeverityBrush(worst) is not { } brush || rows == 0)
        {
            return;
        }

        var accent = new Border
        {
            Width = 3,
            CornerRadius = new CornerRadius(1.5),
            Background = brush,
            // Pulled into the HUD's left padding, as the single accent was, so the lines do not
            // move far when one appears.
            Margin = new Thickness(-6, top, 8, 0),
        };

        Place(accent, firstRow, AccentColumn);
        Grid.SetRowSpan(accent, rows);
    }

    private int NewRow()
    {
        Lines.RowDefinitions.Add(new RowDefinition());
        return Lines.RowDefinitions.Count - 1;
    }

    /// <summary>
    /// Ten segments on a track, each filled from the left to the fraction Core gave it. Core did
    /// the arithmetic; this only sizes boxes. The fill colour is chosen by the caller.
    /// </summary>
    private static StackPanel DrawBar(IReadOnlyList<double> segments, Brush fill)
    {
        var bar = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Margin = new Thickness(10, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center,
        };

        foreach (var fraction in segments)
        {
            bar.Children.Add(new Border
            {
                Width = SegmentWidth,
                Height = SegmentHeight,
                // No gap after the last segment, so the space either side of the bar matches.
                Margin = new Thickness(0, 0, bar.Children.Count < segments.Count - 1 ? SegmentGap : 0, 0),
                CornerRadius = new CornerRadius(2),
                Background = Track,
                ClipToBounds = true,
                // The fill needs the track's corners itself: clipping cuts to the rectangle, not
                // the rounded outline, so a full segment would otherwise draw square. A partial
                // fill is rounded on the left only, where it meets the track's edge.
                Child = new Border
                {
                    Width = SegmentWidth * fraction,
                    HorizontalAlignment = HorizontalAlignment.Left,
                    Background = fill,
                    CornerRadius = fraction >= 1 ? new CornerRadius(2) : new CornerRadius(2, 0, 0, 2),
                },
            });
        }

        return bar;
    }

    private void Place(UIElement element, int row, int column)
    {
        Grid.SetRow(element, row);
        Grid.SetColumn(element, column);
        Lines.Children.Add(element);
    }

    /// <summary>
    /// Puts the HUD where <see cref="HudPlacement.Place"/> says for the monitors connected now:
    /// at startup, and a second after the monitors last changed. Never saves; only a drop does.
    /// </summary>
    private void Restore()
    {
        var placed = _memory.Place(ActualWidth, ActualHeight, Monitors());

        MoveTo(placed.Position);
        AwayFromSaved = placed.AwayFromSaved;
    }

    /// <summary>
    /// After the text changed size: a HUD parked at a right or bottom edge has grown past it,
    /// and is pulled back only as far as it must be. The saved position is not touched; that
    /// records where the user dropped it, and this is not a drop.
    /// </summary>
    /// <remarks>
    /// Kept within the monitor it is on, not the virtual screen. The virtual screen is the
    /// bounding box of every monitor, and on a staggered layout a HUD can grow off the primary
    /// into a gap that is inside that box and on no monitor at all. Seen on first run, on a
    /// desk with a portrait monitor to the right of the primary that starts lower than it.
    /// </remarks>
    private void StayOnScreen()
    {
        var current = new HudPosition(Left, Top);
        var work = HudPlacement.NearestMonitor(Left, Top, Monitors()).WorkArea;
        var kept = HudPlacement.KeepWithin(current, ActualWidth, ActualHeight, work);

        if (kept != current)
        {
            MoveTo(kept);
        }
    }

    private void WatchCursor()
    {
        var solid = _dwell.Update(NativeMethods.CursorIsOver(_hwnd), _clock.Now);
        if (solid == _solid)
        {
            return;
        }

        _solid = solid;
        NativeMethods.SetClickThrough(_hwnd, on: !solid);
        // Visibly solid, so a click that will land is never a surprise.
        Panel.BorderBrush = solid ? SolidEdge : Brushes.Transparent;
    }

    /// <summary>
    /// A press on the HUD is either a drag or a click, and which one is not known until the
    /// button comes back up.
    ///
    /// <para>
    /// The window is moved by <see cref="Window.DragMove"/>, which returns on release, so the
    /// question "did this press move the HUD" is answered by comparing the position across it.
    /// Unmoved means the user clicked, and a click opens the panel (AC-23). Dragging the HUD to
    /// where they want it and having a window open on release would make the HUD unplaceable.
    /// </para>
    /// </summary>
    private void Press()
    {
        // Only reachable while solid: a click-through window never receives the button press.
        var before = new HudPosition(Left, Top);

        DragMove();

        if (new HudPosition(Left, Top) == before)
        {
            _openPanel();
            return;
        }

        // Snapped, saved at once, and the spot later placements start from. Wherever it lands is
        // now where the user left it, so it is not away.
        MoveTo(_memory.Drop(new HudPosition(Left, Top), ActualWidth, ActualHeight, Monitors()));
        AwayFromSaved = false;
    }

    /// <summary>
    /// Every connected monitor in WPF units, or the primary work area standing in as the only
    /// monitor if Windows cannot list them, which it can during a display change.
    /// </summary>
    private IReadOnlyList<DisplayMonitor> Monitors()
    {
        // deferred: physical pixels scaled through this window's DPI transform. The app declares
        // no per-monitor DPI awareness, so that transform is the system scale; a second monitor
        // at a different scale gets rectangles that are off by the ratio. Lifting it takes a
        // PerMonitorV2 manifest and a conversion per monitor, verified on a mixed-DPI desk.
        var source = PresentationSource.FromVisual(this)
            ?? throw new InvalidOperationException("The HUD is not on screen; the monitors were asked before it was shown or after it closed.");
        var toUnits = source.CompositionTarget.TransformFromDevice;

        ScreenArea InUnits(int left, int top, int right, int bottom)
        {
            var topLeft = toUnits.Transform(new Point(left, top));
            var bottomRight = toUnits.Transform(new Point(right, bottom));
            return new ScreenArea(topLeft.X, topLeft.Y, bottomRight.X - topLeft.X, bottomRight.Y - topLeft.Y);
        }

        var monitors = NativeMethods.Monitors()
            .Select(m => new DisplayMonitor(
                InUnits(m.Left, m.Top, m.Right, m.Bottom),
                InUnits(m.WorkLeft, m.WorkTop, m.WorkRight, m.WorkBottom),
                m.IsPrimary))
            .ToList();

        if (monitors.Count == 0)
        {
            var work = PrimaryWorkArea();
            monitors.Add(new DisplayMonitor(work, work, IsPrimary: true));
        }

        return monitors;
    }

    private void MoveTo(HudPosition position)
    {
        Left = position.Left;
        Top = position.Top;
    }

    private static ScreenArea PrimaryWorkArea()
    {
        var work = SystemParameters.WorkArea;
        return new ScreenArea(work.Left, work.Top, work.Width, work.Height);
    }
}
