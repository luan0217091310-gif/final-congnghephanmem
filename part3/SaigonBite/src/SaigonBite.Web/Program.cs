using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration.Json;
using SaigonBite.Core.Payments;
using SaigonBite.Core.Pricing;
using SaigonBite.Data;
using SaigonBite.Data.Email;
using SaigonBite.Data.Payments;
using SaigonBite.Data.Services;
using SaigonBite.Web.Localization;
using SaigonBite.Web.Authentication;
using SaigonBite.Web.Notifications;

var builder = WebApplication.CreateBuilder(args);

// appsettings.Local.json holds local secrets such as the SMTP app password. It is git-ignored and never published; it is read
// after the appsettings files and before environment variables, so Azure application settings still take precedence.
builder.Configuration.AddJsonFile("appsettings.Local.json", optional: true, reloadOnChange: false);
var configSources = builder.Configuration.Sources;
var localSource = configSources[^1];
configSources.RemoveAt(configSources.Count - 1);
configSources.Insert(configSources.ToList().FindLastIndex(source => source is JsonConfigurationSource) + 1, localSource);

// ---- database: connection string from environment, then appsettings; never hard-coded secrets ----
var connection = Environment.GetEnvironmentVariable("SAIGONBITE_CONNECTION")
                 ?? builder.Configuration.GetConnectionString("Default")
                 ?? DesignTimeFactory.DefaultConnection;
builder.Services.AddDbContext<SaigonBiteDbContext>(o => o.UseSqlServer(connection));

// ---- business layer (framework-free classes in SaigonBite.Core) ----
builder.Services.AddSingleton<PricingEngine>();
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton<IGatewayClient, MockGatewayClient>();
var paypal = builder.Configuration.GetSection("PayPalSandbox");
if (paypal.GetValue<bool>("Enabled"))
{
    var id = paypal["ClientId"];
    var secret = paypal["ClientSecret"];
    var rate = paypal.GetValue<decimal>("VndPerUsd");
    if (string.IsNullOrWhiteSpace(id) || string.IsNullOrWhiteSpace(secret) ||
        rate is < 1 or > 200_000 || decimal.Round(rate, 6) != rate ||
        !Uri.TryCreate(paypal["Origin"], UriKind.Absolute, out var origin) ||
        origin.Scheme != Uri.UriSchemeHttps || origin.UserInfo.Length != 0 || origin.PathAndQuery != "/" ||
        origin.Fragment.Length != 0)
        throw new InvalidOperationException("Configure PayPalSandbox credentials, rate and an HTTPS site origin.");
    builder.Services.AddSingleton(new PayPalCheckoutSettings(rate, origin));
    builder.Services.AddHttpClient("PayPalSandbox", http => http.Timeout = TimeSpan.FromSeconds(12))
        .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false });
    builder.Services.AddScoped(services => new PayPalSandboxClient(
        services.GetRequiredService<IHttpClientFactory>().CreateClient("PayPalSandbox"), id, secret));
}
// NFR2: one registration per payment method. Adding a method = one new class + one line here.
builder.Services.AddSingleton<IPaymentStrategy, MoMoStrategy>();
builder.Services.AddSingleton<IPaymentStrategy, VNPayStrategy>();
builder.Services.AddSingleton<IPaymentStrategy, ApplePayStrategy>();
builder.Services.AddSingleton<IPaymentStrategy, PayPalStrategy>();
builder.Services.AddSingleton<IPaymentStrategy, CODStrategy>();
builder.Services.AddSingleton<PaymentSelector>();

// ---- application services (EF-backed) ----
builder.Services.AddScoped<CatalogService>();
builder.Services.AddScoped<AccountService>();
builder.Services.AddScoped<VoucherService>();
builder.Services.AddScoped<RevenueReportService>();
builder.Services.AddScoped<HubUtilizationReportService>();
builder.Services.AddScoped<HubService>();
builder.Services.AddScoped<DashboardService>();
builder.Services.AddScoped<WeatherSettingsService>();
builder.Services.AddScoped<OrderStateService>();
builder.Services.AddScoped<OrderService>();
builder.Services.AddScoped<PayPalCheckoutService>();
builder.Services.AddScoped<OrderCancellationService>();
builder.Services.AddScoped<KitchenService>();
builder.Services.AddScoped<DeliveryService>();
builder.Services.AddScoped<DeliveryPerformanceReportService>();

// ---- email: SMTP when configured (Smtp__Enabled, Smtp__UserName, Smtp__Password); otherwise the simulated codes stay on screen ----
var smtp = builder.Configuration.GetSection("Smtp").Get<SmtpSettings>() ?? new SmtpSettings();
if (smtp.Enabled && smtp.IsComplete)
{
    builder.Services.AddSingleton(smtp);
    builder.Services.AddSingleton<IEmailSender, SmtpEmailSender>();
    if (smtp.OrderNotifications)
    {
        builder.Services.AddScoped(services => new OrderEmailDispatcher(services.GetRequiredService<SaigonBiteDbContext>(),
            services.GetRequiredService<IEmailSender>(), services.GetRequiredService<TimeProvider>(), smtp));
        builder.Services.AddHostedService<OrderEmailWorker>();
    }
}
else
{
    builder.Services.AddSingleton<IEmailSender, DisabledEmailSender>();
}

// ---- web ----
builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<ITextProvider, TextProvider>();
builder.Services.AddControllersWithViews();
// emit Vietnamese letters as UTF-8 text instead of &#x1ED1; entities (smaller pages, readable source, testable output)
builder.Services.Configure<Microsoft.Extensions.WebEncoders.WebEncoderOptions>(o =>
    o.TextEncoderSettings = new System.Text.Encodings.Web.TextEncoderSettings(System.Text.Unicode.UnicodeRanges.All));
builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
    .AddCookie(o =>
    {
        o.LoginPath = "/Account/Login";
        o.AccessDeniedPath = "/Account/Denied";
        o.Cookie.Name = "sb_auth";
        o.Cookie.HttpOnly = true;
        o.ExpireTimeSpan = TimeSpan.FromHours(8);
        o.SlidingExpiration = true;
        o.EventsType = typeof(AccountCookie);
    });
builder.Services.AddScoped<AccountCookie>();
builder.Services.AddAuthorization();

var app = builder.Build();
if (smtp.Enabled && !smtp.IsComplete)
    app.Logger.LogWarning("Smtp:Enabled is true but Smtp:UserName, Smtp:Password or the sender address is missing. Email is off.");

// ---- create / update the schema and load demo data (development and demo only) ----
if (builder.Configuration.GetValue("Database:AutoMigrate", false))
{
    using var scope = app.Services.CreateScope();
    var db = scope.ServiceProvider.GetRequiredService<SaigonBiteDbContext>();
    await db.Database.MigrateAsync();
    if (builder.Configuration.GetValue("Database:SeedDemoData", false))
        await DbSeeder.SeedAsync(db);
}

if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Home/Error");
    app.UseHsts();
}

app.UseHttpsRedirection();
app.UseStaticFiles();
app.UseRouting();
app.UseAuthentication();
app.UseAuthorization();

app.MapControllerRoute(name: "default", pattern: "{controller=Home}/{action=Index}/{id?}");

app.Run();

public partial class Program { }   // lets integration tests host the app with WebApplicationFactory
