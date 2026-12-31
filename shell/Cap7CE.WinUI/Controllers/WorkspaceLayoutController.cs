using Cap7CE.WinUI.Localization;
using Cap7CE.WinUI.Controls;
using Cap7CE.WinUI.Services;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Cap7CE.WinUI.Controllers;

internal sealed class WorkspaceLayoutController : IDisposable
{
    private const double Gap = 5;
    private readonly Window window;
    private readonly FrameworkElement surface;
    private readonly Grid root;
    private readonly ColumnDefinition detailsColumn;
    private readonly SplitView split;
    private readonly ContentControl filterHost;
    private readonly FrameworkElement mainHost, detailsHost;
    private readonly SidebarView sidebar;
    private readonly long openSubscription;
    private readonly PreferenceStore preferences;
    private readonly Action<UiMessage> notice;
    private readonly WorkspaceLayoutPolicy policy = new();
    private WorkspaceLayoutSnapshot? snapshot;
    private double detailsWidth;
    private bool disposed;
    private Task? pendingRestore;
    public event Action<bool>? DetailsVisibilityChanged;
    public event Action<bool>? HorizontalGridChanged;
    public bool HorizontalGrid => snapshot?.HorizontalGrid == true;

    public WorkspaceLayoutController(Window window, FrameworkElement surface, Grid root, SplitView split,
        ColumnDefinition detailsColumn, ContentControl filterHost, FrameworkElement mainHost, FrameworkElement detailsHost,
        SidebarView sidebar, PaneResizer detailsSizer, PreferenceStore preferences, Action<UiMessage> notice)
    {
        this.window = window; this.surface = surface; this.root = root; this.split = split;
        this.detailsColumn = detailsColumn; this.filterHost = filterHost;
        this.mainHost = mainHost; this.detailsHost = detailsHost; this.sidebar = sidebar;
        this.preferences = preferences; this.notice = notice;
        split.OpenPaneLength = WorkspaceLayoutPolicy.ExpandedWidth;
        split.CompactPaneLength = WorkspaceLayoutPolicy.CompactWidth;
        split.Pane = sidebar;
        sidebar.TogglePane += ToggleSidebar;
        openSubscription = split.RegisterPropertyChangedCallback(SplitView.IsPaneOpenProperty, (_, _) => PresentSidebar());
        detailsSizer.ResizeRequested += delta => ResizeDetails(-delta);
        detailsSizer.ResizeCompleted += SaveWidth;
        detailsSizer.ResetRequested += () => { detailsWidth = WorkspaceLayoutPolicy.DefaultDetailsWidth; Refresh(); SaveWidth(); };
        detailsSizer.KeyResizeRequested += delta => { ResizeDetails(-delta); SaveWidth(); };
        root.SizeChanged += OnSizeChanged;
        ApplyPreferences();
    }

    public void ApplyPreferences()
    {
        detailsWidth = WorkspaceLayoutPolicy.PreferredDetails(preferences.Current.DetailsWidth);
        Refresh();
    }

    private void OnSizeChanged(object sender, SizeChangedEventArgs e) => Refresh();
    private double ViewportWidth => surface.XamlRoot?.Size.Width ?? surface.ActualWidth;
    private double ViewportHeight => surface.XamlRoot?.Size.Height ?? surface.ActualHeight;
    public void Refresh()
    {
        if (disposed || ViewportWidth <= 0 || ViewportHeight <= 0) return;
        var prefs = preferences.Current;
        var next = policy.Update(ViewportWidth, ViewportHeight, prefs.SidebarWidth, detailsWidth, prefs.ShowFilters, prefs.ShowDetails);
        var previous = snapshot; snapshot = next;
        if (previous?.SidebarVisible != next.SidebarVisible || previous?.SidebarOverlay != next.SidebarOverlay ||
            previous?.SidebarCompact != next.SidebarCompact)
        {
            split.DisplayMode = !next.SidebarVisible ? SplitViewDisplayMode.Inline :
                next.SidebarOverlay ? SplitViewDisplayMode.CompactOverlay : SplitViewDisplayMode.CompactInline;
            split.IsPaneOpen = !next.SidebarCompact;
            sidebar.Visibility = next.SidebarVisible ? Visibility.Visible : Visibility.Collapsed;
        }
        filterHost.Visibility = next.FiltersVisible ? Visibility.Visible : Visibility.Collapsed;
        detailsHost.Visibility = next.DetailsVisible ? Visibility.Visible : Visibility.Collapsed;
        detailsColumn.Width = new(next.DetailsVisible ? next.DetailsWidth + Gap : 0);
        root.ColumnSpacing = root.RowSpacing = 0;
        var leftGap = next.SidebarVisible ? Gap : 0;
        filterHost.Margin = new(leftGap,0,0,0);
        mainHost.Margin = new(leftGap,next.FiltersVisible ? Gap : 0,0,0);
        detailsHost.Margin = new(Gap,next.FiltersVisible ? Gap : 0,0,0);
        root.Padding = new(Gap, 0, Gap, Gap);
        PresentSidebar();
        if (previous?.DetailsVisible != next.DetailsVisible) DetailsVisibilityChanged?.Invoke(next.DetailsVisible);
        if (previous?.HorizontalGrid != next.HorizontalGrid) HorizontalGridChanged?.Invoke(next.HorizontalGrid);
    }

    private void PresentSidebar()
    {
        if (disposed || snapshot is not { SidebarVisible: true } state) return;
        // The native compact pane clips a full-width canvas. Center the controls in the visible rail.
        sidebar.Width = split.IsPaneOpen ? split.OpenPaneLength : split.CompactPaneLength;
        sidebar.ApplyLayout(!split.IsPaneOpen, state.SidebarOverlay, state.FiltersVisible, state.DetailsVisible);
    }

    public void DismissOverlay()
    {
        if (snapshot?.SidebarOverlay == true) split.IsPaneOpen = false;
    }

    private async void ToggleSidebar()
    {
        if (disposed || snapshot is not { SidebarVisible: true } state) return;
        if (state.SidebarOverlay) { split.IsPaneOpen = !split.IsPaneOpen; return; }
        var width = state.SidebarCompact ? WorkspaceLayoutPolicy.ExpandedWidth : WorkspaceLayoutPolicy.CompactWidth;
        try { await preferences.UpdateAsync(value => value with { SidebarWidth = width }); }
        catch (Exception error) { if (!disposed) notice(FailureText.From(error)); }
        Refresh();
    }

    private void ResizeDetails(double delta)
    {
        if (disposed || snapshot is not { } current) return;
        detailsWidth = WorkspaceLayoutPolicy.ClampDetails(current.DetailsWidth + delta, ViewportWidth, current.SidebarWidth);
        Refresh();
    }

    private async void SaveWidth()
    {
        if (disposed) return;
        var width = detailsWidth;
        try { await preferences.UpdateAsync(value => value with { DetailsWidth = width }); }
        catch (Exception error) { notice(FailureText.From(error)); }
    }

    public async Task ToggleAsync(bool filters)
    {
        if (disposed) return;
        var visible = filters ? snapshot?.FiltersVisible == true : snapshot?.DetailsVisible == true;
        if (visible) policy.ClearForce(filters);
        else
        {
            if (policy.RequiresRestore) await (pendingRestore ??= RestoreAsync());
            if (disposed) return;
            policy.ForceOpen(filters);
        }
        var prefs = preferences.Current;
        await preferences.SaveAsync(filters ? prefs with { ShowFilters = !visible } : prefs with { ShowDetails = !visible });
        Refresh();
    }

    private async Task RestoreAsync()
    {
        await Task.Yield();
        try
        {
            if (disposed) return;
            MainWindowGeometry.RestoreDefault(window);
            await LayoutTurnAsync(); await LayoutTurnAsync();
            if (!disposed) { root.UpdateLayout(); Refresh(); }
        }
        finally { pendingRestore = null; }
    }

    private Task LayoutTurnAsync()
    {
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        if (!root.DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () => completion.TrySetResult())) completion.TrySetResult();
        return completion.Task;
    }

    public void Dispose()
    {
        disposed = true; root.SizeChanged -= OnSizeChanged;
        sidebar.TogglePane -= ToggleSidebar;
        split.UnregisterPropertyChangedCallback(SplitView.IsPaneOpenProperty, openSubscription);
    }
}
