namespace Cap7CE.WinUI.Controllers;

internal sealed record WorkspaceLayoutSnapshot(double SidebarWidth, double DetailsWidth,
    bool SidebarVisible, bool SidebarCompact, bool SidebarOverlay, bool FiltersVisible, bool DetailsVisible, bool HorizontalGrid);

internal sealed class WorkspaceLayoutPolicy
{
    public const double ExpandedWidth = 156, CompactWidth = 48, OverlayThreshold = 780;
    public const double DefaultDetailsWidth = 280, MinimumDetailsWidth = 220, MaximumDetailsWidth = 420;
    private double previousWidth, previousHeight;
    private bool detailsConstrained, filtersConstrained, forceFilters, forceDetails;
    public bool RequiresRestore => detailsConstrained || filtersConstrained;

    public WorkspaceLayoutSnapshot Update(double width, double height, double sidebar, double details, bool showFilters, bool showDetails)
    {
        if (height < previousHeight) forceFilters = false;
        if (width < previousWidth || height < previousHeight) forceDetails = false;
        detailsConstrained = width < (detailsConstrained ? 960 : 900);
        filtersConstrained = height < (filtersConstrained ? 560 : 520);
        previousWidth = width; previousHeight = height;
        // Preserve the old icon-only preference without writing back automatic window constraints.
        var visible = height >= 360;
        var overlay = visible && width < OverlayThreshold;
        var compact = !visible || overlay || (double.IsFinite(sidebar) && sidebar < 90);
        var sidebarWidth = !visible ? 0 : compact ? CompactWidth : ExpandedWidth;
        return new(sidebarWidth, ClampDetails(details, width, sidebarWidth), visible, compact, overlay,
            showFilters && (!filtersConstrained || forceFilters), showDetails && ((!detailsConstrained && !filtersConstrained) || forceDetails), height < 360);
    }

    public void ForceOpen(bool filters)
    {
        if (filters) forceFilters = filtersConstrained;
        else forceDetails = detailsConstrained || filtersConstrained;
    }

    public void ClearForce(bool filters) { if (filters) forceFilters = false; else forceDetails = false; }
    public static double PreferredDetails(double value) => Clamp(value, MinimumDetailsWidth, MaximumDetailsWidth, DefaultDetailsWidth);
    public static double ClampDetails(double value, double width, double sidebar) => Math.Max(MinimumDetailsWidth,
        Math.Min(PreferredDetails(value), width - sidebar - 32 - 300));
    private static double Clamp(double value, double min, double max, double fallback) =>
        double.IsFinite(value) ? Math.Clamp(Math.Round(value, MidpointRounding.AwayFromZero), min, max) : fallback;
}
