using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using SellEase.Api.Domain;

namespace SellEase.Api.Data;

public class AppDbContext(DbContextOptions<AppDbContext> options)
    : IdentityDbContext<AppUser, IdentityRole<Guid>, Guid>(options)
{
    public DbSet<Branch> Branches => Set<Branch>();
    public DbSet<BusinessSettings> Settings => Set<BusinessSettings>();
    public DbSet<NumberSequence> NumberSequences => Set<NumberSequence>();
    public DbSet<AuditEntry> AuditEntries => Set<AuditEntry>();
    public DbSet<Customer> Customers => Set<Customer>();
    public DbSet<Factory> Factories => Set<Factory>();
    public DbSet<Category> Categories => Set<Category>();
    public DbSet<Design> Designs => Set<Design>();
    public DbSet<CategoryItem> CategoryItems => Set<CategoryItem>();
    public DbSet<OtherItem> OtherItems => Set<OtherItem>();
    public DbSet<SaleOrder> SaleOrders => Set<SaleOrder>();
    public DbSet<SaleOrderLine> SaleOrderLines => Set<SaleOrderLine>();
    public DbSet<SalePayment> SalePayments => Set<SalePayment>();
    public DbSet<PurchaseOrder> PurchaseOrders => Set<PurchaseOrder>();
    public DbSet<PurchaseOrderLine> PurchaseOrderLines => Set<PurchaseOrderLine>();
    public DbSet<Worker> Workers => Set<Worker>();
    public DbSet<DocumentPhoto> DocumentPhotos => Set<DocumentPhoto>();
    public DbSet<GoodsReceipt> GoodsReceipts => Set<GoodsReceipt>();
    public DbSet<GoodsReceiptLine> GoodsReceiptLines => Set<GoodsReceiptLine>();
    public DbSet<Delivery> Deliveries => Set<Delivery>();
    public DbSet<Account> Accounts => Set<Account>();
    public DbSet<JournalEntry> JournalEntries => Set<JournalEntry>();
    public DbSet<JournalLine> JournalLines => Set<JournalLine>();
    public DbSet<Expense> Expenses => Set<Expense>();
    public DbSet<FactoryPayment> FactoryPayments => Set<FactoryPayment>();
    public DbSet<MoneyTransfer> MoneyTransfers => Set<MoneyTransfer>();
    public DbSet<DayClosing> DayClosings => Set<DayClosing>();
    public DbSet<SalesCommission> SalesCommissions => Set<SalesCommission>();
    public DbSet<StaffRole> StaffRoles => Set<StaffRole>();
    public DbSet<CommissionPayment> CommissionPayments => Set<CommissionPayment>();

    protected override void ConfigureConventions(ModelConfigurationBuilder configuration)
    {
        // Money is always numeric(18,2), never floating point.
        configuration.Properties<decimal>().HavePrecision(18, 2);
    }

    protected override void OnModelCreating(ModelBuilder b)
    {
        base.OnModelCreating(b);

        b.Entity<Branch>(e =>
        {
            e.Property(x => x.Code).HasMaxLength(20);
            e.Property(x => x.Name).HasMaxLength(200);
            e.HasIndex(x => x.Code).IsUnique();
        });

        b.Entity<AppUser>(e =>
        {
            e.Property(x => x.FullName).HasMaxLength(200);
            e.HasOne<Branch>().WithMany().HasForeignKey(x => x.BranchId).OnDelete(DeleteBehavior.Restrict);
        });

        b.Entity<BusinessSettings>(e =>
        {
            e.Property(x => x.Id).ValueGeneratedNever();
            e.Property(x => x.BusinessName).HasMaxLength(200);
            e.Property(x => x.CurrencyCode).HasMaxLength(3);
            e.Property(x => x.CurrencySymbol).HasMaxLength(10);
            e.Property(x => x.TimeZone).HasMaxLength(50);
            e.Property(x => x.Address).HasMaxLength(300);
            e.Property(x => x.Phone).HasMaxLength(60);
            e.Property(x => x.InvoiceFooter).HasMaxLength(500);
        });

        b.Entity<NumberSequence>(e =>
        {
            e.HasKey(x => x.Prefix);
            e.Property(x => x.Prefix).HasMaxLength(10);
        });

        b.Entity<Customer>(e =>
        {
            e.Property(x => x.Number).HasMaxLength(20);
            e.Property(x => x.Name).HasMaxLength(200);
            e.Property(x => x.Phone).HasMaxLength(30);
            e.Property(x => x.PhoneDigits).HasMaxLength(30);
            e.Property(x => x.Address).HasMaxLength(500);
            e.Property(x => x.Note).HasMaxLength(1000);
            e.HasIndex(x => x.Number).IsUnique();
            e.HasIndex(x => x.PhoneDigits);
            e.HasIndex(x => x.Name);
        });

        b.Entity<Factory>(e =>
        {
            e.Property(x => x.Number).HasMaxLength(20);
            e.Property(x => x.Name).HasMaxLength(200);
            e.Property(x => x.ContactPerson).HasMaxLength(200);
            e.Property(x => x.Phone).HasMaxLength(30);
            e.Property(x => x.City).HasMaxLength(100);
            e.Property(x => x.Speciality).HasMaxLength(500);
            e.HasIndex(x => x.Number).IsUnique();
            e.HasIndex(x => x.Name).IsUnique();
        });

        b.Entity<Category>(e =>
        {
            e.Property(x => x.Name).HasMaxLength(100);
            e.HasIndex(x => x.Name).IsUnique();
            e.HasMany(x => x.Items).WithOne().HasForeignKey(x => x.CategoryId).OnDelete(DeleteBehavior.Restrict);
        });

        b.Entity<CategoryItem>(e =>
        {
            e.Property(x => x.Name).HasMaxLength(100);
            e.HasIndex(x => new { x.CategoryId, x.Name }).IsUnique();
        });

        b.Entity<OtherItem>(e =>
        {
            e.Property(x => x.Name).HasMaxLength(200);
            e.HasIndex(x => x.Name).IsUnique();
        });

        b.Entity<DesignItem>(e =>
        {
            e.ToTable("DesignItems");
            e.HasOne<CategoryItem>().WithMany().HasForeignKey(x => x.CategoryItemId).OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(x => new { x.DesignId, x.CategoryItemId }).IsUnique();
        });

        b.Entity<Design>(e =>
        {
            e.Property(x => x.Code).HasMaxLength(20);
            e.Property(x => x.Name).HasMaxLength(200);
            e.Property(x => x.Dimensions).HasMaxLength(200);
            e.Property(x => x.Wood).HasMaxLength(100);
            e.Property(x => x.Description).HasMaxLength(2000);
            e.HasIndex(x => x.Code).IsUnique();
            e.HasOne<Category>().WithMany().HasForeignKey(x => x.CategoryId).OnDelete(DeleteBehavior.Restrict);
            e.HasMany(x => x.Materials).WithOne().HasForeignKey(x => x.DesignId).OnDelete(DeleteBehavior.Cascade);
            e.HasMany(x => x.Colors).WithOne().HasForeignKey(x => x.DesignId).OnDelete(DeleteBehavior.Cascade);
            e.HasMany(x => x.Items).WithOne().HasForeignKey(x => x.DesignId).OnDelete(DeleteBehavior.Cascade);
            e.HasMany(x => x.Accessories).WithOne().HasForeignKey(x => x.DesignId).OnDelete(DeleteBehavior.Cascade);
            e.HasMany(x => x.Photos).WithOne().HasForeignKey(x => x.DesignId).OnDelete(DeleteBehavior.Cascade);
        });
        b.Entity<DesignMaterial>(e => { e.ToTable("DesignMaterials"); e.Property(x => x.Name).HasMaxLength(100); });
        b.Entity<DesignColor>(e =>
        {
            e.ToTable("DesignColors");
            e.Property(x => x.Name).HasMaxLength(100);
            e.Property(x => x.Hex).HasMaxLength(7);
        });
        b.Entity<DesignAccessory>(e => { e.ToTable("DesignAccessories"); e.Property(x => x.Name).HasMaxLength(100); });

        b.Entity<DesignPhoto>(e =>
        {
            e.ToTable("DesignPhotos");
            e.Property(x => x.StorageKey).HasMaxLength(300);
            e.Property(x => x.ContentType).HasMaxLength(50);
        });

        b.Entity<SaleOrder>(e =>
        {
            e.Property(x => x.Number).HasMaxLength(20);
            e.Property(x => x.Note).HasMaxLength(1000);
            e.Property(x => x.CancelReason).HasMaxLength(500);
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(30);
            e.HasIndex(x => x.Number).IsUnique();
            e.HasIndex(x => x.SalesmanId);
            e.HasIndex(x => x.OrderDate);
            e.HasOne<Branch>().WithMany().HasForeignKey(x => x.BranchId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Customer>().WithMany().HasForeignKey(x => x.CustomerId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<AppUser>().WithMany().HasForeignKey(x => x.SalesmanId).OnDelete(DeleteBehavior.Restrict);
            e.HasMany(x => x.Lines).WithOne().HasForeignKey(x => x.SaleOrderId).OnDelete(DeleteBehavior.Restrict);
            e.HasMany(x => x.Payments).WithOne().HasForeignKey(x => x.SaleOrderId).OnDelete(DeleteBehavior.Restrict);
        });

        b.Entity<SaleOrderLine>(e =>
        {
            e.Property(x => x.DesignCode).HasMaxLength(20);
            e.Property(x => x.DesignName).HasMaxLength(200);
            e.Property(x => x.ItemName).HasMaxLength(200);
            e.Property(x => x.MaterialName).HasMaxLength(100);
            e.Property(x => x.ColorName).HasMaxLength(100);
            e.Property(x => x.ColorHex).HasMaxLength(7);
            e.HasIndex(x => new { x.SaleOrderId, x.LineNo }).IsUnique();
        });

        b.Entity<SalePayment>(e =>
        {
            e.Property(x => x.Number).HasMaxLength(20);
            e.Property(x => x.Note).HasMaxLength(500);
            e.Property(x => x.Kind).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.Method).HasConversion<string>().HasMaxLength(20);
            e.HasIndex(x => x.Number).IsUnique();
            e.HasIndex(x => x.At);
            // An entry can be reversed only once.
            e.HasIndex(x => x.ReversesPaymentId).IsUnique().HasFilter("\"ReversesPaymentId\" IS NOT NULL");
            e.HasOne<AppUser>().WithMany().HasForeignKey(x => x.TakenById).OnDelete(DeleteBehavior.Restrict);
        });

        b.Entity<PurchaseOrder>(e =>
        {
            e.Property(x => x.Number).HasMaxLength(20);
            e.Property(x => x.Note).HasMaxLength(1000);
            e.Property(x => x.RejectReason).HasMaxLength(500);
            e.Property(x => x.CancelReason).HasMaxLength(500);
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(30);
            e.HasIndex(x => x.Number).IsUnique();
            e.HasIndex(x => x.CreatedById);
            e.HasIndex(x => x.Status);
            e.HasOne<Branch>().WithMany().HasForeignKey(x => x.BranchId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<SaleOrder>().WithMany().HasForeignKey(x => x.SaleOrderId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Factory>().WithMany().HasForeignKey(x => x.FactoryId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<AppUser>().WithMany().HasForeignKey(x => x.CreatedById).OnDelete(DeleteBehavior.Restrict);
            e.HasMany(x => x.Lines).WithOne().HasForeignKey(x => x.PurchaseOrderId).OnDelete(DeleteBehavior.Restrict);
        });

        b.Entity<PurchaseOrderLine>(e =>
        {
            e.HasOne<SaleOrderLine>().WithMany().HasForeignKey(x => x.SaleOrderLineId).OnDelete(DeleteBehavior.Restrict);
            // A Sale Order line is on only one active factory order, even if two people order it at once.
            e.HasIndex(x => x.SaleOrderLineId).IsUnique().HasFilter("\"IsActive\"");
        });

        b.Entity<Worker>(e =>
        {
            e.Property(x => x.Number).HasMaxLength(20);
            e.Property(x => x.Name).HasMaxLength(200);
            e.Property(x => x.Phone).HasMaxLength(30);
            e.Property(x => x.Address).HasMaxLength(500);
            e.Property(x => x.Role).HasMaxLength(50);
            e.HasIndex(x => x.Number).IsUnique();
            // One staff record per app login.
            e.HasIndex(x => x.UserId).IsUnique().HasFilter("\"UserId\" IS NOT NULL");
            e.HasOne<AppUser>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Restrict);
        });

        b.Entity<StaffRole>(e =>
        {
            e.Property(x => x.Name).HasMaxLength(50);
            e.HasIndex(x => x.Name).IsUnique();
        });

        b.Entity<SalesCommission>(e =>
        {
            // A Sale Order earns commission once.
            e.HasIndex(x => x.SaleOrderId).IsUnique();
            e.HasIndex(x => x.WorkerId);
            e.HasOne<SaleOrder>().WithMany().HasForeignKey(x => x.SaleOrderId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Worker>().WithMany().HasForeignKey(x => x.WorkerId).OnDelete(DeleteBehavior.Restrict);
        });

        b.Entity<CommissionPayment>(e =>
        {
            e.Property(x => x.Number).HasMaxLength(20);
            e.Property(x => x.Note).HasMaxLength(500);
            e.Property(x => x.ReversedReason).HasMaxLength(500);
            e.Property(x => x.Method).HasConversion<string>().HasMaxLength(20);
            e.HasIndex(x => x.Number).IsUnique();
            e.HasOne<Worker>().WithMany().HasForeignKey(x => x.WorkerId).OnDelete(DeleteBehavior.Restrict);
        });

        b.Entity<DocumentPhoto>(e =>
        {
            e.Property(x => x.StorageKey).HasMaxLength(300);
            e.Property(x => x.ContentType).HasMaxLength(50);
            e.HasOne<AppUser>().WithMany().HasForeignKey(x => x.UploadedById).OnDelete(DeleteBehavior.Restrict);
        });

        b.Entity<GoodsReceipt>(e =>
        {
            e.Property(x => x.Number).HasMaxLength(20);
            e.Property(x => x.FactoryInvoiceNo).HasMaxLength(100);
            e.Property(x => x.Note).HasMaxLength(1000);
            e.HasIndex(x => x.Number).IsUnique();
            e.HasIndex(x => x.ReceivedOn);
            e.HasOne<PurchaseOrder>().WithMany().HasForeignKey(x => x.PurchaseOrderId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<AppUser>().WithMany().HasForeignKey(x => x.ReceivedById).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<DocumentPhoto>().WithMany().HasForeignKey(x => x.InvoicePhotoId).OnDelete(DeleteBehavior.Restrict);
            e.HasMany(x => x.Lines).WithOne().HasForeignKey(x => x.GoodsReceiptId).OnDelete(DeleteBehavior.Restrict);
        });

        b.Entity<GoodsReceiptLine>(e =>
        {
            e.Property(x => x.Condition).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.Note).HasMaxLength(500);
            // Each factory-order line arrives once.
            e.HasIndex(x => x.PurchaseOrderLineId).IsUnique();
            e.HasOne<PurchaseOrderLine>().WithMany().HasForeignKey(x => x.PurchaseOrderLineId).OnDelete(DeleteBehavior.Restrict);
        });

        b.Entity<Delivery>(e =>
        {
            e.Property(x => x.Number).HasMaxLength(20);
            e.Property(x => x.Address).HasMaxLength(500);
            e.Property(x => x.Note).HasMaxLength(1000);
            e.Property(x => x.ReceivedBy).HasMaxLength(200);
            e.Property(x => x.OwingReason).HasMaxLength(500);
            e.Property(x => x.CancelReason).HasMaxLength(500);
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(20);
            e.HasIndex(x => x.Number).IsUnique();
            e.HasIndex(x => x.ScheduledFor);
            // One delivery under way per Sale Order.
            e.HasIndex(x => x.SaleOrderId).IsUnique().HasFilter("\"Status\" <> 'Cancelled'");
            e.HasOne<SaleOrder>().WithMany().HasForeignKey(x => x.SaleOrderId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<DocumentPhoto>().WithMany().HasForeignKey(x => x.ProofPhotoId).OnDelete(DeleteBehavior.Restrict);
            e.HasMany(x => x.Team).WithOne().HasForeignKey(x => x.DeliveryId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<DeliveryWorker>(e =>
        {
            e.ToTable("DeliveryWorkers");
            e.HasOne<Worker>().WithMany().HasForeignKey(x => x.WorkerId).OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(x => new { x.DeliveryId, x.WorkerId }).IsUnique();
        });

        b.Entity<Account>(e =>
        {
            e.Property(x => x.Code).HasMaxLength(10);
            e.Property(x => x.Name).HasMaxLength(100);
            e.Property(x => x.SystemKey).HasMaxLength(30);
            e.Property(x => x.Type).HasConversion<string>().HasMaxLength(20);
            e.HasIndex(x => x.Code).IsUnique();
            e.HasIndex(x => x.Name).IsUnique();
            e.HasIndex(x => x.SystemKey).IsUnique().HasFilter("\"SystemKey\" IS NOT NULL");
        });

        b.Entity<JournalEntry>(e =>
        {
            e.Property(x => x.Number).HasMaxLength(20);
            e.Property(x => x.Description).HasMaxLength(300);
            e.Property(x => x.SourceType).HasMaxLength(40);
            e.HasIndex(x => x.Number).IsUnique();
            e.HasIndex(x => x.Date);
            // One entry per source record, so nothing is ever posted twice.
            e.HasIndex(x => new { x.SourceType, x.SourceId }).IsUnique();
            e.HasMany(x => x.Lines).WithOne().HasForeignKey(x => x.JournalEntryId).OnDelete(DeleteBehavior.Restrict);
        });

        b.Entity<JournalLine>(e =>
        {
            e.HasOne<Account>().WithMany().HasForeignKey(x => x.AccountId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Factory>().WithMany().HasForeignKey(x => x.FactoryId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<SaleOrder>().WithMany().HasForeignKey(x => x.SaleOrderId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Worker>().WithMany().HasForeignKey(x => x.WorkerId).OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(x => new { x.AccountId, x.JournalEntryId });
            e.ToTable(t => t.HasCheckConstraint("CK_JournalLines_OneSide", "(\"Debit\" >= 0 AND \"Credit\" >= 0) AND (\"Debit\" = 0 OR \"Credit\" = 0)"));
        });

        b.Entity<Expense>(e =>
        {
            e.Property(x => x.Number).HasMaxLength(20);
            e.Property(x => x.Description).HasMaxLength(300);
            e.Property(x => x.ReversedReason).HasMaxLength(500);
            e.Property(x => x.Method).HasConversion<string>().HasMaxLength(20);
            e.HasIndex(x => x.Number).IsUnique();
            e.HasIndex(x => x.Date);
            e.HasIndex(x => x.WorkerId);
            e.HasOne<Account>().WithMany().HasForeignKey(x => x.AccountId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Worker>().WithMany().HasForeignKey(x => x.WorkerId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<SaleOrder>().WithMany().HasForeignKey(x => x.SaleOrderId).OnDelete(DeleteBehavior.Restrict);
        });

        b.Entity<FactoryPayment>(e =>
        {
            e.Property(x => x.Number).HasMaxLength(20);
            e.Property(x => x.Note).HasMaxLength(500);
            e.Property(x => x.ReversedReason).HasMaxLength(500);
            e.Property(x => x.Method).HasConversion<string>().HasMaxLength(20);
            e.HasIndex(x => x.Number).IsUnique();
            e.HasOne<Factory>().WithMany().HasForeignKey(x => x.FactoryId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<PurchaseOrder>().WithMany().HasForeignKey(x => x.PurchaseOrderId).OnDelete(DeleteBehavior.Restrict);
        });

        b.Entity<MoneyTransfer>(e =>
        {
            e.Property(x => x.Number).HasMaxLength(20);
            e.Property(x => x.Note).HasMaxLength(500);
            e.Property(x => x.From).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.To).HasConversion<string>().HasMaxLength(20);
            e.HasIndex(x => x.Number).IsUnique();
        });

        b.Entity<DayClosing>(e =>
        {
            e.Ignore(x => x.Difference);
            e.Property(x => x.Reason).HasMaxLength(500);
            e.Property(x => x.ReopenReason).HasMaxLength(500);
            // One closing in force per day; an Admin can reopen it, then it can be closed again.
            e.HasIndex(x => x.Date).IsUnique().HasFilter("\"ReopenedAt\" IS NULL");
        });

        b.Entity<AuditEntry>(e =>
        {
            e.Property(x => x.UserName).HasMaxLength(256);
            e.Property(x => x.Action).HasMaxLength(50);
            e.Property(x => x.EntityType).HasMaxLength(100);
            e.Property(x => x.EntityId).HasMaxLength(100);
            e.Property(x => x.Changes).HasColumnType("jsonb");
            e.HasIndex(x => x.At);
            e.HasIndex(x => new { x.EntityType, x.EntityId });
        });
    }
}
