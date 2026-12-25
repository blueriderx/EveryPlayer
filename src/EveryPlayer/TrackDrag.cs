using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Threading;
using Track = EveryPlayer.Core.Track;

namespace EveryPlayer;

/// <summary>
/// Dragging rows of the track list to another place. A line shows where they will land and a small label follows the
/// pointer; near the edges the list scrolls. It also does the selecting for plain clicks, because the list box would
/// otherwise select every row the pointer passes while dragging.
/// </summary>
internal sealed class TrackDrag
{
    private const double Threshold = 5;
    private const double EdgeZone = 36;

    private readonly ListBox _list;
    private readonly FrameworkElement _host;
    private readonly Canvas _layer = new() { IsHitTestVisible = false, ClipToBounds = true };
    private readonly Border _line = new() { Height = 3, CornerRadius = new CornerRadius(1.5), Visibility = Visibility.Collapsed };
    private readonly Border _label = new()
    {
        CornerRadius = new CornerRadius(8), Padding = new Thickness(12, 7, 12, 8), MaxWidth = 240, Visibility = Visibility.Collapsed,
        BorderThickness = new Thickness(1),
        Effect = new DropShadowEffect { BlurRadius = 14, ShadowDepth = 3, Direction = 270, Opacity = 0.35 },
    };

    private readonly TextBlock _labelText = new() { TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly DispatcherTimer _scroll = new() { Interval = TimeSpan.FromMilliseconds(16) };
    private Track? _pressed;
    private bool _pressedInSelection;
    private Point _start;
    private Point _now;
    private int _target;
    private List<Track> _moving = [];

    /// <param name="host">The panel around the list; the insertion line and the label are drawn over it.</param>
    public TrackDrag(ListBox list, Grid host)
    {
        _list = list;
        _host = host;
        _line.SetResourceReference(Border.BackgroundProperty, "Accent");
        _label.SetResourceReference(Border.BackgroundProperty, "FlyoutBg");
        _label.SetResourceReference(Border.BorderBrushProperty, "Accent");
        _label.Child = _labelText;
        _layer.Children.Add(_line);
        _layer.Children.Add(_label);
        Grid.SetRowSpan(_layer, 9);
        Grid.SetColumnSpan(_layer, 9);
        host.Children.Add(_layer);

        list.PreviewMouseLeftButtonDown += OnDown;
        host.PreviewMouseMove += OnMove;
        host.PreviewMouseLeftButtonUp += OnUp;
        host.LostMouseCapture += (_, e) =>
        {
            if (ReferenceEquals(e.OriginalSource, host))
            {
                Cancel();
            }
        };
        _scroll.Tick += (_, _) => AutoScroll();
    }

    /// <summary>Whether rows may be moved right now (not while the list is filtered).</summary>
    public Func<bool> CanMove { get; init; } = () => true;

    /// <summary>The rows were dropped into the gap before this index.</summary>
    public Action<List<Track>, int> Dropped { get; init; } = (_, _) => { };

    public Action<Track> DoubleClicked { get; init; } = _ => { };

    public bool IsDragging => _moving.Count > 0;

    /// <summary>
    /// The gap the pointer is nearest to, as an index into the list. The rows are those on screen, top to bottom.
    /// </summary>
    internal static int GapAt(IReadOnlyList<(int Index, double Top, double Bottom)> rows, double y)
    {
        foreach (var (index, top, bottom) in rows)
        {
            if (y < (top + bottom) / 2)
            {
                return index;
            }
        }

        return rows.Count == 0 ? 0 : rows[^1].Index + 1;
    }

    public void Cancel()
    {
        _pressed = null;
        _moving = [];
        _scroll.Stop();
        _line.Visibility = _label.Visibility = Visibility.Collapsed;
        if (_host.IsMouseCaptured)
        {
            _host.ReleaseMouseCapture();
        }
    }

    private void OnDown(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is not DependencyObject source || Inside<ButtonBase>(source)
            || ItemsControl.ContainerFromElement(_list, source) is not ListBoxItem { DataContext: Track track } row)
        {
            return;
        }

        if (e.ClickCount == 2)
        {
            Cancel();
            DoubleClicked(track);
            e.Handled = true;
            return;
        }

        if (Keyboard.Modifiers != ModifierKeys.None)
        {
            return; // Ctrl and Shift select, as everywhere
        }

        Press(track, e.GetPosition(_host));
        row.Focus();
        _host.CaptureMouse();
        e.Handled = true;
    }

    internal void Press(Track track, Point at)
    {
        _pressed = track;
        _start = at;
        var selected = _list.SelectedItems.Contains(track);
        _pressedInSelection = selected && _list.SelectedItems.Count > 1;
        if (!selected)
        {
            SelectOnly(track);
        }
    }

    private void OnMove(object sender, MouseEventArgs e) => DragTo(e.GetPosition(_host));

    internal void DragTo(Point at)
    {
        if (_pressed is null)
        {
            return;
        }

        _now = at;
        if (!IsDragging)
        {
            if ((_now - _start).Length < Threshold || !CanMove())
            {
                return;
            }

            _moving = _list.SelectedItems.Cast<Track>().OrderBy(_list.Items.IndexOf).ToList();
            _labelText.Text = _moving.Count == 1 ? _moving[0].DisplayTitle : S.TrackCount(_moving.Count);
            _labelText.SetResourceReference(TextBlock.ForegroundProperty, "Fg");
            _line.Visibility = _label.Visibility = Visibility.Visible;
            _scroll.Start();
        }

        Follow();
    }

    private void OnUp(object sender, MouseButtonEventArgs e)
    {
        if (_pressed is not null)
        {
            Release();
            e.Handled = true;
        }
    }

    internal void Release()
    {
        if (_pressed is not { } track)
        {
            return;
        }

        var (moving, target) = (_moving, _target);
        var collapse = !IsDragging && _pressedInSelection;
        Cancel();
        if (moving.Count > 0)
        {
            Dropped(moving, target);
        }
        else if (collapse)
        {
            SelectOnly(track);
        }
    }

    private void SelectOnly(Track track)
    {
        _list.SelectedItems.Clear();
        _list.SelectedItems.Add(track);
    }

    private void Follow()
    {
        var rows = Rows();
        if (rows.Count == 0)
        {
            return;
        }

        _target = GapAt(rows, _now.Y);
        var last = rows.Find(r => r.Index == _target - 1);
        var y = rows.Find(r => r.Index == _target) is { Bottom: > 0 } next ? next.Top : last.Bottom;
        var area = _list.TransformToAncestor(_host).TransformBounds(new Rect(_list.RenderSize));
        _line.Width = Math.Max(0, area.Width - 20);
        Canvas.SetLeft(_line, area.Left + 6);
        Canvas.SetTop(_line, Math.Clamp(y, area.Top, area.Bottom - 3) - 1.5);

        _label.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        Canvas.SetLeft(_label, Math.Clamp(_now.X + 14, 0, Math.Max(0, _host.ActualWidth - _label.DesiredSize.Width)));
        Canvas.SetTop(_label, Math.Clamp(_now.Y + 10, 0, Math.Max(0, _host.ActualHeight - _label.DesiredSize.Height - 6)));
    }

    /// <summary>The rows that exist right now (the list only creates those on screen), in the coordinates of the host.</summary>
    private List<(int Index, double Top, double Bottom)> Rows()
    {
        var rows = new List<(int, double, double)>();
        if (Find<VirtualizingStackPanel>(_list) is { } panel)
        {
            foreach (var row in panel.Children.OfType<ListBoxItem>())
            {
                var index = _list.ItemContainerGenerator.IndexFromContainer(row);
                if (index >= 0)
                {
                    var top = row.TranslatePoint(default, _host).Y;
                    rows.Add((index, top, top + row.ActualHeight));
                }
            }
        }

        rows.Sort();
        return rows;
    }

    private void AutoScroll()
    {
        if (Find<ScrollViewer>(_list) is not { } viewer)
        {
            return;
        }

        var top = _list.TranslatePoint(default, _host).Y;
        var above = top + EdgeZone - _now.Y;
        var below = _now.Y - (top + _list.ActualHeight - EdgeZone);
        var step = above > 0 ? -Math.Min(above, 60) / 4 : below > 0 ? Math.Min(below, 60) / 4 : 0;
        if (step != 0)
        {
            viewer.ScrollToVerticalOffset(viewer.VerticalOffset + step);
            Follow();
        }
    }

    private static bool Inside<T>(DependencyObject? element)
        where T : DependencyObject
    {
        for (; element is not null and not ListBox; element = element is Visual ? VisualTreeHelper.GetParent(element) : LogicalTreeHelper.GetParent(element))
        {
            if (element is T)
            {
                return true;
            }
        }

        return false;
    }

    internal static T? Find<T>(DependencyObject root)
        where T : DependencyObject
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if ((child as T ?? Find<T>(child)) is { } found)
            {
                return found;
            }
        }

        return null;
    }
}
