SAIGONBITE | PART 3 IMPLEMENTATION AND TESTING | TEAM G2
Introduction to Software Engineering, Semester 1, 2026–27

REPOSITORY AND DEPLOYMENT
GitHub  https://github.com/luan0217091310-gif/final-congnghephanmem
Release tag  Pending on the team repository
Public deployment  Pending
Local demo  http://localhost:5100

LOCAL SETUP
1. Install the .NET 8 SDK and SQL Server LocalDB or SQL Server.
2. Extract TeamG2_Part3_Source.zip. Open PowerShell in its SaigonBite directory.
3. Run:
     dotnet tool restore
     dotnet restore SaigonBite.sln
     dotnet run --project src/SaigonBite.Web
4. Open http://localhost:5100. The http launch profile starts Development,
   applies EF migrations and seeds the database SaigonBite_Dev in LocalDB.
   For another instance, set SAIGONBITE_CONNECTION before starting.
   docs/schema.sql is the idempotent schema script for a manual setup.

DEMO
Use the password shown in the source README for seeded accounts.
Local Customer or 0912345678   Browse, place, edit, cancel and track orders.
Foreign Tourist or P1234567   Hotel delivery and tourist payment methods.
Kitchen D1                    Confirm, prepare, mark ready or reject a Placed order.
Shipper One or Shipper Two    Pick up an assigned order, collect COD and finish delivery.
admin                         Dashboard, accounts, catalogs, hubs, deliveries, R1 and R2.

Seeded customer orders use the Vinhomes Central Park address and pin from the
Part 2 prototype. Default checkout simulates payments.
PayPal Sandbox setup and the verified capture/refund are documented in the source README.
Registration uses simulated SMS or email codes shown during verification.

EVIDENCE
TeamG2_Final_Report.pdf is the consolidated, bookmarked report in the order of the
course report template: cover and abstract, intellectual property, contents,
Feedback Log, Part 1, Part 2, Part 3, Lessons Learnt, conclusions, references and
Appendices A (contribution statement), B (Generative AI usage log), C (full-size
diagrams). Parts 1 and 2 are the submitted versions without their covers; the
corrections found since are listed in the Feedback Log.
TeamG2_Part3_Report.pdf is the Part 3 section on its own (3.1 to 3.6). Source and
execution logs are inside the backup ZIP. TeamG2_Part3_Contribution_Unsigned.pdf is
the contribution statement for member signatures. Appendix.pdf is the Generative AI
usage log for Parts 1-3.
TeamG2_Part3_Demo.mp4 (about 2.5 minutes, English voice-over) shows the public
landing page, one order by a Local Customer and one by a Foreign Tourist, kitchen
and shipper status changes, customer tracking, the dashboard and both reports.

PUBLICATION CHECK
The team still needs to publish its GitHub tag and app URL and supply
commit history, signatures, Lessons Learnt, presentation feedback,
the official change request and written Tier 4 approval.
