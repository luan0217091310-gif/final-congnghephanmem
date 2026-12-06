SAIGONBITE | PART 3 IMPLEMENTATION AND TESTING | TEAM G2
Introduction to Software Engineering, Semester 1, 2026–27

REPOSITORY AND DEPLOYMENT
GitHub  https://github.com/luan0217091310-gif/final-congnghephanmem
Figma  https://www.figma.com/design/JDNQwxhmAT5WBKaCNhDlQa/SaigonBite---Team-G2---Design---Prototype?node-id=1-3&t=XDdDqZLcR7M8DFvr-1
Release tag  v1.0.6 (GitHub Releases; v1.0.5 is the state submitted on 30 November 2026)
Public deployment  https://saigonbite-g2-aee1.azurewebsites.net (Azure App Service, temporary, for marking)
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
Password for every seeded account: Passw0rd!  (demo data only; it is the same on the
Azure site and in a local run). Sign in with the name below, or with the phone or
passport number where one is given.
Local Customer or 0912345678   Browse, place, edit, cancel and track orders.
Foreign Tourist or P1234567   Hotel delivery and tourist payment methods.
Kitchen D1                    Confirm, prepare, mark ready or reject a Placed order.
Shipper One or Shipper Two    Pick up an assigned order, collect COD and finish delivery.
admin                         Dashboard, accounts, catalogs, hubs, deliveries, R1, R2 and the optional R3.

Seeded customer orders use the Vinhomes Central Park address and pin from the
Part 2 prototype. Default checkout simulates payments.
PayPal Sandbox setup and the verified capture/refund are documented in the source README.
Registration uses simulated SMS or email codes shown during verification. Forgot password (sign-in page)
works the same way. Real email over SMTP, with order emails for tourists, is implemented but switched off
by default and on the Azure site; the source README lists the settings.

EVIDENCE
TeamG2_Final_Report.pdf is the consolidated, bookmarked report in the order of the
course report template: cover and abstract, intellectual property, contents,
corrections to the submitted Parts 1 and 2, Part 1, Part 2, Part 3, Lessons
Learnt, conclusions, references and Appendices A (contribution statement), B
(Generative AI usage log) and C (full-size diagrams). Parts 1 and 2 are the
submitted versions without their covers.
TeamG2_Part3_Report.pdf is the Part 3 section on its own (3.1 to 3.6). Source and
execution logs are inside the backup ZIP. TeamG2_Part3_Contribution_Statement.pdf is
the contribution statement (all three members — Phùng Hữu Luân, Ngô Đặng Trọng Hiếu and
Nguyễn Trọng Hiếu — have confirmed it by typing their signature). Appendix.pdf is the Generative
AI usage log for Parts 1-3. TeamG2_Part3_Presentation.pptx is the 13-slide deck for the Part 3
presentation.
TeamG2_Part3_Demo.mp4 (about 2.5 minutes, English voice-over) shows the public
landing page, one order by a Local Customer and one by a Foreign Tourist, kitchen
and shipper status changes, customer tracking, the dashboard and both reports. It was recorded on v1.0.5
and does not show the password reset, the emails or the optional report R3.

NOT INCLUDED
No instructor-issued Change Request had been received and no written Tier 4 approval
exists; the report says so where it matters. The Azure site was checked by hand (pages and sign-in);
the automated test suites ran on the local build. The Lessons Learnt section holds the
members' own reflections; Nguyễn Trọng Hiếu's was drafted with AI help, which Appendix B
declares. 54 of the 424 xUnit executions come from tests added on 29-30 November that carry
no workbook test ID; they passed but are not mapped to the RTM (Part 3 report, page 1).
The Feedback Log of the report template is not included.
