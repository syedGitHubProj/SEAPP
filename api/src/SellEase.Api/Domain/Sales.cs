using System.ComponentModel.DataAnnotations;

namespace SellEase.Api.Domain;

/// <summary>Where a Sale Order is in its journey. Payment progress is tracked separately.</summary>
public enum SaleOrderStatus
{
    Confirmed,
    FactoryOrdered,
    InProduction,
    Received,
    ReadyForDelivery,
    Delivered,
    Closed,
    Cancelled,
}

public enum PaymentMethod { Cash, Bank, Card }

/// <summary>Money taken from the customer, money given back, or the undoing of an earlier entry.</summary>
public enum PaymentKind { Payment, Refund, Reversal }

/// <summary>
/// What a customer buys. Each chosen item is its own line, so items of one design can later go to
/// different factories. Lines and payments are never deleted: a mistake in a payment is undone by a
/// reversal, and an order is cancelled (with a reason), not removed.
/// </summary>
public class SaleOrder : IAudited
{
    public Guid Id { get; set; }
    /// <summary>Readable number, e.g. SO-000145.</summary>
    public required string Number { get; set; }
    public Guid BranchId { get; set; }
    public Guid CustomerId { get; set; }
    /// <summary>The staff member who took the order. A Salesman sees only their own orders.</summary>
    public Guid SalesmanId { get; set; }
    /// <summary>The business day (Asia/Karachi) the order was taken.</summary>
    public DateOnly OrderDate { get; set; }
    /// <summary>The delivery date promised to the customer.</summary>
    public DateOnly DeliveryDate { get; set; }
    public string? Note { get; set; }
    public SaleOrderStatus Status { get; set; } = SaleOrderStatus.Confirmed;
    /// <summary>Sum of the lines' agreed prices × quantities, saved when the order is taken.</summary>
    public decimal Total { get; set; }
    public string? CancelReason { get; set; }
    public DateTimeOffset? CancelledAt { get; set; }
    public Guid? CancelledById { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    /// <summary>Touched by every payment, so two payments saved at once can't both pass the balance check.</summary>
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;

    [Timestamp]
    public uint Version { get; set; }

    public List<SaleOrderLine> Lines { get; set; } = [];
    public List<SalePayment> Payments { get; set; } = [];
}

/// <summary>
/// One item on a Sale Order, with a snapshot of the design, choices and prices at the time of sale,
/// so later catalogue changes don't alter it. Lines chosen together from one design share a <c>Group</c>.
/// </summary>
public class SaleOrderLine : IAudited
{
    public Guid Id { get; set; }
    public Guid SaleOrderId { get; set; }
    /// <summary>1, 2, 3… in the order shown.</summary>
    public int LineNo { get; set; }
    /// <summary>Lines picked together from one design (or one other item) share this number.</summary>
    public int Group { get; set; }

    public Guid? DesignId { get; set; }
    public string? DesignCode { get; set; }
    public string? DesignName { get; set; }
    public Guid? CategoryItemId { get; set; }
    public Guid? OtherItemId { get; set; }
    /// <summary>The item sold, e.g. "Bed king" or "Mirror".</summary>
    public required string ItemName { get; set; }
    public string? MaterialName { get; set; }
    public string? ColorName { get; set; }
    public string? ColorHex { get; set; }

    public int Quantity { get; set; }
    /// <summary>Catalogue price per piece at the time of sale (the material's extra charge is on the group's first line).</summary>
    public decimal ListUnitPrice { get; set; }
    /// <summary>Price per piece agreed with the customer; may be below the catalogue price.</summary>
    public decimal AgreedUnitPrice { get; set; }
}

/// <summary>Money in (a payment) or out (a refund) on a Sale Order. Never changed or deleted once saved.</summary>
public class SalePayment : IAudited
{
    public Guid Id { get; set; }
    /// <summary>Readable receipt number, e.g. RC-000031.</summary>
    public required string Number { get; set; }
    public Guid SaleOrderId { get; set; }
    public PaymentKind Kind { get; set; }
    public PaymentMethod Method { get; set; }
    /// <summary>Always positive. A payment adds to what the customer has paid; a refund takes away; a reversal undoes the entry it reverses.</summary>
    public decimal Amount { get; set; }
    /// <summary>+1 when money came in, -1 when it went out.</summary>
    public int Direction { get; set; }
    public DateTimeOffset At { get; set; } = DateTimeOffset.UtcNow;
    public Guid TakenById { get; set; }
    public string? Note { get; set; }
    /// <summary>For a reversal: the entry it undoes.</summary>
    public Guid? ReversesPaymentId { get; set; }
}
