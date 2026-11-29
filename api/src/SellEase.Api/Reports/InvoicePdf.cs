using QuestPDF.Fluent;
using QuestPDF.Helpers;
using SellEase.Api.Domain;
using static SellEase.Api.Sales.SaleOrderEndpoints;

namespace SellEase.Api.Reports;

/// <summary>
/// The customer's invoice for a Sale Order: the business heading, the customer, each item at its
/// agreed price, what has been paid and what is left. No catalogue prices or factory costs. No tax.
/// </summary>
public static class InvoicePdf
{
    public static byte[] Build(BusinessSettings settings, SaleOrderDto o)
    {
        string M(decimal amount) => ReportExports.Money(amount, settings.CurrencySymbol);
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
                row.ConstantItem(180).AlignRight().Column(c =>
                {
                    c.Item().AlignRight().Text("INVOICE").FontSize(16).Bold();
                    c.Item().AlignRight().Text(o.Number);
                    c.Item().AlignRight().Text($"Date: {o.OrderDate:d MMM yyyy}");
                    c.Item().AlignRight().Text($"Delivery: {o.DeliveryDate:d MMM yyyy}");
                });
            });

            page.Content().PaddingVertical(16).Column(col =>
            {
                col.Item().Text("Bill to").Bold();
                col.Item().Text(o.CustomerName);
                col.Item().Text(o.CustomerPhone);
                if (o.CustomerAddress is not null) col.Item().Text(o.CustomerAddress);
                col.Item().PaddingTop(4).Text($"Salesman: {o.SalesmanName}").FontColor(Colors.Grey.Darken1);
                if (o.Status == "cancelled") col.Item().PaddingTop(4).Text($"CANCELLED: {o.CancelReason}").Bold().FontColor(Colors.Red.Darken2);

                col.Item().PaddingTop(14).Table(table =>
                {
                    table.ColumnsDefinition(c =>
                    {
                        c.RelativeColumn(5);
                        c.RelativeColumn(1);
                        c.RelativeColumn(2);
                        c.RelativeColumn(2);
                    });
                    table.Header(h =>
                    {
                        h.Cell().BorderBottom(1).PaddingVertical(4).Text("Item").Bold();
                        h.Cell().BorderBottom(1).PaddingVertical(4).AlignRight().Text("Qty").Bold();
                        h.Cell().BorderBottom(1).PaddingVertical(4).AlignRight().Text("Price each").Bold();
                        h.Cell().BorderBottom(1).PaddingVertical(4).AlignRight().Text("Amount").Bold();
                    });
                    foreach (var group in o.Lines.OrderBy(l => l.LineNo).GroupBy(l => l.Group))
                    {
                        var first = group.First();
                        if (first.DesignName is not null)
                        {
                            var options = string.Join(" · ", new[] { first.DesignCode, first.MaterialName, first.ColorName }.Where(x => x is not null));
                            table.Cell().ColumnSpan(4).PaddingTop(6).Text(t =>
                            {
                                t.Span(first.DesignName).SemiBold();
                                if (options.Length > 0) t.Span($"  {options}").FontColor(Colors.Grey.Darken1);
                            });
                        }
                        foreach (var l in group)
                        {
                            table.Cell().PaddingVertical(2).PaddingLeft(first.DesignName is null ? 0 : 10).Text(l.ItemName);
                            table.Cell().PaddingVertical(2).AlignRight().Text(l.Quantity.ToString());
                            table.Cell().PaddingVertical(2).AlignRight().Text(M(l.AgreedUnitPrice));
                            table.Cell().PaddingVertical(2).AlignRight().Text(M(l.Total));
                        }
                    }
                });

                col.Item().PaddingTop(12).AlignRight().Width(240).Column(t =>
                {
                    void Line(string label, string value, bool bold = false)
                    {
                        t.Item().Row(r =>
                        {
                            var left = r.RelativeItem().Text(label);
                            var right = r.RelativeItem().AlignRight().Text(value);
                            if (bold) { left.Bold(); right.Bold(); }
                        });
                    }
                    Line("Total", M(o.Total), bold: true);
                    Line("Paid", M(o.Paid));
                    Line("Balance due", M(o.Balance), bold: true);
                });

                var money = o.Payments.Where(p => p.Kind != "reversal" && !p.IsReversed).ToList();
                if (money.Count > 0)
                {
                    col.Item().PaddingTop(16).Text("Payments").Bold();
                    foreach (var p in money)
                        col.Item().Text($"{p.At.ToOffset(Common.BusinessTime.Offset):d MMM yyyy}  {p.Number}  {(p.Kind == "refund" ? "Refund" : "Payment")} ({p.Method})  {M(p.Direction * p.Amount)}");
                }
            });

            page.Footer().Column(c =>
            {
                if (settings.InvoiceFooter is not null) c.Item().AlignCenter().Text(settings.InvoiceFooter).FontSize(9).Italic();
                c.Item().AlignCenter().Text("Thank you for your business.").FontSize(9).FontColor(Colors.Grey.Darken1);
            });
        })).GeneratePdf();
    }
}
