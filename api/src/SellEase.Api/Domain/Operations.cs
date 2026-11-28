using System.ComponentModel.DataAnnotations;

namespace SellEase.Api.Domain;

/// <summary>
/// A worker (loader, carpenter, driver…) who goes on deliveries. Workers don't sign in; the Manager
/// keeps their details and picks the team for each delivery.
/// </summary>
public class Worker : EditableRecord
{
    /// <summary>Readable number, e.g. WK-000004.</summary>
    public required string Number { get; set; }
    public required string Name { get; set; }
    public required string Phone { get; set; }
    public string? Address { get; set; }
    /// <summary>What they do, e.g. Loader, Carpenter, Driver.</summary>
    public required string Role { get; set; }
    /// <summary>Monthly salary. Only Manager and Admin see workers at all.</summary>
    public decimal? MonthlySalary { get; set; }
    /// <summary>Date of joining.</summary>
    public DateOnly? JoinedOn { get; set; }
}

/// <summary>A photo kept as a record: a factory invoice, or proof of delivery. The file is in the photo store.</summary>
public class DocumentPhoto : IAudited
{
    public Guid Id { get; set; }
    public required string StorageKey { get; set; }
    public required string ContentType { get; set; }
    public long SizeBytes { get; set; }
    public Guid UploadedById { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}

public enum ItemCondition { Good, Damaged }

/// <summary>
/// Goods arriving from a factory against a factory order. Items can arrive in parts: each receipt lists
/// the factory-order lines that came, with their condition. Receipts are never changed or deleted.
/// </summary>
public class GoodsReceipt : IAudited
{
    public Guid Id { get; set; }
    /// <summary>Readable number, e.g. GR-000021.</summary>
    public required string Number { get; set; }
    public Guid PurchaseOrderId { get; set; }
    public DateOnly ReceivedOn { get; set; }
    public Guid ReceivedById { get; set; }
    /// <summary>The factory's own invoice number.</summary>
    public string? FactoryInvoiceNo { get; set; }
    public string? Note { get; set; }
    /// <summary>Photo of the factory invoice.</summary>
    public Guid? InvoicePhotoId { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;

    public List<GoodsReceiptLine> Lines { get; set; } = [];
}

public class GoodsReceiptLine : IAudited
{
    public Guid Id { get; set; }
    public Guid GoodsReceiptId { get; set; }
    public Guid PurchaseOrderLineId { get; set; }
    public ItemCondition Condition { get; set; }
    /// <summary>What is wrong, when damaged; otherwise optional.</summary>
    public string? Note { get; set; }
}

public enum DeliveryStatus { Scheduled, Delivered, Cancelled }

/// <summary>
/// Taking a Sale Order to the customer once all its items have arrived. One delivery per Sale Order
/// (a cancelled one can be scheduled again). Delivered with a receiver's name and a photo as proof.
/// </summary>
public class Delivery : IAudited
{
    public Guid Id { get; set; }
    /// <summary>Readable number, e.g. DL-000012.</summary>
    public required string Number { get; set; }
    public Guid SaleOrderId { get; set; }
    public DateOnly ScheduledFor { get; set; }
    public required string Address { get; set; }
    public string? Note { get; set; }
    public DeliveryStatus Status { get; set; } = DeliveryStatus.Scheduled;
    public Guid CreatedById { get; set; }

    public DateTimeOffset? DeliveredAt { get; set; }
    public Guid? DeliveredById { get; set; }
    /// <summary>Who took the furniture at the customer's end.</summary>
    public string? ReceivedBy { get; set; }
    public Guid? ProofPhotoId { get; set; }
    /// <summary>Why it was delivered while the customer still owed money.</summary>
    public string? OwingReason { get; set; }

    public string? CancelReason { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;

    [Timestamp]
    public uint Version { get; set; }

    public List<DeliveryWorker> Team { get; set; } = [];
}

/// <summary>A worker on a delivery's team.</summary>
public class DeliveryWorker : IAudited
{
    public Guid Id { get; set; }
    public Guid DeliveryId { get; set; }
    public Guid WorkerId { get; set; }
}
