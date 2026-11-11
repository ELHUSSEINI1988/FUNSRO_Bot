namespace FunSro.Inventory.Components;

internal readonly struct SmartSortResult
{
    public SmartSortResult(bool success, int stackMoves, int positionMoves, string error)
    {
        Success = success;
        StackMoves = stackMoves;
        PositionMoves = positionMoves;
        Error = error;
    }

    public bool Success { get; }

    public int StackMoves { get; }

    public int PositionMoves { get; }

    public string Error { get; }

    public static readonly SmartSortResult Busy = new(false, 0, 0, "Busy");

    public static readonly SmartSortResult PlayerBusy = new(false, 0, 0, "PlayerBusy");

    public static readonly SmartSortResult MoveFailed = new(false, 0, 0, "MoveFailed");

    public static readonly SmartSortResult Interrupted = new(false, 0, 0, "Interrupted");

    public static readonly SmartSortResult InventoryChanged = new(false, 0, 0, "InventoryChanged");
}
