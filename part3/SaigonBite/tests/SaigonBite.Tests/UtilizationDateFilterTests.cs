using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using SaigonBite.Web.Controllers;
using SaigonBite.Web.Localization;
using SaigonBite.Web.Models;

namespace SaigonBite.Tests;

public class UtilizationDateFilterTests
{
    [Theory]
    [InlineData(null, "2026-11-29", "From")]
    [InlineData("2026-11-01", null, "To")]
    [InlineData("2026-02-29", "2026-03-01", "From")]
    public async Task InvalidFilterPreservesInputAndIdentifiesTheField(string? from, string? to, string field)
    {
        var text = new TextProvider(new HttpContextAccessor());
        var controller = new ReportsController(null!, null!, null!, text);
        var view = Assert.IsType<ViewResult>(await controller.Utilization(from, to, default));
        var model = Assert.IsType<UtilizationViewModel>(view.Model);
        Assert.Equal(from ?? "", model.From);
        Assert.Equal(to ?? "", model.To);
        Assert.Null(model.Report);
        Assert.Single(controller.ModelState[field]!.Errors);
    }

    [Theory]
    [InlineData("29/11/2026", "2026-11-29")]
    [InlineData("2026-11-01", "2026-11-31")]
    public async Task InvalidExportReturnsToTheUtilizationScreen(string from, string to)
    {
        var controller = new ReportsController(null!, null!, null!, new TextProvider(new HttpContextAccessor()));
        var response = await controller.UtilizationCsv(from, to, default);
        var redirect = Assert.IsType<RedirectToActionResult>(response);
        Assert.Equal(nameof(ReportsController.Utilization), redirect.ActionName);
    }
}
