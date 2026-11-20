SAIGONBITE - PART 2 SUBMISSION (TEAM G2 / LHH)
Introduction to Software Engineering - Sem01_2627
Part 2: Software Design, Architecture & UI/UX - Technology Tier 4

1. FIGMA PROTOTYPE (public, anyone with the link can view)
   https://www.figma.com/design/JDNQwxhmAT5WBKaCNhDlQa/Untitled?node-id=1-868&t=4G1xongMpmsb79DU-1
   (Open page "2 · Prototype" and press the Present button to click through the flows.)

   Pages in the Figma file:
     0 · Design System                  - colour/text/effect styles; Button, Badge and Input
                                          components with states
     1 · Sketch · Wireframe · Mockup    - the first three design stages, one labelled row each
                                          (Mockup on the 12-column Bootstrap grid)
     2 · Prototype                      - 27 desktop screens (1440), 15 mobile screens (375) and 8 dark-mode
                          screens, 322 click interactions, 9 flow starting points:
                          customer order (map + VNPay sandbox), tourist checkout (PayPal sandbox),
                          admin dashboard (hub map), UC2 menu, UC3 capacity, R1/R2 reports,
                          kitchen display, mobile, dark mode.
   Interactive offline prototype: Prototype/Demo_v3.html (any browser; maps need Internet).
   It runs the pricing rules BR1-BR14 and the order state machine BR15 live, with an address
   map (OpenStreetMap), dark mode, EN/VI toggle and a demo panel (time, rain, hub load).

2. GITHUB REPOSITORY
   https://github.com/luan0217091310-gif/final-congnghephanmem

3. USE CASE OWNERSHIP
   Phùng Hữu Luân       524H0167   UC1 Place and Manage Orders (CRUD)
                                   + shared Pricing Engine (BR1-BR12), Payment Strategy (BR13-BR14),
                                     Order State Service (BR15-BR17)
   Ngô Đặng Trọng Hiếu  524H0050   UC2 Manage Menu and Brands (CRUD, soft delete)
                                   + UC4 Vouchers, UC6 Deliveries, R1 Revenue, Admin dashboard, shared UI
   Nguyễn Trọng Hiếu    524H0155   UC3 Manage Hubs and Capacity (CRUD, load calculation)
                                   + UC5 Accounts, R2 Hub Utilization, EF Code First schema, automated tests

4. TECHNOLOGY TIER
   Tier 4: ASP.NET MVC Code First + Entity Framework Migrations + SQL Server + Bootstrap 5,
   plus (a) live VNPay Sandbox and PayPal Developer Sandbox APIs, (b) interactive Admin dashboard,
   (c) automated tests (xUnit + Playwright).
   Note: the Part 1 report proposed Tier 2. The team requests written confirmation of the change
   to Tier 4 together with this submission (Specification section 3).

5. FILES
   TeamG2_Part2_Design.pdf         23 pages, bookmarked design document (English)
   TeamG2_Part2_Presentation.pptx  15 slides, about 9.5 minutes, speaker notes per presenter (English)
   readme.txt                      this file
