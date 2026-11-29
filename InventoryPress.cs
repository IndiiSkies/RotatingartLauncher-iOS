namespace RotatingArtLauncher;

// Inventory touches must wait before sending left-click: otherwise the item is
// already picked up by the time a long press turns into right-click.
internal sealed class InventoryPress(long startedAt, double x, double y)
{
    internal const int HoldMilliseconds = 500;
    private const double DragDistance = 10;
    public double OriginX { get; } = x;
    public double OriginY { get; } = y;
    public double X { get; private set; } = x;
    public double Y { get; private set; } = y;
    public bool Dragging { get; private set; }
    public bool RightClick { get; private set; }
    public bool RightClickObserved { get; set; }
    private uint dragFrame;
    public bool TapOnRelease => !Dragging && !RightClick;

    public bool Move(double nextX, double nextY, uint frame)
    {
        X = nextX;
        Y = nextY;
        if (Dragging || RightClick ||
            (X - OriginX) * (X - OriginX) + (Y - OriginY) * (Y - OriginY) <= DragDistance * DragDistance)
            return false;
        Dragging = true;
        dragFrame = frame;
        return true;
    }

    public void Update(long now)
    {
        if (!Dragging && now - startedAt >= HoldMilliseconds)
            RightClick = true;
    }

    // The game must observe left-down at the original slot before the pointer
    // follows a drag; SDL polls the final pointer position once per frame.
    public bool FollowDrag(uint frame) => Dragging && frame != dragFrame;
}
