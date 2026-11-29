using QuestPDF.Fluent;
using QuestPDF.Helpers;
using SellEase.Api.Domain;
using static SellEase.Api.Sales.PurchaseOrderEndpoints;

namespace SellEase.Api.Reports;

/// <summary>
/// The factory order to give the factory: our heading, the factory, dates, and each item with its
/// design, material, colour and quantity, plus the agreed factory cost when the person printing may see
/// it. No customer details or selling prices. Marked when it isn't approved yet or was cancelled.
/// </summary>
public static class PurchaseOrderPdf
{
    public static byte[] Build(BusinessSettings settings, Factory factory, PurchaseOrderDto po)
    {
        string M(decimal amount) => ReportExports.Money(amount, settings.CurrencySymbol);
        var showCost = po.Lines.All(l => l.UnitCost is not null);
        var warning = po.Status switch
        {
            "pendingApproval" => "NOT APPROVED YET: waiting for a Manager",
            "rejected" => "NOT APPROVED: sent back for changes",
            "cancelled" => $"CANCELLED: {po.CancelReason}",
            _ => null,
        };
        return Document.Create(doc => doc.Page(page =>
        {
            page.Size(PageSizes.A4);
            page.Margin(36);
            page.DefaultTextStyle(x => x.FontSize(10));

            page.Header().Row(row =>
            {
                row.RelativeItem().Column(c =>
                {
                    c.Item().Text(settings.BusinessName).FontSize(18).Bold().FontColor(Colors.Green.Darken3);
                    if (settings.Address is not null) c.Item().Text(settings.Address);
                    if (settings.Phone is not null) c.Item().Text(settings.Phone);
                });
                row.ConstantItem(200).AlignRight().Column(c =>
                {
                    c.Item().AlignRight().Text("FACTORY ORDER").FontSize(16).Bold();
                    c.Item().AlignRight().Text(po.Number);
                    c.Item().AlignRight().Text($"Date: {po.OrderDate:d MMM yyyy}");
                    c.Item().AlignRight().Text($"Needed by: {po.ExpectedDate:d MMM yyyy}").Bold();
                    c.Item().AlignRight().Text($"Our ref: {po.SaleOrderNumber}");
                });
            });

            page.Content().PaddingVertical(16).Column(col =>
            {
                col.Item().Text("To").Bold();
                col.Item().Text(factory.Name);
                if (factory.ContactPerson is not null) col.Item().Text(factory.ContactPerson);
                col.Item().Text($"{factory.Phone} · {factory.City}");
                if (warning is not null) col.Item().PaddingTop(6).Text(warning).Bold().FontColor(Colors.Red.Darken2);

                col.Item().PaddingTop(14).Table(table =>
                {
                    table.ColumnsDefinition(c =>
                    {
                        c.RelativeColumn(5);
                        c.RelativeColumn(1);
                        if (showCost)
                        {
                            c.RelativeColumn(2);
                            c.RelativeColumn(2);
                        }
                    });
                    table.Header(h =>
                    {
                        h.Cell().BorderBottom(1).PaddingVertical(4).Text("Item").Bold();
                        h.Cell().BorderBottom(1).PaddingVertical(4).AlignRight().Text("Qty").Bold();
                        if (showCost)
                        {
                            h.Cell().BorderBottom(1).PaddingVertical(4).AlignRight().Text("Cost each").Bold();
                            h.Cell().BorderBottom(1).PaddingVertical(4).AlignRight().Text("Amount").Bold();
                        }
                    });
                    foreach (var l in po.Lines)
                    {
                        var details = string.Join(" · ", new[] { l.DesignCode, l.DesignName, l.MaterialName, l.ColorName }.Where(x => x is not null));
                        table.Cell().PaddingVertical(4).Column(c =>
                        {
                            c.Item().Text(l.ItemName).SemiBold();
                            if (details.Length > 0) c.Item().Text(details).FontSize(9).FontColor(Colors.Grey.Darken1);
                        });
                        table.Cell().PaddingVertical(4).AlignRight().Text(l.Quantity.ToString());
                        if (showCost)
                        {
                            table.Cell().PaddingVertical(4).AlignRight().Text(M(l.UnitCost!.Value));
                            table.Cell().PaddingVertical(4).AlignRight().Text(M(l.TotalCost!.Value));
                        }
                    }
                });

                if (showCost && po.TotalCost is { } total)
                    col.Item().PaddingTop(10).AlignRight().Text($"Total: {M(total)}").Bold();
                if (po.Note is not null)
                {
                    col.Item().PaddingTop(16).Text("Note").Bold();
                    col.Item().Text(po.Note);
                }
                col.Item().PaddingTop(40).Row(r =>
                {
                    r.RelativeItem().Column(c =>
                    {
                        c.Item().Text($"Ordered by: {po.CreatedBy}");
                        if (po.ApprovedBy is not null) c.Item().Text($"Approved by: {po.ApprovedBy}");
                    });
                    r.RelativeItem().AlignRight().Column(c =>
                    {
                        c.Item().PaddingTop(20).Text("______________________________");
                        c.Item().AlignRight().Text("Factory's signature and date").FontSize(9);
                    });
                });
            });

            page.Footer().AlignCenter().Text($"Please quote {po.Number} on your invoice and delivery.").FontSize(9).FontColor(Colors.Grey.Darken1);
        })).GeneratePdf();
    }
}
