using System.ComponentModel.DataAnnotations;

namespace SellEase.Api.Domain;

/// <summary>Where a factory order is. "Late" isn't stored: it is worked out from the expected date.</summary>
public enum PurchaseOrderStatus
{
    /// <summary>A Salesman's factory order, with no cost yet, waiting for a Manager.</summary>
    PendingApproval,
    /// <summary>Sent back by a Manager with a reason; the Salesman can fix it and send it again.</summary>
    Rejected,
    /// <summary>Approved (or placed by a Manager) with a factory cost on every line.</summary>
    Ordered,
    InProduction,
    /// <summary>Some items have arrived; the rest are still at the factory.</summary>
    PartlyReceived,
    Received,
    Cancelled,
}

/// <summary>
/// What we buy from a factory, placed against one Sale Order. Every line points to the Sale Order
/// line it is made for, so each piece's selling price meets its factory cost. A Sale Order line can be
/// on only one active factory order. Factory orders are cancelled, never deleted.
/// </summary>
public class PurchaseOrder : IAudited
{
    public Guid Id { get; set; }
    /// <summary>Readable number, e.g. PO-000032.</summary>
    public required string Number { get; set; }
    public Guid BranchId { get; set; }
    public Guid SaleOrderId { get; set; }
    public Guid FactoryId { get; set; }
    /// <summary>Who placed it. A Salesman sees only the factory orders they placed.</summary>
    public Guid CreatedById { get; set; }
    public DateOnly OrderDate { get; set; }
    /// <summary>When the factory should finish.</summary>
    public DateOnly ExpectedDate { get; set; }
    public string? Note { get; set; }
    public PurchaseOrderStatus Status { get; set; }
    public string? RejectReason { get; set; }
    public Guid? ApprovedById { get; set; }
    public DateTimeOffset? ApprovedAt { get; set; }
    public string? CancelReason { get; set; }
    public DateTimeOffset? CancelledAt { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;

    [Timestamp]
    public uint Version { get; set; }

    public List<PurchaseOrderLine> Lines { get; set; } = [];
}

/// <summary>One Sale Order line ordered from the factory, with the factory cost per piece.</summary>
public class PurchaseOrderLine : IAudited
{
    public Guid Id { get; set; }
    public Guid PurchaseOrderId { get; set; }
    public Guid SaleOrderLineId { get; set; }
    public int Quantity { get; set; }
    /// <summary>Factory cost per piece. Empty on a Salesman's factory order until a Manager approves it.</summary>
    public decimal? UnitCost { get; set; }
    /// <summary>False once the factory order is cancelled, which frees the Sale Order line for another one.</summary>
    public bool IsActive { get; set; } = true;
}
