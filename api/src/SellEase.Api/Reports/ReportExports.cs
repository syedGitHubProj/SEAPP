using ClosedXML.Excel;
using Microsoft.EntityFrameworkCore;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;
using SellEase.Api.Data;
using SellEase.Api.Finance;

namespace SellEase.Api.Reports;

/// <summary>A report laid out as a table, ready to save as Excel or PDF.</summary>
public sealed record ReportTable(string Title, string Subtitle, string[] Columns, bool[] IsMoney, List<object?[]> Rows, object?[]? Total = null);

/// <summary>Downloads of the reports: <c>/api/reports/{name}/export?format=xlsx|pdf</c>.</summary>
public static class ReportExports
{
    public static async Task<IResult> ExportAsync(string name, string? format, DateOnly? from, DateOnly? to, DateOnly? date, AppDbContext db, Ledger ledger)
    {
        var settings = await db.Settings.AsNoTracking().SingleAsync();
        string Period(DateOnly a, DateOnly b) => $"{settings.BusinessName} · {a:d MMM yyyy} to {b:d MMM yyyy}";
        ReportTable? table = name switch
        {
            "profit-loss" => ProfitLoss(await ReportEndpoints.ProfitLossAsync(db, from, to), Period),
            "balance-sheet" => BalanceSheet(await ReportEndpoints.BalanceSheetAsync(db, date), settings.BusinessName),
            "sales" => Sales(await ReportEndpoints.SalesAsync(db, from, to), Period),
            "purchases" => Purchases(await ReportEndpoints.PurchasesAsync(db, from, to), Period),
            "receivables" => Receivables(await ReportEndpoints.ReceivablesAsync(db), settings.BusinessName),
            "payables" => Payables(await ReportEndpoints.PayablesAsync(db, ledger), settings.BusinessName),
            "order-profit" => OrderProfit(await ReportEndpoints.OrderProfitAsync(db, from, to), Period),
            "commission" => Commission(await ReportEndpoints.CommissionAsync(db, from, to), Period),
            _ => null,
        };
        if (table is null) return Results.NotFound();
        var file = $"{name}-{DateTime.UtcNow.AddHours(5):yyyy-MM-dd}";
        return format == "pdf"
            ? Results.File(ToPdf(table, settings.CurrencySymbol), "application/pdf", $"{file}.pdf")
            : Results.File(ToExcel(table), "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", $"{file}.xlsx");
    }

    private static ReportTable ProfitLoss(ReportEndpoints.ProfitLossDto r, Func<DateOnly, DateOnly, string> period)
    {
        var rows = new List<object?[]> { new object?[] { "Sales", r.Sales }, new object?[] { "Cost of goods sold", -r.CostOfSales }, new object?[] { "Gross profit", r.GrossProfit } };
        rows.AddRange(r.Expenses.Select(e => new object?[] { e.Name, -e.Amount }));
        rows.Add(["Total operating expenses", -r.TotalExpenses]);
        return new ReportTable("Profit and loss", period(r.From, r.To), ["", "Amount"], [false, true], rows, ["Net operating profit", r.NetOperatingProfit]);
    }

    private static ReportTable BalanceSheet(ReportEndpoints.BalanceSheetDto r, string business)
    {
        var rows = new List<object?[]> { new object?[] { "Assets", null } };
        rows.AddRange(r.Assets.Select(a => new object?[] { "  " + a.Name, a.Amount }));
        rows.Add(["Total assets", r.TotalAssets]);
        rows.Add(["Liabilities", null]);
        rows.AddRange(r.Liabilities.Select(a => new object?[] { "  " + a.Name, a.Amount }));
        rows.Add(["Total liabilities", r.TotalLiabilities]);
        rows.Add(["Equity", null]);
        rows.AddRange(r.Equity.Select(a => new object?[] { "  " + a.Name, a.Amount }));
        return new ReportTable("Balance sheet", $"{business} · on {r.Date:d MMM yyyy}", ["", "Amount"], [false, true], rows,
            ["Total liabilities and equity", r.TotalLiabilities + r.TotalEquity]);
    }

    private static ReportTable Sales(ReportEndpoints.SalesReportDto r, Func<DateOnly, DateOnly, string> period) =>
        new("Sales", $"{period(r.From, r.To)} · delivered sales {r.DeliveredSales:N0} · collected {r.Collections:N0}",
            ["Sale Order", "Date", "Customer", "Salesman", "Status", "Total", "Paid", "Balance"], [false, false, false, false, false, true, true, true],
            r.Orders.Select(o => new object?[] { o.Number, o.OrderDate, o.Customer, o.Salesman, o.Status, o.Total, o.Paid, o.Balance }).ToList(),
            ["Total", null, null, null, null, r.OrdersTotal, r.Orders.Sum(o => o.Paid), r.Orders.Sum(o => o.Balance)]);

    private static ReportTable Purchases(ReportEndpoints.PurchasesReportDto r, Func<DateOnly, DateOnly, string> period) =>
        new("Purchases", $"{period(r.From, r.To)} · goods received {r.ReceivedValue:N0} · paid to factories {r.PaidToFactories:N0}",
            ["Factory order", "Date", "Factory", "Sale Order", "Status", "Cost"], [false, false, false, false, false, true],
            r.Orders.Select(o => new object?[] { o.Number, o.OrderDate, o.Factory, o.SaleOrder, o.Status, o.Cost }).ToList(),
            ["Total", null, null, null, null, r.OrderedTotal]);

    private static ReportTable Receivables(ReportEndpoints.ReceivablesDto r, string business) =>
        new("What customers owe", $"{business} · due now (delivered) {r.DueNow:N0}",
            ["Sale Order", "Customer", "Phone", "Date", "Status", "Total", "Paid", "Balance"], [false, false, false, false, false, true, true, true],
            r.Rows.Select(o => new object?[] { o.Number, o.Customer, o.Phone, o.OrderDate, o.Status, o.Total, o.Paid, o.Balance }).ToList(),
            ["Total", null, null, null, null, null, null, r.Total]);

    private static ReportTable Payables(ReportEndpoints.PayablesDto r, string business) =>
        new("Owed to factories", $"{business} · paid in advance {r.TotalAdvances:N0}",
            ["Factory", "Ordered", "Received", "Paid", "Still owed"], [false, true, true, true, true],
            r.Rows.Select(f => new object?[] { f.Name, f.OrderedCost, f.Received, f.Paid, f.Owed }).ToList(),
            ["Total owed", null, null, null, r.TotalOwed]);

    private static ReportTable OrderProfit(ReportEndpoints.OrderProfitDto r, Func<DateOnly, DateOnly, string> period) =>
        new("Profit per order", $"{period(r.From, r.To)} · orders delivered in these dates",
            ["Sale Order", "Delivered", "Customer", "Sold for", "Factory cost", "Direct expenses", "Profit", "Margin %"], [false, false, false, true, true, true, true, false],
            r.Rows.Select(o => new object?[] { o.Number, o.DeliveredOn, o.Customer, o.Selling, o.FactoryCost, o.DirectExpenses, o.Profit, o.MarginPct }).ToList(),
            ["Total", null, null, r.Selling, r.FactoryCost, r.DirectExpenses, r.Profit, ReportEndpoints.Pct(r.Profit, r.Selling)]);

    private static ReportTable Commission(ReportEndpoints.CommissionReportDto r, Func<DateOnly, DateOnly, string> period)
    {
        var rows = new List<object?[]>();
        foreach (var s in r.Rows)
        {
            var rate = s.Fixed is { } f ? $"{f:N0} per order" : s.Percent is { } p ? $"{p:0.##}%" : null;
            rows.Add([s.Name, rate, s.EarnedInPeriod, s.PaidInPeriod, s.OwedNow]);
            rows.AddRange(s.Orders.Select(o => new object?[] { $"   {o.SaleOrderNumber} · {o.EarnedOn:d MMM yyyy} · outstanding {o.Outstanding:N0}", o.IsFixed ? "fixed" : $"{o.Percent:0.##}%", o.Amount, null, null }));
        }
        return new ReportTable("Salesmen's commission", $"{period(r.From, r.To)} · owed now is whatever the dates",
            ["Salesman / Sale Order", "Commission", "Earned", "Paid", "Owed now"], [false, false, true, true, true], rows,
            ["Total", null, r.EarnedInPeriod, r.PaidInPeriod, r.OwedNow]);
    }

    public static byte[] ToExcel(ReportTable t)
    {
        using var book = new XLWorkbook();
        var sheet = book.Worksheets.Add(t.Title.Length > 31 ? t.Title[..31] : t.Title);
        sheet.Cell(1, 1).Value = t.Title;
        sheet.Cell(1, 1).Style.Font.Bold = true;
        sheet.Cell(1, 1).Style.Font.FontSize = 14;
        sheet.Cell(2, 1).Value = t.Subtitle;
        for (var c = 0; c < t.Columns.Length; c++)
        {
            sheet.Cell(4, c + 1).Value = t.Columns[c];
            sheet.Cell(4, c + 1).Style.Font.Bold = true;
        }
        var row = 5;
        foreach (var values in t.Total is null ? t.Rows : t.Rows.Append(t.Total))
        {
            for (var c = 0; c < values.Length; c++)
            {
                var cell = sheet.Cell(row, c + 1);
                switch (values[c])
                {
                    case decimal d: cell.Value = d; cell.Style.NumberFormat.Format = t.IsMoney[c] ? "#,##0.##" : "0.0"; break;
                    case DateOnly day: cell.Value = day.ToDateTime(TimeOnly.MinValue); cell.Style.DateFormat.Format = "dd-mmm-yyyy"; break;
                    case null: break;
                    default: cell.Value = values[c]!.ToString(); break;
                }
            }
            if (ReferenceEquals(values, t.Total)) sheet.Row(row).Style.Font.Bold = true;
            row++;
        }
        sheet.Columns().AdjustToContents();
        using var stream = new MemoryStream();
        book.SaveAs(stream);
        return stream.ToArray();
    }

    /// <summary>
    /// A PDF to show in the browser (so it can be looked at first), or to save when <paramref name="download"/>.
    /// Nothing is stored: the PDF is made fresh each time.
    /// </summary>
    public static IResult Pdf(HttpContext http, byte[] pdf, string fileName, bool download)
    {
        if (download) return Results.File(pdf, "application/pdf", fileName);
        http.Response.Headers.ContentDisposition = $"inline; filename=\"{fileName}\"";
        return Results.File(pdf, "application/pdf");
    }

    public static string Money(decimal amount, string symbol) =>
        $"{(amount < 0 ? "-" : "")}{symbol} {Math.Abs(amount).ToString(amount == Math.Round(amount) ? "N0" : "N2")}";

    public static byte[] ToPdf(ReportTable t, string symbol)
    {
        string Text(object? v, bool money) => v switch
        {
            decimal d when money => Money(d, symbol),
            decimal d => d.ToString("0.0"),
            DateOnly day => day.ToString("d MMM yyyy"),
            null => "",
            _ => v.ToString() ?? "",
        };
        return Document.Create(doc => doc.Page(page =>
        {
            page.Size(t.Columns.Length > 5 ? PageSizes.A4.Landscape() : PageSizes.A4);
            page.Margin(30);
            page.DefaultTextStyle(x => x.FontSize(9));
            page.Header().Column(c =>
            {
                c.Item().Text(t.Title).FontSize(16).Bold();
                c.Item().Text(t.Subtitle).FontColor(Colors.Grey.Darken1);
            });
            page.Content().PaddingTop(10).Table(table =>
            {
                table.ColumnsDefinition(cols => { for (var i = 0; i < t.Columns.Length; i++) cols.RelativeColumn(i == 0 ? 2 : 1); });
                table.Header(h =>
                {
                    for (var i = 0; i < t.Columns.Length; i++)
                    {
                        var cell = h.Cell().BorderBottom(1).PaddingVertical(4);
                        (t.IsMoney[i] ? cell.AlignRight() : cell).Text(t.Columns[i]).Bold();
                    }
                });
                foreach (var values in t.Total is null ? t.Rows : t.Rows.Append(t.Total))
                {
                    var bold = ReferenceEquals(values, t.Total);
                    for (var i = 0; i < t.Columns.Length; i++)
                    {
                        var cell = table.Cell().BorderBottom(bold ? 0 : 0.5f).BorderColor(Colors.Grey.Lighten2).PaddingVertical(3);
                        var text = (t.IsMoney[i] ? cell.AlignRight() : cell).Text(Text(i < values.Length ? values[i] : null, t.IsMoney[i]));
                        if (bold) text.Bold();
                    }
                }
            });
            page.Footer().AlignRight().Text(x =>
            {
                x.Span("Page ");
                x.CurrentPageNumber();
                x.Span(" of ");
                x.TotalPages();
            });
        })).GeneratePdf();
    }
}
