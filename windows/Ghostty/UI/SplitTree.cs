using Ghostty.Controls;
using Ghostty.Native;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;

namespace Ghostty.UI;

/// <summary>
/// A split: two panes side by side (horizontal) or stacked (vertical)
/// with a draggable divider. The macOS equivalent is SplitView.swift.
/// </summary>
internal sealed partial class SplitNode : Grid
{
    const double DividerSize = 1;
    const double DividerHitSize = 6;

    public bool Horizontal { get; }
    public double Ratio { get; private set; } = 0.5;
    public FrameworkElement First { get; private set; }
    public FrameworkElement Second { get; private set; }
    readonly Border _divider;
    readonly Grid _hit;
    FrameworkElement? _zoomed;

    public SplitNode(bool horizontal, FrameworkElement first, FrameworkElement second)
    {
        Horizontal = horizontal;
        First = first;
        Second = second;
        _divider = new Border { Background = DividerBrush() };
        _hit = new Grid { Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent) };
        if (horizontal)
        {
            ColumnDefinitions.Add(new ColumnDefinition());
            ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(DividerSize) });
            ColumnDefinitions.Add(new ColumnDefinition());
            SetColumn(first, 0);
            SetColumn(_divider, 1);
            SetColumn(second, 2);
            _hit.Width = DividerHitSize;
            SetColumn(_hit, 1);
        }
        else
        {
            RowDefinitions.Add(new RowDefinition());
            RowDefinitions.Add(new RowDefinition { Height = new GridLength(DividerSize) });
            RowDefinitions.Add(new RowDefinition());
            SetRow(first, 0);
            SetRow(_divider, 1);
            SetRow(second, 2);
            _hit.Height = DividerHitSize;
            SetRow(_hit, 1);
        }
        _hit.HorizontalAlignment = HorizontalAlignment.Center;
        _hit.VerticalAlignment = VerticalAlignment.Center;
        if (horizontal) _hit.VerticalAlignment = VerticalAlignment.Stretch;
        else _hit.HorizontalAlignment = HorizontalAlignment.Stretch;
        Canvas.SetZIndex(_hit, 10);

        Children.Add(first);
        Children.Add(_divider);
        Children.Add(second);
        Children.Add(_hit);
        ApplyRatio();

        ProtectedCursor = null;
        _hit.PointerEntered += (_, _) => SetResizeCursor(true);
        _hit.PointerExited += (_, _) => { if (!_dragging) SetResizeCursor(false); };
        _hit.PointerPressed += OnDividerPressed;
        _hit.PointerMoved += OnDividerMoved;
        _hit.PointerReleased += OnDividerReleased;
        _hit.DoubleTapped += (_, _) => { SetRatio(0.5); };
    }

    static Brush DividerBrush()
    {
        var c = Core.GhosttyHost.GetColor("split-divider-color");
        if (c is { } d) return new SolidColorBrush(global::Windows.UI.Color.FromArgb(255, d.R, d.G, d.B));
        var bg = Core.GhosttyHost.GetColor("background") ?? new ConfigColor { R = 0x28, G = 0x2c, B = 0x34 };
        // Like macOS: a divider a little darker than the background.
        return new SolidColorBrush(global::Windows.UI.Color.FromArgb(255,
            (byte)(bg.R * 0.6), (byte)(bg.G * 0.6), (byte)(bg.B * 0.6)));
    }

    void SetResizeCursor(bool on) =>
        ProtectedCursor = on
            ? InputSystemCursor.Create(Horizontal ? InputSystemCursorShape.SizeWestEast : InputSystemCursorShape.SizeNorthSouth)
            : null;

    bool _dragging;

    void OnDividerPressed(object sender, PointerRoutedEventArgs e)
    {
        _dragging = true;
        _hit.CapturePointer(e.Pointer);
        e.Handled = true;
    }

    void OnDividerMoved(object sender, PointerRoutedEventArgs e)
    {
        if (!_dragging) return;
        var p = e.GetCurrentPoint(this).Position;
        double total = Horizontal ? ActualWidth : ActualHeight;
        if (total <= 0) return;
        SetRatio((Horizontal ? p.X : p.Y) / total);
        e.Handled = true;
    }

    void OnDividerReleased(object sender, PointerRoutedEventArgs e)
    {
        _dragging = false;
        _hit.ReleasePointerCapture(e.Pointer);
        SetResizeCursor(false);
        e.Handled = true;
    }

    public void SetRatio(double ratio)
    {
        Ratio = Math.Clamp(ratio, 0.05, 0.95);
        ApplyRatio();
    }

    /// <summary>Move the divider by a number of pixels (DIPs).</summary>
    public void Nudge(double dips)
    {
        double total = Horizontal ? ActualWidth : ActualHeight;
        if (total <= 0) return;
        SetRatio(Ratio + dips / total);
    }

    void ApplyRatio()
    {
        GridLength a, b;
        if (_zoomed == First) { a = new GridLength(1, GridUnitType.Star); b = new GridLength(0); }
        else if (_zoomed == Second) { a = new GridLength(0); b = new GridLength(1, GridUnitType.Star); }
        else { a = new GridLength(Ratio, GridUnitType.Star); b = new GridLength(1 - Ratio, GridUnitType.Star); }

        var dividerVisible = _zoomed is null ? Visibility.Visible : Visibility.Collapsed;
        _divider.Visibility = dividerVisible;
        _hit.Visibility = dividerVisible;
        if (Horizontal)
        {
            ColumnDefinitions[0].Width = a;
            ColumnDefinitions[1].Width = _zoomed is null ? new GridLength(DividerSize) : new GridLength(0);
            ColumnDefinitions[2].Width = b;
        }
        else
        {
            RowDefinitions[0].Height = a;
            RowDefinitions[1].Height = _zoomed is null ? new GridLength(DividerSize) : new GridLength(0);
            RowDefinitions[2].Height = b;
        }
        First.Visibility = _zoomed is null || _zoomed == First ? Visibility.Visible : Visibility.Collapsed;
        Second.Visibility = _zoomed is null || _zoomed == Second ? Visibility.Visible : Visibility.Collapsed;
    }

    public void SetZoomed(FrameworkElement? child)
    {
        _zoomed = child;
        ApplyRatio();
    }

    public void Replace(FrameworkElement oldChild, FrameworkElement newChild)
    {
        int index = Children.IndexOf(oldChild);
        Children.RemoveAt(index);
        if (Horizontal) SetColumn(newChild, GetColumn(oldChild));
        else SetRow(newChild, GetRow(oldChild));
        Children.Insert(index, newChild);
        if (First == oldChild) First = newChild;
        if (Second == oldChild) Second = newChild;
        ApplyRatio();
    }

    /// <summary>Detach both children so they can be re-parented.</summary>
    public void DetachChildren()
    {
        Children.Remove(First);
        Children.Remove(Second);
    }
}

/// <summary>Split tree operations for a tab.</summary>
internal static class SplitTree
{
    public static FrameworkElement RootOf(Grid host) => (FrameworkElement)host.Children[0];

    public static IEnumerable<TerminalControl> Leaves(FrameworkElement node)
    {
        if (node is TerminalControl t)
        {
            yield return t;
        }
        else if (node is SplitNode s)
        {
            foreach (var x in Leaves(s.First)) yield return x;
            foreach (var x in Leaves(s.Second)) yield return x;
        }
    }

    public static bool Contains(Grid host, TerminalControl terminal) =>
        host.Children.Count > 0 && Leaves(RootOf(host)).Contains(terminal);

    static SplitNode? ParentOf(FrameworkElement node) =>
        VisualTreeHelperParent(node) as SplitNode;

    static DependencyObject? VisualTreeHelperParent(FrameworkElement node) => node.Parent;

    public static TerminalControl Split(TerminalWindow window, TerminalTab tab, TerminalControl from, SplitDirection direction)
    {
        var created = new TerminalControl(window, from.Surface, SurfaceContext.Split);
        bool horizontal = direction is SplitDirection.Right or SplitDirection.Left;
        bool newFirst = direction is SplitDirection.Left or SplitDirection.Up;

        var parent = ParentOf(from);
        if (parent is not null)
        {
            // Swap `from` out for a placeholder while we build the new node.
            var placeholder = new Grid();
            parent.Replace(from, placeholder);
            var node = newFirst ? new SplitNode(horizontal, created, from) : new SplitNode(horizontal, from, created);
            parent.Replace(placeholder, node);
        }
        else
        {
            tab.Host.Children.Remove(from);
            var node = newFirst ? new SplitNode(horizontal, created, from) : new SplitNode(horizontal, from, created);
            tab.Host.Children.Add(node);
        }

        tab.Focused = created;
        // Focus the new pane once it is in the tree. Queue it at low
        // priority so it runs after `from` has been re-attached (for left
        // and up splits the new pane loads first and `from` would otherwise
        // end up focused), and only once: Loaded fires again whenever the
        // pane is re-parented by a later split, which must not steal focus.
        void FocusOnce(object sender, RoutedEventArgs e)
        {
            created.Loaded -= FocusOnce;
            created.DispatcherQueue.TryEnqueue(
                Microsoft.UI.Dispatching.DispatcherQueuePriority.Low,
                () => { if (tab.Focused == created) created.FocusTerminal(); });
        }
        created.Loaded += FocusOnce;
        return created;
    }

    /// <summary>Remove a pane. Returns false if it was the only pane.</summary>
    public static bool Remove(TerminalTab tab, TerminalControl terminal)
    {
        var parent = ParentOf(terminal);
        if (parent is null) return false;

        var sibling = parent.First == terminal ? parent.Second : parent.First;
        parent.SetZoomed(null);
        parent.DetachChildren();
        terminal.Destroy();

        var grand = ParentOf(parent);
        if (grand is not null)
        {
            grand.Replace(parent, sibling);
        }
        else
        {
            tab.Host.Children.Remove(parent);
            tab.Host.Children.Add(sibling);
        }

        var focus = Leaves(sibling).First();
        tab.Focused = focus;
        focus.FocusTerminal();
        return true;
    }

    public static bool Goto(TerminalTab tab, TerminalControl from, GotoSplit where)
    {
        var leaves = Leaves(RootOf(tab.Host)).ToList();
        if (leaves.Count < 2) return false;
        TerminalControl? target = null;
        int i = leaves.IndexOf(from);

        switch (where)
        {
            case GotoSplit.Previous:
                target = leaves[(i - 1 + leaves.Count) % leaves.Count];
                break;
            case GotoSplit.Next:
                target = leaves[(i + 1) % leaves.Count];
                break;
            default:
                target = Nearest(tab.Host, from, leaves, where);
                break;
        }
        if (target is null) return false;
        target.FocusTerminal();
        return true;
    }

    static Rect Bounds(UIElement root, FrameworkElement el)
    {
        var p = el.TransformToVisual(root).TransformPoint(new Point(0, 0));
        return new Rect(p.X, p.Y, el.ActualWidth, el.ActualHeight);
    }

    static TerminalControl? Nearest(Grid host, TerminalControl from, List<TerminalControl> leaves, GotoSplit where)
    {
        var a = Bounds(host, from);
        var ac = new Point(a.X + a.Width / 2, a.Y + a.Height / 2);
        TerminalControl? best = null;
        double bestDist = double.MaxValue;
        foreach (var t in leaves)
        {
            if (t == from) continue;
            var b = Bounds(host, t);
            bool ok = where switch
            {
                GotoSplit.Left => b.Right <= a.Left + 1,
                GotoSplit.Right => b.Left >= a.Right - 1,
                GotoSplit.Up => b.Bottom <= a.Top + 1,
                GotoSplit.Down => b.Top >= a.Bottom - 1,
                _ => false,
            };
            if (!ok) continue;
            var bc = new Point(b.X + b.Width / 2, b.Y + b.Height / 2);
            double d = Math.Pow(bc.X - ac.X, 2) + Math.Pow(bc.Y - ac.Y, 2);
            if (d < bestDist) { bestDist = d; best = t; }
        }
        return best;
    }

    public static bool Resize(TerminalTab tab, TerminalControl from, ResizeSplitDirection dir, ushort amount)
    {
        bool horizontal = dir is ResizeSplitDirection.Left or ResizeSplitDirection.Right;
        FrameworkElement node = from;
        for (var parent = ParentOf(node); parent is not null; node = parent, parent = ParentOf(parent))
        {
            if (parent.Horizontal != horizontal) continue;
            // Move the divider toward `dir`.
            double delta = dir is ResizeSplitDirection.Left or ResizeSplitDirection.Up ? -amount : amount;
            parent.Nudge(delta);
            return true;
        }
        return false;
    }

    public static void Equalize(TerminalTab tab)
    {
        static int Weight(FrameworkElement n, bool horizontal) => n switch
        {
            SplitNode s when s.Horizontal == horizontal => Weight(s.First, horizontal) + Weight(s.Second, horizontal),
            _ => 1,
        };

        void Walk(FrameworkElement n)
        {
            if (n is not SplitNode s) return;
            double a = Weight(s.First, s.Horizontal), b = Weight(s.Second, s.Horizontal);
            s.SetRatio(a / (a + b));
            Walk(s.First);
            Walk(s.Second);
        }

        Walk(RootOf(tab.Host));
    }

    public static bool ToggleZoom(TerminalTab tab, TerminalControl terminal)
    {
        var parent = ParentOf(terminal);
        if (parent is null) return false;
        bool zoom = !tab.Zoomed;
        FrameworkElement node = terminal;
        for (var p = parent; p is not null; node = p, p = ParentOf(p))
            p.SetZoomed(zoom ? node : null);
        tab.Zoomed = zoom;
        terminal.FocusTerminal();
        return true;
    }
}
