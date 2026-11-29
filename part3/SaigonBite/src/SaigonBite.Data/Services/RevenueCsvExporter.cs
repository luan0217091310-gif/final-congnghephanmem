using SaigonBite.Core.Reports;

namespace SaigonBite.Data.Services;

/// <summary>
/// "Export CSV" of the R1 revenue report (UC7, FR32). It writes exactly the numbers the screen shows, so the file and the page never
/// disagree (NFR8 holds in the file too: the category block and the payment block both add up to the total).
/// <paramref name="text"/> turns a text key ("Reports.ByCategory", "Pay.MoMo", "Status.Delivered") into the reader's language;
/// the web layer passes its translator and a test passes a plain function. Money is a whole VND amount with no symbol or separator,
/// so a spreadsheet reads it as a number.
/// </summary>
public static class RevenueCsvExporter
{
    public static string Build(RevenueReport report, Func<string, string> text)
    {
        var lines = new List<string>
        {
            CsvWriter.Row(text("Reports.Revenue.Title")),
            CsvWriter.Row(text("Reports.From"), report.From),
            CsvWriter.Row(text("Reports.To"), report.To),
            CsvWriter.Row(text("Reports.KpiOrders"), report.Orders),
            CsvWriter.Row(text("Reports.TotalRevenue"), report.Total),
            CsvWriter.Row(text("Reports.KpiExcluded"), report.ExcludedOrders, report.ExcludedTotal),
            "",
            CsvWriter.Row(text("Reports.ByCategory")),
            CsvWriter.Row(text("Common.Category"), text("Reports.Orders"), Money(text, "Reports.Revenue"))
        };
        lines.AddRange(report.ByCategory.Select(c =>
            CsvWriter.Row(c.Category.Length == 0 ? text("Reports.Uncategorised") : c.Category, c.Orders, c.Revenue)));

        lines.Add("");
        lines.Add(CsvWriter.Row(text("Reports.ByPayment")));
        lines.Add(CsvWriter.Row(text("Delivery.Payment"), text("Reports.Orders"), Money(text, "Reports.Revenue")));
        lines.AddRange(report.ByPayment.Select(p => CsvWriter.Row(text("Pay." + p.Method), p.Orders, p.Revenue)));

        lines.Add("");
        lines.Add(CsvWriter.Row(text("Reports.ByStatus")));
        lines.Add(CsvWriter.Row(text("Common.Status"), text("Reports.Orders"), Money(text, "Reports.Revenue")));
        lines.AddRange(report.ByStatus.Select(s => CsvWriter.Row(text("Status." + s.Status), s.Orders, s.Revenue)));

        var b = report.Breakdown;
        lines.Add("");
        lines.Add(CsvWriter.Row(text("Reports.Breakdown")));
        lines.Add(CsvWriter.Row(text("Reports.Food"), b.FoodAfterDiscounts));
        lines.Add(CsvWriter.Row(text("Reports.Delivery"), b.DeliveryFees));
        lines.Add(CsvWriter.Row(text("Reports.Rush"), b.RushSurcharges));
        lines.Add(CsvWriter.Row(text("Reports.Rain"), b.RainSurcharges));
        lines.Add(CsvWriter.Row(text("Reports.Rounding"), b.Rounding));
        lines.Add(CsvWriter.Row(text("Reports.TotalRevenue"), report.Total));

        return string.Join(CsvWriter.NewLine, lines) + CsvWriter.NewLine;
    }

    private static string Money(Func<string, string> text, string key) => text(key) + " (VND)";

    /// <summary>File name such as revenue-2026-11-01_2026-11-28.csv (ASCII, so every browser and file system accepts it).</summary>
    public static string FileName(RevenueReport report) => $"revenue-{report.From:yyyy-MM-dd}_{report.To:yyyy-MM-dd}.csv";
}
