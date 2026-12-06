using System.Globalization;
using System.Text;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SaigonBite.Core.Pricing;
using SaigonBite.Core.Reports;
using SaigonBite.Data.Services;
using SaigonBite.Web.Localization;
using SaigonBite.Web.Models;

namespace SaigonBite.Web.Controllers;

[Authorize(Roles = "Admin")]
public class ReportsController(RevenueReportService revenue, HubUtilizationReportService utilization,
    DeliveryPerformanceReportService delivery, ITextProvider text)
    : AppController(text)
{
    private const string DateFormat = "yyyy-MM-dd";

    public async Task<IActionResult> Revenue(string? from, string? to)
    {
        var today = DateOnly.FromDateTime(DateTimeOffset.UtcNow.ToOffset(PricingEngine.VietnamOffset).DateTime);
        var vm = new RevenueViewModel();

        // first visit (no query string): the last 30 days, including today
        var firstVisit = from is null && to is null;
        var fromOk = TryParse(firstVisit ? today.AddDays(-29).ToString(DateFormat) : from, out var fromDate);
        var toOk = TryParse(firstVisit ? today.ToString(DateFormat) : to, out var toDate);
        vm.From = from ?? (firstVisit ? today.AddDays(-29).ToString(DateFormat) : "");
        vm.To = to ?? (firstVisit ? today.ToString(DateFormat) : "");

        if (!fromOk) ModelState.AddModelError("From", Text["Error.DateOnlyInvalid"]);
        if (!toOk) ModelState.AddModelError("To", Text["Error.DateOnlyInvalid"]);
        if (!fromOk || !toOk) return View(vm);

        var result = await revenue.GetAsync(fromDate, toDate);
        if (!result.Success) { AddErrors(result.Errors); return View(vm); }

        vm.Report = result.Value;
        return View(vm);
    }

    public async Task<IActionResult> Utilization(string? from, string? to, CancellationToken ct)
    {
        var today = DateOnly.FromDateTime(DateTimeOffset.UtcNow.ToOffset(PricingEngine.VietnamOffset).DateTime);
        if (from is null && to is null)
        {
            from = today.AddDays(-29).ToString(DateFormat, CultureInfo.InvariantCulture);
            to = today.ToString(DateFormat, CultureInfo.InvariantCulture);
        }

        var vm = new UtilizationViewModel(from ?? "", to ?? "");
        var fromOk = TryParse(from, out var fromDate);
        var toOk = TryParse(to, out var toDate);
        if (!fromOk) ModelState.AddModelError("From", Text["Error.DateOnlyInvalid"]);
        if (!toOk) ModelState.AddModelError("To", Text["Error.DateOnlyInvalid"]);
        if (!fromOk || !toOk) return View(vm);

        var result = await utilization.GetAsync(fromDate, toDate, ct);
        if (!result.Success) AddErrors(result.Errors);
        return View(vm with { Report = result.Value });
    }

    /// <summary>
    /// "Export CSV": the same numbers as the screen, from the same service call, in the language the Admin is reading.
    /// The file starts with a UTF-8 byte-order mark so Excel shows Vietnamese letters correctly.
    /// </summary>
    public async Task<IActionResult> RevenueCsv(string? from, string? to)
    {
        if (!TryParse(from, out var fromDate) || !TryParse(to, out var toDate))
            return RedirectToAction(nameof(Revenue));

        var result = await revenue.GetAsync(fromDate, toDate);
        if (!result.Success) return RedirectToAction(nameof(Revenue), new { from, to });

        var csv = RevenueCsvExporter.Build(result.Value!, key => Text[key]);
        return DownloadCsv(csv, RevenueCsvExporter.FileName(result.Value!));
    }

    [HttpGet]
    public async Task<IActionResult> UtilizationCsv(string? from, string? to, CancellationToken ct)
    {
        if (!TryParse(from, out var fromDate) || !TryParse(to, out var toDate))
            return RedirectToAction(nameof(Utilization));

        var result = await utilization.GetAsync(fromDate, toDate, ct);
        if (!result.Success) return RedirectToAction(nameof(Utilization), new { from, to });

        var rows = new List<string>
        {
            CsvWriter.Row(Text["Nav.UtilizationReport"]),
            CsvWriter.Row(Text["Reports.From"], fromDate),
            CsvWriter.Row(Text["Reports.To"], toDate),
            CsvWriter.Row(Text["Dashboard.Hub"], Text["Reports.Utilization.Handled"], Text["Reports.Utilization.Preparation"],
                Text["Reports.Utilization.CurrentLoad"], Text["Reports.Utilization.Discounts"])
        };
        rows.AddRange(result.Value!.Hubs.Select(hub => CsvWriter.Row(hub.Name, hub.OrdersHandled,
            hub.AveragePreparationMinutes is double minutes ? (object)Math.Round((decimal)minutes, 1) : Text["Reports.Utilization.NoSample"],
            (hub.CurrentLoad * 100).ToString("0.0'%'", CultureInfo.InvariantCulture), hub.QuietKitchenOrders)));
        return DownloadCsv(string.Join(CsvWriter.NewLine, rows) + CsvWriter.NewLine,
            FormattableString.Invariant($"R2-{fromDate:yyyy-MM-dd}-{toDate:yyyy-MM-dd}.csv"));
    }

    /// <summary>R3 On-time Delivery (optional third report, Specification 2.F; assumption A-14).</summary>
    public async Task<IActionResult> Delivery(string? from, string? to, int? target, CancellationToken ct)
    {
        var today = DateOnly.FromDateTime(DateTimeOffset.UtcNow.ToOffset(PricingEngine.VietnamOffset).DateTime);
        if (from is null && to is null)
        {
            from = today.AddDays(-29).ToString(DateFormat, CultureInfo.InvariantCulture);
            to = today.ToString(DateFormat, CultureInfo.InvariantCulture);
        }

        var minutes = target ?? DeliveryPerformanceReportService.DefaultTargetMinutes;
        var vm = new DeliveryReportViewModel(from ?? "", to ?? "", minutes);
        var fromOk = TryParse(from, out var fromDate);
        var toOk = TryParse(to, out var toDate);
        if (!fromOk) ModelState.AddModelError("From", Text["Error.DateOnlyInvalid"]);
        if (!toOk) ModelState.AddModelError("To", Text["Error.DateOnlyInvalid"]);
        if (!fromOk || !toOk) return View(vm);

        var result = await delivery.GetAsync(fromDate, toDate, minutes, ct);
        if (!result.Success) AddErrors(result.Errors);
        return View(vm with { Report = result.Value });
    }

    [HttpGet]
    public async Task<IActionResult> DeliveryCsv(string? from, string? to, int? target, CancellationToken ct)
    {
        if (!TryParse(from, out var fromDate) || !TryParse(to, out var toDate))
            return RedirectToAction(nameof(Delivery));

        var result = await delivery.GetAsync(fromDate, toDate, target ?? DeliveryPerformanceReportService.DefaultTargetMinutes, ct);
        if (!result.Success) return RedirectToAction(nameof(Delivery), new { from, to, target });

        var report = result.Value!;
        object Minutes(double? value) => value is double m ? Math.Round((decimal)m, 1) : Text["Reports.Utilization.NoSample"];
        object Rate(decimal? value) => value is decimal r ? (r * 100).ToString("0.0'%'", CultureInfo.InvariantCulture) : Text["Reports.Utilization.NoSample"];
        string Row(string group, DeliveryPerformanceRow row) => CsvWriter.Row(group, row.Name, row.Delivered, row.OnTime, row.Late,
            Rate(row.OnTimeRate), row.Failed, Rate(row.FailureRate), Minutes(row.AverageDeliveryMinutes), Minutes(row.AverageRideMinutes));

        var rows = new List<string>
        {
            CsvWriter.Row(Text["Nav.DeliveryReport"]),
            CsvWriter.Row(Text["Reports.From"], fromDate),
            CsvWriter.Row(Text["Reports.To"], toDate),
            CsvWriter.Row(Text["Reports.Delivery.Target"], report.TargetMinutes),
            CsvWriter.Row(Text["Reports.Delivery.Group"], Text["Reports.Delivery.Name"], Text["Reports.Delivery.Delivered"],
                Text["Reports.Delivery.OnTime"], Text["Reports.Delivery.Late"], Text["Reports.Delivery.OnTimeRate"],
                Text["Reports.Delivery.Failed"], Text["Reports.Delivery.FailureRate"], Text["Reports.Delivery.AverageTotal"],
                Text["Reports.Delivery.AverageRide"]),
            Row(Text["Reports.Delivery.Total"], report.Total with { Name = Text["Reports.Delivery.Total"] })
        };
        rows.AddRange(report.Hubs.Select(hub => Row(Text["Dashboard.Hub"], hub)));
        rows.AddRange(report.Shippers.Select(shipper => Row(Text["Reports.Delivery.Shipper"], shipper)));
        return DownloadCsv(string.Join(CsvWriter.NewLine, rows) + CsvWriter.NewLine,
            FormattableString.Invariant($"R3-{fromDate:yyyy-MM-dd}-{toDate:yyyy-MM-dd}.csv"));
    }

    private FileContentResult DownloadCsv(string csv, string fileName)
    {
        var bytes = Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(csv)).ToArray();
        return File(bytes, "text/csv; charset=utf-8", fileName);
    }

    private static bool TryParse(string? text, out DateOnly date) =>
        DateOnly.TryParseExact(text, DateFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out date);
}
