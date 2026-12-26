namespace CleanSnap.Services;

public enum QuickAccessDragMode
{
    None,
    SwipeDismiss,
    ExternalFileDrag,
    PinWindow
}

public static class QuickAccessDragGesture
{
    public const double DragThresholdDip = 8.0;
    public const double SwipeEdgeRatio = 0.75;
    public const double PinDistanceThresholdDip = 36.0;
    public const double SwipeDismissDistanceDip = 48.0;
    public const double SwipeFlickDistanceDip = 20.0;
    public const double SwipeFlickVelocityDipPerSec = 380.0;

    public static double EdgePush(double dxDip, bool isRightCorner) =>
        isRightCorner ? dxDip : -dxDip;

    public static bool IsSwipingTowardEdge(double dxDip, double dyDip, bool isRightCorner)
    {
        double edgePush = EdgePush(dxDip, isRightCorner);
        return edgePush > 0 && edgePush > Math.Abs(dyDip) * SwipeEdgeRatio;
    }

    public static QuickAccessDragMode ClassifyStart(double dxDip, double dyDip, bool isRightCorner, bool ctrlHeld)
    {
        double distDip = Math.Sqrt(dxDip * dxDip + dyDip * dyDip);
        if (distDip < DragThresholdDip)
            return QuickAccessDragMode.None;

        if (ctrlHeld)
            return QuickAccessDragMode.PinWindow;

        if (IsSwipingTowardEdge(dxDip, dyDip, isRightCorner))
            return QuickAccessDragMode.SwipeDismiss;

        return QuickAccessDragMode.ExternalFileDrag;
    }

    public static bool ShouldDismissOnSwipeRelease(double edgePushDip, double edgeVelocityDipPerSec) =>
        edgePushDip >= SwipeDismissDistanceDip ||
        (edgePushDip >= SwipeFlickDistanceDip && edgeVelocityDipPerSec >= SwipeFlickVelocityDipPerSec);

    public static bool ShouldPinOnRelease(double movedFromDockDip, double edgePushDip) =>
        movedFromDockDip > PinDistanceThresholdDip && edgePushDip < 10.0;
}
