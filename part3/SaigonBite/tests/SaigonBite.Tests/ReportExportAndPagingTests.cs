using SaigonBite.Core.Catalog;
using SaigonBite.Core.Domain;
using SaigonBite.Core.Reports;
using SaigonBite.Data.Services;

namespace SaigonBite.Tests;

/// <summary>"Export CSV" of the R1 report (UC7, FR32) and the page window of the admin lists (UC2, FR7). Pure code: no database.</summary>
public class ReportExportAndPagingTests
{
    // ---------------------------------------------------------------- CSV writing
    [Fact(DisplayName = "T-190 FR32 a CSV text cell is quoted when it holds a comma, a quote or a line break, and left alone otherwise")]
    public void Csv_Quoting()
    {
        Assert.Equal("Pho Bo", CsvWriter.Text("Pho Bo"));
        Assert.Equal("Phở bò tái", CsvWriter.Text("Phở bò tái"));                 // Vietnamese letters need no escaping
        Assert.Equal("\"Rice, fried\"", CsvWriter.Text("Rice, fried"));
        Assert.Equal("\"say \"\"hi\"\"\"", CsvWriter.Text("say \"hi\""));          // a quote inside is doubled
        Assert.Equal("\"line1\nline2\"", CsvWriter.Text("line1\nline2"));
        Assert.Equal("", CsvWriter.Text(null));
        Assert.Equal("", CsvWriter.Text(""));
    }

    [Fact(DisplayName = "T-191 NFR4 a CSV text cell that starts with = + - or @ is defused so a spreadsheet cannot run it as a formula; numbers are not touched")]
    public void Csv_FormulaInjection()
    {
        Assert.Equal("'=1+1", CsvWriter.Text("=1+1"));
        Assert.Equal("'+84 912", CsvWriter.Text("+84 912"));
        Assert.Equal("'-x", CsvWriter.Text("-x"));
        Assert.Equal("'@SUM(A1)", CsvWriter.Text("@SUM(A1)"));
        Assert.Equal("'\tcmd", CsvWriter.Text("\tcmd"));
        Assert.Equal("\"'=HYPERLINK(\"\"http://x\"\",\"\"y\"\")\"", CsvWriter.Text("=HYPERLINK(\"http://x\",\"y\")"));   // defused, then quoted
        Assert.Equal("a=b", CsvWriter.Text("a=b"));                                // only the FIRST character matters

        // a negative amount (the rounding line can be negative) is a number, not text: it must stay -5000
        Assert.Equal("Rounding,-5000,1234567,12.5,2026-11-28,", CsvWriter.Row("Rounding", -5000m, 1234567m, 12.5m, new DateOnly(2026, 11, 28), null));
    }

    // ---------------------------------------------------------------- the R1 file
    private static RevenueReport SampleReport() => new(
        new DateOnly(2026, 11, 1), new DateOnly(2026, 11, 28), Orders: 3, Total: 600_000m,
        ByCategory: new[]
        {
            new RevenueCategoryRow("Noodles", 2, 300_000m),
            new RevenueCategoryRow("=2+2", 1, 300_000m)                              // a hostile category name must not become a formula
        },
        ByPayment: new[]
        {
            new RevenuePaymentRow(PaymentMethod.MoMo, 2, 450_000m),
            new RevenuePaymentRow(PaymentMethod.Cod, 1, 150_000m)
        },
        ByStatus: new[]
        {
            new RevenueStatusRow(OrderStatus.Delivered, 2, 450_000m),
            new RevenueStatusRow(OrderStatus.Ready, 1, 150_000m)
        },
        Breakdown: new RevenueBreakdown(500_000m, 60_000m, 12_000m, 20_000m, 8_000m),
        ExcludedOrders: 1, ExcludedTotal: 90_000m);

    /// <summary>Rows of one block (title line, header line, rows up to the next blank line) as the last column of each row.</summary>
    private static decimal BlockSum(string csv, string titleKey)
    {
        var lines = csv.Split("\r\n");
        var start = Array.IndexOf(lines, titleKey);
        Assert.True(start >= 0, $"block {titleKey} not found");
        return lines.Skip(start + 2).TakeWhile(l => l.Length > 0)
            .Sum(l => decimal.Parse(l[(l.LastIndexOf(',') + 1)..], System.Globalization.CultureInfo.InvariantCulture));
    }

    [Fact(DisplayName = "T-192 FR32 the CSV file repeats the report: the dates, the totals, and category and payment blocks that both add up to the total")]
    public void Csv_RevenueFile_MatchesTheReport()
    {
        var report = SampleReport();
        var csv = RevenueCsvExporter.Build(report, key => key);                     // identity translator: the key text is the label

        var lines = csv.Split("\r\n");
        Assert.Contains("Reports.From,2026-11-01", lines);
        Assert.Contains("Reports.To,2026-11-28", lines);
        Assert.Contains("Reports.TotalRevenue,600000", lines);                      // whole VND: no symbol, no thousands separator
        Assert.Contains("Reports.KpiExcluded,1,90000", lines);
        Assert.Contains("Noodles,2,300000", lines);
        Assert.Contains("'=2+2,1,300000", lines);                                   // formula defused in the file
        Assert.Contains("Pay.MoMo,2,450000", lines);
        Assert.Contains("Status.Delivered,2,450000", lines);
        Assert.Contains("Reports.Rounding,8000", lines);
        Assert.EndsWith("\r\n", csv);

        // NFR8 inside the file: both blocks add up to the same total, to the VND
        Assert.Equal(600_000m, BlockSum(csv, "Reports.ByCategory"));
        Assert.Equal(600_000m, BlockSum(csv, "Reports.ByPayment"));
        Assert.Equal("revenue-2026-11-01_2026-11-28.csv", RevenueCsvExporter.FileName(report));
    }

    [Fact(DisplayName = "T-193 FR32 an empty report still exports a valid file: the headers and zero totals")]
    public void Csv_EmptyReport()
    {
        var empty = new RevenueReport(new DateOnly(2026, 11, 1), new DateOnly(2026, 11, 1), 0, 0m,
            Array.Empty<RevenueCategoryRow>(), Array.Empty<RevenuePaymentRow>(), Array.Empty<RevenueStatusRow>(),
            new RevenueBreakdown(0, 0, 0, 0, 0), 0, 0m);
        var csv = RevenueCsvExporter.Build(empty, key => key);

        Assert.Contains("Reports.TotalRevenue,0", csv.Split("\r\n"));
        Assert.Equal(0m, BlockSum(csv, "Reports.ByCategory"));
        Assert.Equal(0m, BlockSum(csv, "Reports.ByPayment"));
    }

    // ---------------------------------------------------------------- page window of an admin list
    [Theory(DisplayName = "T-194 FR7 a list of N rows with 10 per page has the right number of pages: 0, 1, 10 give one page; 11 gives two")]
    [InlineData(0, 1)]
    [InlineData(1, 1)]
    [InlineData(10, 1)]
    [InlineData(11, 2)]
    [InlineData(20, 2)]
    [InlineData(21, 3)]
    public void Pages_Count(int rows, int pages)
    {
        var w = PageWindow.For(rows, 1, 10);
        Assert.Equal(pages, w.TotalPages);
        Assert.Equal(rows, w.TotalItems);
    }

    [Theory(DisplayName = "T-195 FR7 a page number that is missing, zero, negative or past the end is pulled back to a real page")]
    [InlineData(null, 1)]
    [InlineData(0, 1)]
    [InlineData(-5, 1)]
    [InlineData(1, 1)]
    [InlineData(3, 3)]
    [InlineData(4, 3)]
    [InlineData(999, 3)]
    public void Pages_Clamp(int? requested, int expected)
    {
        Assert.Equal(expected, PageWindow.For(25, requested, 10).Page);
    }

    [Fact(DisplayName = "T-196 FR7 the last page shows the rest: 25 rows, page 3 is rows 21 to 25; first and last row numbers match what Slice returns")]
    public void Pages_LastPageAndSlice()
    {
        var rows = Enumerable.Range(1, 25).ToList();
        var last = PageWindow.For(rows.Count, 3, 10);
        Assert.Equal(20, last.Skip);
        Assert.Equal(21, last.FirstItem);
        Assert.Equal(25, last.LastItem);
        Assert.False(last.HasNext);
        Assert.True(last.HasPrevious);
        Assert.Equal(new[] { 21, 22, 23, 24, 25 }, last.Slice(rows));

        var first = PageWindow.For(rows.Count, 1, 10);
        Assert.Equal(Enumerable.Range(1, 10), first.Slice(rows));
        Assert.True(first.HasNext);
        Assert.False(first.HasPrevious);

        var none = PageWindow.For(0, 1, 10);
        Assert.Equal(0, none.FirstItem);                      // "0 of 0", never "1 of 0"
        Assert.Equal(0, none.LastItem);
        Assert.Empty(none.Slice(Array.Empty<int>()));
    }

    [Fact(DisplayName = "T-197 FR7 the page links show the current page and two on each side; a page size below one is refused")]
    public void Pages_NumbersAndGuard()
    {
        Assert.Equal(new[] { 1, 2, 3 }, PageWindow.For(25, 1, 10).Numbers());
        Assert.Equal(new[] { 1, 2, 3, 4, 5 }, PageWindow.For(100, 3, 10).Numbers());
        Assert.Equal(new[] { 8, 9, 10 }, PageWindow.For(100, 10, 10).Numbers());
        Assert.Equal(new[] { 1 }, PageWindow.For(0, 1, 10).Numbers());
        Assert.Throws<ArgumentOutOfRangeException>(() => PageWindow.For(10, 1, 0));
    }
}
