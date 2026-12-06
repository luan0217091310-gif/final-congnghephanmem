# SaigonBite (Team G2, Part 3)

Cloud-kitchen delivery platform for Ho Chi Minh City. ASP.NET Core MVC (.NET 8), Entity Framework Core 8 **Code First**,
SQL Server, Bootstrap 5, xUnit. Business rules BR1–BR18 follow the Specification; assumptions A-01…A-13 are in the Ambiguity Log (A-01…A-11 from Part 1, A-12 and A-13 added in Part 2).

## What you need

| Tool | Version | Check with |
|---|---|---|
| .NET SDK | 8.0 or newer | `dotnet --version` |
| SQL Server LocalDB (ships with Visual Studio / SQL Express) or any SQL Server | 2019+ | `sqllocaldb info` |

## Run it

```powershell
cd SaigonBite
dotnet tool restore                      # installs the pinned dotnet-ef tool
$env:ASPNETCORE_ENVIRONMENT = "Development"
dotnet run --project src/SaigonBite.Web  # http://localhost:5100 (profile "http" in launchSettings.json)
```

In **Development** (`Database:AutoMigrate` and `Database:SeedDemoData` are `true` in `appsettings.Development.json`, `false` in `appsettings.json`) the app creates the database `SaigonBite_Dev` on `(localdb)\MSSQLLocalDB`, applies the EF migrations and loads
demo data (3 hubs, 3 brands, 13 dishes, vouchers `GIAM20K` and `SAIGON50`, demo accounts and 4 demo orders). Nothing else to do.

Another server? Set the connection string in an environment variable before starting:

```powershell
$env:SAIGONBITE_CONNECTION = "Server=.\SQLEXPRESS;Database=SaigonBite;Trusted_Connection=True;TrustServerCertificate=True"
```

Prefer to run the SQL yourself? `docs/schema.sql` is the full, idempotent schema script generated from the migrations
(`dotnet ef migrations script --idempotent --project src/SaigonBite.Data`). With `sqlcmd`, pass `-I` so that
QUOTED_IDENTIFIER is on, which the filtered unique indexes need (SSMS turns it on by default):

```powershell
sqlcmd -S "(localdb)\MSSQLLocalDB" -d SaigonBite -I -b -i docs/schema.sql
```

### Demo accounts (password for all: `Passw0rd!`)

Seeded demo accounts accept their **display names**. Customers created through registration sign in via their verified mobile
number or passport. A local customer verifies with the simulated SMS code shown on the verification screen. A tourist
receives the code by email when SMTP is configured (see **Email** below); otherwise the simulated code is shown as well.
**Forgot password?** on the sign-in page resets a customer password the same way.

| Display name | Role | Try |
|---|---|---|
| `admin` | Admin | **Operations overview**, accounts, catalogs, hubs, vouchers, confirmed orders, deliveries, and reports **R1**, **R2** and **R3** |
| `Shipper One`, `Shipper Two` | Shipper | **Deliveries**: pick up, confirm cash, mark delivered / failed |
| `Kitchen D1` | Kitchen Staff (hub D1) | **Kitchen orders** shows orders from District 1 and lets staff confirm, prepare, mark Ready or reject a Placed order with a reason |
| `Local Customer`, `Foreign Tourist` | Customers | browse a hub, place an order, view its history, edit it while Placed or cancel it before Preparing |

The language switch (EN / VI) is in the top bar; the choice is remembered in a cookie.

The customer menu, checkout and tracking follow the finalized Part 2 Figma frames. Menu photos are copied from the
prototype assets and attributed at `/images/menu/credits.txt`. The map uses local Leaflet and OpenStreetMap tiles.
Map tiles need internet access and the checkout also accepts manual coordinates. Older orders without stored pins retain their delivery address.
Fresh databases seed dishes and photos from the prototype and the original Green Bowl demo catalog.
The seed retains Pho Express, Banh Mi Corner and Green Bowl. It uses Cơm Tấm Cô Ba and Trà & Cà Phê Sài Gòn for
the matching prototype dishes. No photos are assigned to the Green Bowl examples without matching assets.
The menu hides unavailable dishes under BR12. The new migration backfills presentation details for known catalog rows
while preserving their prices, brands, hub assignments and saved orders.
Admin can edit EN and VI descriptions, an optional English label and a photo from the local library. Order lines retain
the two names at placement for customer tracking and the kitchen. R1 reports category totals.

For a local checkout demo, choose District 1 Hub, add several portions, and enter a delivery address and pin
`10.802978, 106.7036` (3.20 km from the seeded hub). Use **Calculate total**, choose a method, then place the order.
Use **Simulate an online payment decline** to demonstrate payment retry on the same order. While the order is Placed,
edit the quantity to show the original price conditions and the refund and recharge entries. The current payment adapter is simulated.

For R2, use the default period to see seeded confirmations and preparation times on a fresh demo database.
Choose a period before the demo orders to show zero confirmations and N/A preparation time while retaining current load.
R2 counts distinct orders by first confirmation, measures the interval to first Ready, and counts orders with Quiet Kitchen by placement date (A-05).
The link between R1 and R2 preserves the selected dates. Existing orders with no recorded events contribute only to the metrics supported by their stored data.
Both reports export the selected period to UTF-8 CSV. R2 retains the current load even for a historical period with no orders.
The edit screen lists originally ordered dishes that are no longer available. Saving an edit applies BR12 to the updated list and prices the remaining dishes with the placement snapshot.

## Azure deployment

A demo copy runs at https://saigonbite-g2-aee1.azurewebsites.net (Azure App Service on Linux with an Azure SQL Database). The site needs three application settings
and no code change:

| Setting | Value |
|---|---|
| `SAIGONBITE_CONNECTION` | the Azure SQL connection string |
| `Database__AutoMigrate` | `true` (creates the schema at first start) |
| `Database__SeedDemoData` | `true` (loads the demo data, skipped when data exists) |

To send real emails, add these application settings as well (Azure portal → the App Service → **Settings → Environment
variables → App settings**). Never commit the password; the app reads it from the environment:

| Setting | Value |
|---|---|
| `Smtp__Enabled` | `true` |
| `Smtp__UserName` | the Gmail address that sends the mail |
| `Smtp__Password` | its 16-character Google **app password** (spaces are ignored) |
| `Smtp__PublicUrl` | `https://saigonbite-g2-aee1.azurewebsites.net` (order emails link to the order) |

`Smtp__Host` (`smtp.gmail.com`), `Smtp__Port` (`587`), `Smtp__FromName` (`SaigonBite`) and `Smtp__OrderNotifications`
(`true`) have defaults. The new table of this release (`PasswordResetChallenges`) is created by the automatic migration at
start-up, so no manual SQL is needed.

Publish with `dotnet publish src/SaigonBite.Web -c Release -o publish`, zip the contents of `publish` and deploy the zip.
Azure no longer offers the .NET 8 runtime for new Linux apps, so the app runs on the .NET 10 runtime with
`DOTNET_ROLL_FORWARD=Major`. The demo accounts above work on the site, so share its address only for marking.

## Email (SMTP), forgot password and order emails

Email is off unless `Smtp:Enabled` is `true` and a user name, password and valid sender are set; without it every code stays
simulated on screen, as the Specification describes. For a local run, put the settings in
`src/SaigonBite.Web/appsettings.Local.json`. Git ignores that file and `dotnet publish` never copies it:

```json
{ "Smtp": { "Enabled": true, "UserName": "sender@gmail.com", "Password": "abcd efgh ijkl mnop",
            "PublicUrl": "http://localhost:5100" } }
```

With SMTP on:

- **Tourist registration** emails the six-digit code to the address being registered (`Verify` shows only the masked address).
  Addresses on reserved demo domains (`example.com`, `*.test`, ...) never receive mail and keep the on-screen code, so the
  seeded accounts and the browser tests work unchanged. If sending fails, the page says so and shows the code.
- **Forgot password** (`/Account/ForgotPassword`): a local customer enters the mobile number and receives a simulated SMS code;
  a tourist enters the passport number or email and receives the code by email. The code is hashed, expires after 10 minutes,
  allows 5 attempts and cannot be re-requested within a minute. A reset ends every signed-in session of the account. Staff
  passwords are reset by an Admin under **Accounts**.
- **Order emails** for tourists: "received" when an order is placed, then Confirmed, Out for Delivery, Delivered, Cancelled
  (with the reason and refund note) and Failed. A background worker reads new orders and the append-only status history every
  15 seconds (an outbox), so the order, payment and state services are unchanged and an SMTP failure can never undo an order.
  A message that fails three runs in a row is skipped. Local customers register without an email, so they get no order email.

## R3 On-time delivery report

**Reports → On-time delivery (R3)** is the optional third report of Specification 2.F. For a date range (Vietnam time, by the
date an order became Delivered or Failed) it shows, for the whole network, per hub and per shipper: delivered orders, on-time
orders and rate, failed deliveries and rate, the average time from placement to Delivered and the average ride time
(Out for Delivery → Delivered). **A-14:** an order is on time when it is Delivered no later than the target number of minutes
after placement; the target defaults to 45 and the Admin may choose 10 to 180. The report exports CSV like R1 and R2.

## Tests

```powershell
dotnet test SaigonBite.sln --logger "trx;LogFileName=results.trx" --results-directory TestResults
```

Pure unit tests need nothing. Integration tests create a **throw-away database** on LocalDB (set `SAIGONBITE_TEST_SERVER` to use another
server, or `SAIGONBITE_TEST_CONNECTION` to a connection string without a database for SQL authentication, for example a Docker
SQL Server: `Server=localhost,1433;User Id=sa;Password=...;TrustServerCertificate=True`), run the real migrations on it and drop it afterwards, so they also test the unique indexes, row versions and CHECK constraints.
The workbook generator uses the test IDs in `results.trx` and `browser-results.json` to populate the results.

Run the browser workflows against a separate local Development database with the demo seed enabled.

```powershell
python -m pip install -r tests/browser-requirements.txt
python -m playwright install chromium
$env:SAIGONBITE_BROWSER_BASE = "http://127.0.0.1:5100"
$env:SAIGONBITE_BROWSER_RESULTS = "TestResults/browser-results.json"
python -X utf8 tests/browser_workflows.py | Tee-Object -FilePath TestResults/browser-run.log
```

The browser suite creates demo accounts and orders. It checks registration, checkout, delivery, the reports,
dashboard filters, localization and responsiveness at 360, 768 and 1366 px.

## Code map

```
src/SaigonBite.Core      pure business layer, no EF and no ASP.NET reference
  Pricing/               PricingEngine (BR1-BR12), VoucherRules (BR9)
  Payments/              IPaymentStrategy + one class per method, PaymentSelector (BR13, BR14, NFR2)
  Orders/                OrderStateMachine: the 8 legal transitions (BR15, BR16)
  Catalog/, Reports/     input rules for UC2 / UC4, RevenueAllocator (R1, A-04)
src/SaigonBite.Data      EF Core model, migrations, seeder, application services
  Services/              OrderService (UC1), CatalogService (UC2), HubService (UC3), VoucherService (UC4),
                         DeliveryService (UC6), OrderStateService (shared), RevenueReportService (UC7),
                         HubUtilizationReportService (UC8), DeliveryPerformanceReportService (R3),
                         AccountService (UC5, with AccountService.PasswordReset)
  Email/                 IEmailSender, SmtpEmailSender, OrderEmailDispatcher (order email outbox)
src/SaigonBite.Web       MVC controllers (thin), Razor views, EN/VI texts
  Notifications/         OrderEmailWorker (runs the dispatcher), CodeEmails (verification and reset codes)
tests/SaigonBite.Tests   xUnit: unit + LocalDB integration tests
```

## Status by use case

| UC | Owner | State |
|---|---|---|
| UC1 Orders | 524H0167 | built: place, pay and retry with the simulated gateway, view history, edit from the saved conditions or cancel with refund (T-205–T-211) |
| UC2 Menu & Brands | 524H0050 | built: CRUD, soft delete, stale-edit protection, customer menu per hub |
| UC4 Vouchers | 524H0050 | built: CRUD, code lookup for checkout, DB constraints |
| UC6 Deliveries | 524H0050 | built: assign shipper (A-01), pick up, confirm COD cash, delivered / failed with refund (A-02) |
| UC7 Revenue report R1 | 524H0050 | built: date range, by category and by payment, reconciles to 0 VND (NFR8) |
| UC8 Hub utilization R2 | 524H0155 | built: Vietnam-date filtering, order history and preparation times, live capacity and Quiet Kitchen count (A-05, T-198) |
| Pricing, payment strategies, order state machine | shared (524H0167) | wired into checkout and order handling |
| UC3 Hub management | 524H0155 | built: capacity and live load, operating brands, deactivate and reactivate, stale edit protection (FR5, T-199–T-201) |
| Heavy rain (Admin) | 524H0155 | global surcharge switch under **Hubs and capacity**; checkout saves the flag and amount, and edits preserve the saved condition (FR17, T-202, T-206, T-209) |
| Kitchen order workflow | 524H0155 | built: assigned hub access, eligible payment check, Placed → Confirmed → Preparing → Ready, audit history (FR29, T-203–T-204) |
| UC5 Accounts | 524H0155 | built: local and tourist registration (tourist code by email over SMTP, simulated otherwise), forgot password, profile, staff administration and session revocation (T-212–T-215, T-218–T-219, T-245–T-248, T-255) |
| Email notifications | team | built: SMTP sender, tourist order emails through an outbox worker (T-249–T-251) |
| R3 On-time delivery (optional) | team | built: per hub and per shipper, target 10–180 min (A-14), CSV export (T-252, T-253, T-256) |
| Interactive admin dashboard | 524H0050 | built: ICT day and hub filters, 8 km coverage map, preparation and revenue KPIs, hourly counts, live load and recent orders (T-216, T-221) |

### Catalog price version in the implementation

Part 2 models an immutable catalog version and price rows in its ERD. The implementation stores a version timestamp on
`PriceSnapshot.MenuVersionUtc` and a price timeline in `MenuItemPrice`. This avoids duplicating every unchanged menu item at each catalog edit.
For a newly added dish, checkout editing selects the latest price at or before the snapshot timestamp.
The checkout accepts a delivery pin as coordinates and calculates the straight-line distance in the service to 0.01 km.
The checkout migration preserves fractional components until the final BR11 rounding and links each refund to its original charge.

### PayPal Sandbox checkout

Checkout uses simulated payments by default. To enable the tourist PayPal Sandbox flow, set
`PayPalSandbox__Enabled=true`, `PayPalSandbox__ClientId`, `PayPalSandbox__ClientSecret`, `PayPalSandbox__VndPerUsd`
and `PayPalSandbox__Origin` in the running environment. The origin is the HTTPS origin of this app.
The application stores the approval attempt and locked USD amount, verifies the capture on return, and reconciles the original
capture for cancellation or failed delivery. Tests T-222–T-225 use HTTP fixtures, and T-227 also uses SQL Server.
T-232 completed a capture and linked refund through the PayPal Sandbox API on 29 November 2026. See
`TestResults/paypal-sandbox-run.json` and the capture and refund screenshots for the run evidence.
Price-changing edits on already captured Sandbox orders are pending a refund and reapproval flow.

For a local Sandbox rehearsal, create a REST app in the PayPal Developer Dashboard under **Sandbox → Apps & Credentials**.
Find the **Business** seller and the **Personal** buyer under **Testing Tools → Sandbox Accounts**. Run the commands below
from this solution directory in a private PowerShell window. Use the rate agreed by the team for the rehearsal.

```powershell
dotnet dev-certs https --trust
$env:PayPalSandbox__Enabled = 'true'
$env:PayPalSandbox__Origin = 'https://localhost:7168'
$env:PayPalSandbox__VndPerUsd = Read-Host 'Agreed VND per USD (decimal point if needed)'
$env:PayPalSandbox__ClientId = Read-Host 'Sandbox app Client ID'
$sandboxSecret = Read-Host 'Sandbox app Client Secret' -AsSecureString
$env:PayPalSandbox__ClientSecret = [pscredential]::new('sandbox', $sandboxSecret).GetNetworkCredential().Password
try {
    dotnet run --project src/SaigonBite.Web --launch-profile https
} finally {
    Remove-Item Env:PayPalSandbox__ClientSecret
    Remove-Variable sandboxSecret
}
```

Open `https://localhost:7168`, sign in as the Foreign Tourist demo account and place a PayPal order.
Approve it as the Sandbox Personal buyer and use the app's return page to confirm the payment.
Record the completed order and capture in the app and the Sandbox dashboard, with credentials excluded from the evidence.

Protocol references are [PayPal Orders v2](https://developer.paypal.com/api/orders/v2) and
[PayPal Payments v2 refunds](https://developer.paypal.com/api/payments/v2/captures-refund).
