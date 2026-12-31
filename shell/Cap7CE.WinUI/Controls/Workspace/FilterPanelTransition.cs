using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Windows.Foundation;
using Windows.UI.ViewManagement;

namespace Cap7CE.WinUI.Controls;

// Slide the filter and workspace together, reserving the larger grid height throughout the motion.
internal sealed class FilterPanelTransition : IDisposable
{
    private readonly Grid viewport, stack;
    private readonly ContentControl filter;
    private readonly TranslateTransform offset = new();
    private readonly UISettings settings = new();
    private Storyboard? active;
    private bool visible;

    public FilterPanelTransition(Grid viewport, Grid stack, ContentControl filter)
    {
        this.viewport = viewport; this.stack = stack; this.filter = filter;
        stack.RenderTransform = offset;
        viewport.SizeChanged += Resize;
    }

    public void SetInset(double left) => viewport.Margin = new(left, 0, 0, 0);

    public void Show(bool open, bool animate)
    {
        var interrupted = active is not null;
        var current = offset.Y;
        Stop();
        visible = open;
        if (!animate || !settings.AnimationsEnabled || !viewport.IsLoaded || viewport.ActualWidth <= 0 || viewport.ActualHeight <= 0)
        {
            Finish(); return;
        }

        filter.Visibility = Visibility.Visible;
        filter.IsHitTestVisible = open;
        filter.Measure(new Size(viewport.ActualWidth, double.PositiveInfinity));
        var distance = filter.DesiredSize.Height;
        if (distance <= 0 || distance >= viewport.ActualHeight) { Finish(); return; }

        viewport.Clip = new RectangleGeometry { Rect = new Rect(0, 0, viewport.ActualWidth, viewport.ActualHeight) };
        stack.Margin = new(0, 0, 0, -distance);
        var start = interrupted ? Math.Clamp(current, -distance, 0) : open ? -distance : 0;
        var end = open ? 0 : -distance;
        if (Math.Abs(start - end) < .5) { Finish(); return; }
        // Match the WinUI SplitView spline and shorten reversals to the remaining travel.
        var duration = TimeSpan.FromMilliseconds((open ? 200 : 100) * Math.Abs(end - start) / distance);
        var move = new DoubleAnimationUsingKeyFrames();
        move.KeyFrames.Add(new DiscreteDoubleKeyFrame { KeyTime = TimeSpan.Zero, Value = start });
        move.KeyFrames.Add(new SplineDoubleKeyFrame {
            KeyTime = duration, Value = end,
            KeySpline = new KeySpline { ControlPoint1 = new Point(0, .35), ControlPoint2 = new Point(.15, 1) }
        });
        Storyboard.SetTarget(move, offset);
        Storyboard.SetTargetProperty(move, "Y");
        active = new Storyboard();
        active.Children.Add(move);
        active.Completed += Completed;
        active.Begin();
    }

    private void Resize(object sender, SizeChangedEventArgs args) { if (active is not null) Finish(); }
    private void Completed(object? sender, object args) { if (ReferenceEquals(sender, active)) Finish(); }
    private void Stop()
    {
        if (active is null) return;
        active.Completed -= Completed;
        active.Stop(); active = null;
    }

    private void Finish()
    {
        Stop();
        filter.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
        filter.IsHitTestVisible = visible;
        stack.Margin = new(0); viewport.Clip = null;
    }

    public void Dispose()
    {
        viewport.SizeChanged -= Resize;
        Finish();
    }
}
