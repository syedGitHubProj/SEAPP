# SellEase (SEAPP): design and phased plan

## Context
ABC Furniture (a showroom in Pakistan) runs on an Excel workbook (`Furniture_Store_Manager_v2.xlsm`) today. The owner has written a full brief (`sellEase_Architecture_and_Business_Requirements.docx`) and sample screens (`FurniFlow Furniture ERP Experience.png`) for **SellEase**, a web app covering:
- the design catalogue
- customer orders and advances
- factory purchase orders
- receiving and delivery
- expenses
- accounting: cash book, profit and loss, balance sheet

`~/myDesk/SEAPP` holds only those 3 files. It is not a git repository yet. The GitHub repository `syedGitHubProj/SEAPP` already exists and is empty.

**Decisions confirmed by the owner:**
- Hosting on a DigitalOcean Droplet, the same setup as PTRP.
- English now, with all text kept in translation files so Urdu (right-to-left) can be added later.
- Phase 1 is a clickable prototype that uses sample data.
- No fixed deadline.
- At go-live, a one-time import of the existing Excel data.
- The document's defaults are accepted:
  - PKR, but the currency can be changed in settings.
  - One showroom, with the database ready for more branches.
  - A double-entry ledger.
  - Payments recorded by hand (no card or bank integrations).
  - External factories only.
  - Customer and factory portals later.

## Recommended stack (and why)
| Layer | Choice | Why |
|---|---|---|
| Website | Next.js + TypeScript, Tailwind, shadcn/ui, Lucide, `next-intl` | Same as PTRP and the brief. `next-intl` keeps the app Urdu-ready. Works well on phones. |
| API | ASP.NET Core (.NET 10) REST, one app split into clear modules ("modular monolith") | Same as PTRP. One app to deploy keeps costs and effort low. |
| Database | PostgreSQL + EF Core | The ledger and money figures need proper transactions. Uses `numeric(18,2)`, never floating-point numbers. |
| Sign-in | ASP.NET Core Identity: username or phone number + password. Admin creates staff accounts; no self sign-up. | Showroom staff may not have email addresses. Permissions are checked per action, as the brief requires. |
| Photos and invoices | DigitalOcean Spaces (S3-compatible); MinIO locally | Cheap. Design photos and factory-invoice photos stay out of the database. |
| Reports | QuestPDF (PDF), ClosedXML (Excel) | Free, server-side, no Office needed. Also reads the `.xlsm` for the import. |
| Deploy | Docker Compose + Caddy (automatic HTTPS) on one Droplet; GitHub Actions | The same proven route as PTRP. |
| Tests | API: xUnit + Testcontainers (real PostgreSQL). Web: Vitest + Playwright at phone and desktop widths. | |

## Running cost (approximate)
- **Database: free.** PostgreSQL is free, open-source software. It runs in Docker on the same Droplet as the app, exactly like PTRP, with no licence and no separate bill. DigitalOcean's paid "Managed Database" (about US$15/month or more) is **not** used.
- **Droplet:** about US$12–24/month.
- **Spaces (photo storage):** about US$5/month.
- **Domain:** about US$15–20/year.
- **All other software in the stack** (.NET, Next.js, Caddy, QuestPDF Community, ClosedXML, GitHub Actions on the free tier) is free.

## Domain and hosting layout (owner-confirmed 2026-11-26)
The owner registered **selease.com**. The domain is spelled with one "L", while the app's name ("SellEase") has two. The owner confirmed this spelling is intended.

**Each furniture client gets its own subdomain:**
- **ABC Furniture:** `abc.selease.com`. Its staging copy is at `abc-staging.selease.com`.
- **A second client:** `xyz.selease.com`, with staging at `xyz-staging.selease.com`.
- Each client runs a **separate copy of the same app**:
  - its own Docker containers
  - its own `.env` settings file
  - its own **PostgreSQL database**

  Because of this, one client can never see another's data, and each client is backed up and restored on its own. The app is designed for one business (`BranchId` covers branches within that business), so no tenant code is needed.
- Staging names use a dash (`abc-staging`) rather than a dot (`staging.abc`), so that one wildcard record covers them all.

**DNS:**
- One wildcard **A record**: `*.selease.com` → the production Droplet's IP address.
- Each staging name points to the staging Droplet with its own A record.

**Sharing Droplets:**
- **One shared Caddy per Droplet.** Only one program can use the web ports (80/443). Caddy sends each address to the right app and gets HTTPS certificates automatically.
- **Staging Droplet:** shared by every app's staging copy (SellEase clients and, if the owner wants, PTRP). If PTRP's Caddy is currently inside PTRP's own setup, it moves into the shared Caddy; that change is made in the PTRP project, not here. Staging holds only test data.
- **Production Droplet:** shared by the SellEase clients' live copies while they are small. It is kept separate from staging. A client moves to its own Droplet once it grows or if it needs to be kept separate.
- **Size:** each app (API, website and database) uses roughly 1–1.5 GB of memory. A **4 GB Droplet (about US$24/month)** holds 2–3 apps; 2 GB is too small.
- **Trade-off:** apps on a shared Droplet go down together if the server has a problem. That is acceptable for staging. For production it is acceptable while clients are small.

**When it is set up:**
- Phase 2: staging for ABC.
- Phase 5: ABC's production.

Each new client later means a new `.env`, a new database, one Caddy entry and, for staging, one DNS record. The owner enters the secrets and DNS records by hand, following step-by-step instructions.

## Key design rules (apply in every phase)
- **IDs and numbers:** every record has a hidden permanent ID plus a readable number (SO-000145, PO-000032, INV-…).
- **No deleting finished records:** posted money records are corrected with reversal or adjustment entries, never deleted. An audit log records who changed what and when.
- **Sales orders and purchase orders are separate records with separate flows.**
  - **Sales order (SO):** what the customer buys. The salesman records the design, customisation and the **agreed selling price** per line (it can be below the catalogue price; the discount is kept), takes the advance and promises a delivery date.
  - **Purchase order (PO):** what we buy from a factory, placed **against a sales order** by the salesman (or manager). It records the factory, expected completion date and **factory cost per line**.
  - Every PO line points to the SO line it is made for. One SO can be split across several POs and factories; each SO line can be on only one active PO.
  - This links each piece's selling price to its factory cost, giving the margin per order. The SO shows "Factory ordered" once its lines are on a PO.
- **Order snapshots:** each order line saves the design, specifications and price at the moment of sale, so later catalogue edits don't change old orders.
- **Two separate statuses on each order:**
  - Fulfilment: Draft → Confirmed → Factory Ordered → In Production → Received → Ready for Delivery → Delivered → Closed, or Cancelled.
  - Payment: unpaid / partial / paid / refunded, tracked independently of fulfilment.
- **Every business action creates its ledger entries automatically**, for example:
  - advance received = Cash/Bank ↑ and Customer Advances (a liability) ↑
  - delivery = revenue and cost of goods recognised
  - factory invoice = Supplier Payable ↑

  Factory purchases are never counted again as general expenses.
- **Branches:** every relevant table has a `BranchId`, with one branch for now.
- **Time and weeks:** time zone Asia/Karachi; weeks run Monday to Sunday.
- **Languages:** all screen text comes from `messages/en.json`, and the layout uses start/end spacing so right-to-left works later.
- **Database migrations on the server are never automatic.** They run only from a GitHub Actions workflow that the owner starts by hand, as on PTRP.

## Who can do what (owner-confirmed 2026-11-25, updated 2026-11-28)
| Action | Salesman | Manager | Admin |
|---|:-:|:-:|:-:|
| View catalogue (designs, options, photos) | ✓ | ✓ | ✓ |
| See catalogue prices, factory costs and margins | | ✓ | ✓ |
| Add / edit designs, prices, photos | | ✓ | ✓ |
| Find a customer by full phone number; add a new customer on a Sale Order | ✓ | ✓ | ✓ |
| Browse the customer list; edit and switch off customers | | ✓ | ✓ |
| Create Sale Orders, take advances and payments | ✓ (own) | ✓ | ✓ |
| Create factory (purchase) orders against a Sale Order | ✓ (own, no cost, needs approval) | ✓ | ✓ |
| Approve or reject factory orders, entering the factory cost | | ✓ | ✓ |
| Add / edit factories | | ✓ | ✓ |
| Receiving, deliveries, staff (salaries, commission), expenses, cash book, reports | | ✓ | ✓ |
| Users, roles, settings, audit log, financial corrections (reopen a closed day) | | | ✓ |

Customers are created only on a Sale Order; no screen has an "Add customer" button.
Admin has full access to everything. Workers and skilled workers only see the receiving and delivery tasks assigned to them (Phase 3).
On screens, a customer's order is called a **Sale Order**.

## Repository layout
```
SEAPP/
  api/            SellEase.Api (.NET), Modules/{Identity,Catalog,Sales,Purchasing,Fulfilment,Finance,Admin}, tests/
  web/            Next.js app (app/, components/, messages/en.json, tests/)
  deploy/         docker-compose.yml, Caddyfile, backup script
  docs/brief/     the requirements .docx and the sample-screens .png (moved here, not deleted)
  .github/workflows/  ci.yml, deploy.yml, migrate.yml (manual)
  CLAUDE.md, README.md, .gitignore
```
`.gitignore` excludes:
- the `.xlsm` file (it may hold real customer data); it stays on the laptop only
- `.env*` files
- `.claude/settings.local.json`

## Phases (each ends with a checkpoint for the owner)
Work is committed directly to `main` for now, with no pull requests (owner's decision, 2026-11-25). Each phase is still tested and checked before the next starts. Phases 3 and 4 are large, so they'll be done in 2–3 smaller steps.

**Phase 0: Project setup** (done)
- Run `git init`.
- Add the README, CLAUDE.md, `.gitignore` and the folder skeleton.
- Add a local `docker-compose` with PostgreSQL and MinIO.
- Add a CI workflow that builds and tests both apps.
- Set up project memory notes.

*Checkpoint:* the owner pushes, and CI is green on GitHub.

**Phase 1: Clickable prototype** (built; waiting for staff feedback)
- Next.js screens with sample data stored in TypeScript files. There is no API yet.
- Green theme, sidebar on desktop, bottom tabs on phones.
- Salesman phone flow: home → catalogue → customise (with agreed price) → new sales order → receive advance → confirmation → create factory (purchase) order against it.
- Sales order detail page showing each line's factory order and cost.
- Desktop new-order wizard.
- Manager dashboard and admin dashboard.
- Lists for factory orders, receiving, deliveries and expenses.
- Sample cash book and profit-and-loss pages.
- A role switcher, so each person's view can be shown.

*Tests:* Playwright smoke tests at 375px and desktop widths, plus Vitest tests for the order-total and balance calculations.

*Checkpoint:* the owner and ABC staff try it on a laptop or phone and give feedback. Optional: put it on the Droplet at a staging address.

**Phase 2: Core API, data and sign-in**
- .NET solution and EF Core schema.
- Identity, roles and per-action permissions.
- Audit log, number sequences, settings (currency, branch).
- Customers (all roles), designs and accessories (Manager/Admin) with photo upload to Spaces, and factories (Manager/Admin).
- Connect the web sign-in, customers and catalogue to the real API.
- Docker images, Caddy, `deploy.yml`, and the manual `migrate.yml`.

*Tests:* integration tests on a real PostgreSQL for permissions, customers and catalogue.

*Built in steps*, each committed to `main` with its tests:
- **2a. Foundation (done):**
  - database and first migration
  - sign-in with username or phone number, roles and permissions
  - the Admin's staff accounts
  - audit log, number sequences (SO-000145) and settings (currency, branch)
- **2b. Records (done):** customers (all roles), factories, and designs with accessories (Manager/Admin), each with an audit trail.
- **2c. Photos (done):** design photos are stored on the computer during development and in DigitalOcean Spaces on the server.
- **2d. Website on real data (done):**
  - a sign-in page
  - the customers, factories and catalogue pages read from and save to the API
  - the role switcher is replaced by the real signed-in user
- **2e. Going online (done; staging is live at abc-staging.selease.com):**
  - Docker images, Caddy, and `deploy.yml`
  - the manual `migrate.yml`
  - a step-by-step guide for the owner to set up the Droplet, DNS and secrets
- **2f. Missing screens (done, 2026-11-27):**
  - a switch-off/on button for customers and factories
  - catalogue categories: add, rename, reorder, switch off (`/catalog/categories`, Manager and Admin)
  - settings: business name and currency (`/admin/settings`, Admin); amounts and the header use them
  - the audit log viewer (`/admin/audit`, Admin), filtered by kind of record and by person
  - a search box replaces the customer drop-down on a new Sale Order, so it works with any number of customers
- **2g. Salesman limits (done, 2026-11-28, owner feedback):**
  - Salesmen have no Customers page and cannot list or edit customers (API refuses too).
  - A new Sale Order finds the customer by full phone number (exact match, with or without +92); if nobody has it, the salesman adds a new customer there.
  - No "Add customer" button anywhere; Manager and Admin edit and switch off customers on the Customers page.
  - Salesmen see no catalogue prices, factory costs or margins (the API leaves prices out); they type the agreed selling price.
- **2h. Catalogue items (done, 2026-11-28, owner feedback):**
  - Designs no longer have a base price, dimensions, wood or optional accessories (old values stay in the database, unused).
  - Each category has a list of items (Bedroom: Bed king, Bed queen, Almari 4/3/2 door, Side table, Dressing table, Bed footrest), kept under Catalogue → Categories → Items.
  - Each design picks the items it offers, with its own price per item and which ones are ticked by default. A design must offer at least one item.
  - On a Sale Order the salesman ticks items and sets a quantity for each; the catalogue price is the sum (plus the material's extra charge). Salesmen still see no prices and type the agreed price for the chosen items.
  - "Other items" (Mirror, Locks & Handles, Lights, Mattress) are a simple price list sold without a design (Catalogue → Other items). Photos for them are not built yet.
  - On a design's page, an "Other items (not part of this design)" section lets the salesman add mirrors, mattresses and so on to the same Sale Order, each with a quantity and agreed price, without changing the design (owner, 2026-11-28).

*Checkpoint:* the owner creates the Droplet, the Spaces bucket and the GitHub secrets (step-by-step guide provided). Staging goes live with real sign-in.

**Phase 3: Operations** (in steps: sales orders and payments / factory purchasing and receiving / delivery)
- Sales orders (with line snapshots, agreed prices and both statuses).
- **Owner's rules for Salesmen (2026-11-28):**
  - A Salesman sees only their own Sale Orders and their own factory orders.
  - A Salesman never sees catalogue prices or factory costs; they always type the agreed selling price per piece, with a quantity per item.
  - A Salesman's factory order has no cost. It waits for a Manager, who enters the factory cost per line and approves, or rejects with a reason; the Salesman sees the reason and can fix and resend.
  - One Sale Order can be split across several factory orders (different factories); each Sale Order line is on only one active factory order.
  - Each chosen item (Bed king ×1, Side table ×2…) is its own Sale Order line, so items of one design can go to different factories (decided 2026-11-28).
- Advances and balance collections.
- Cancellations and refunds with a reason and approval.

*Built in steps*, each committed to `main` with its tests:
- **3a. Sale Orders and payments (done, 2026-11-28):**
  - Sale Orders are saved in the database (no longer in the browser). Each chosen item is its own line (owner's choice), grouped under its design, so items can later go to different factories.
  - The salesman types an agreed price per piece for each item; Managers see it filled in with the catalogue price. The server looks every item up in the catalogue again and keeps a snapshot (names, material, colour, catalogue price and agreed price) on each line. A material's extra charge is added to the design's first chosen item.
  - A Salesman sees only their own Sale Orders (list, detail and payments); Manager and Admin see all.
  - Payments: cash, bank transfer or card, with receipt numbers (RC-000001). No advance is required. A payment can't be more than the balance.
  - Manager/Admin: cancel a Sale Order with a reason (not once delivered or closed); give a refund with a reason (up to what was paid); reverse a payment or refund entered by mistake (a new entry the other way; the original stays, marked "Reversed").
  - Payment status: unpaid, part paid, paid or refunded, separate from the order status.
  - Still sample data: finance and the money figures on the dashboards (Phase 4).
- **3b. Factory orders (done, 2026-11-28):**
  - Factory orders are saved in the database, each against one Sale Order; every line points to the Sale Order line it is made for. One Sale Order can be split across several factories; a line is on only one active factory order (the database enforces it).
  - Manager/Admin place them with a factory cost per piece; they start as "Ordered".
  - A Salesman places them only for their own Sale Orders, with no cost; they wait ("Waiting for approval"). A Manager approves (entering the cost for every line) or rejects with a reason. The Salesman sees the reason, changes the factory, date or note, and sends it again. To change which items are on it, cancel it and place a new one.
  - A Salesman sees only the factory orders they placed, and never sees costs or margins.
  - Manager marks a factory order "In production". "Late" is shown when an ordered or in-production factory order is past its expected date.
  - The Sale Order shows each line's factory order, and moves to "Factory ordered" once any line is on an approved factory order, and "In production" once every line is. Managers see the factory cost and the margin (once every line has a cost).
  - Cancelling a factory order needs a reason and frees its lines (Manager until received; Salesman only while waiting or rejected). A Sale Order with active factory orders can't be cancelled until they are.
  - Manager dashboard shows factory orders waiting for approval and late ones.
- **3c. Receiving and delivery (done, 2026-11-28, owner's choices):**
  - **Workers** (Manager/Admin, Workers page): name, phone, address, role (Loader, Carpenter, Driver…), monthly salary and date of joining. Workers don't sign in; they are switched off, never deleted.
  - **Receiving** (Manager/Admin): goods arrive per item, in parts if needed. Each receipt (GR-000001) lists the items that came, each Good or Damaged (damaged needs a note), the factory invoice number and an optional invoice photo. The factory order becomes "Partly received" then "Received"; once goods have arrived it can't be cancelled. Receipts are never changed.
  - **Deliveries** (Manager/Admin): once every item of a Sale Order has arrived it shows "Received" and can be scheduled (DL-000001): date, address and a team of workers; one delivery under way at a time; it can be changed or cancelled (with a reason) before it happens.
  - **Delivered** needs the receiver's name; a proof photo is optional (owner, 2026-11-29). The balance is collected at delivery (recorded as a payment). If money is still owed afterwards, a written reason is required.
  - Sale Order status now runs: Confirmed → Factory ordered → In production → Received → Ready for delivery → Delivered → Closed (delivered and fully paid; a later payment closes it).
  - Invoice and proof photos are stored like design photos (Spaces on the server) and served only to Manager/Admin.
  - Manager dashboard: factory orders waiting for goods, scheduled deliveries, Sale Orders ready to schedule, deliveries without a team.
- Purchase orders to factories, created against a sales order; each PO line linked to a sales-order line, with factory cost. Production tracking.
- Goods receipt with inspection notes and a photo of the factory invoice.
- Delivery scheduling, worker assignments, proof of delivery.
- Role-specific dashboards connected to real data.

*Tests:* status-change rules, payment calculations, and permission checks for each action.

*Checkpoint:* ABC staff run a few real-looking orders from start to finish on staging.

**Phase 4: Finance** (in steps: ledger, expenses and payments / reports and exports)
- Chart of accounts and automatic journal entries from every Phase 3 action.
- Expenses with categories and manager approval.
- Factory payments and the amount still owed to each supplier.
- Daily cash book with cash, bank and card kept separate, and end-of-day reconciliation.
- Reports:
  - sales, purchases
  - receivables (what customers still owe) and payables (what is owed to factories)
  - profit per order
  - profit and loss, balance sheet
  - for any week, month, year or custom dates
- PDF customer invoices; PDF and Excel exports.

*Tests:* the ledger always balances (debits = credits), and the brief's worked examples are reproduced exactly: order profit 48,000; closing cash 178,000; net operating profit 300,000.

*Built in steps*, each committed to `main` with its tests:
- **4a. Ledger, expenses, factory payments and the cash book (done, 2026-11-28, owner's choices):**
  - A chart of accounts (Cash, Bank, Card payments not yet in bank, Customers owe us, Stock, Customer advances, Owed to factories, Owner's capital, Sales, Cost of goods sold, expense categories, Cash over/short).
  - Every action posts a balanced journal entry automatically, in the same save: customer payments (an advance before delivery, settling what is owed after), refunds and reversals; goods received (stock at factory cost, owed to the factory); delivery (sale made, cost of goods sold); factory payments; expenses; salaries; money moved; cash count differences. Entries are never changed; mistakes are reversed. The database refuses an entry posted twice.
  - Phase 3 records already on a server get their entries when the database is migrated (a one-time catch-up; safe to run again).
  - **Expenses:** entered by Manager/Admin only and counted straight away (cash or bank), with a category; reversed with a reason, never deleted. Factory purchases are never expenses.
  - **Salaries:** "Pay salary" on each worker (month, amount filled with their salary, cash or bank); each worker shows what was paid.
  - **Factory payments:** against a factory order, any time (advance before goods allowed), never more than its cost; reversed with a reason. The Factories page shows paid and still owed (below zero means paid in advance).
  - **Cash book** (Manager/Admin): for any day, opening, in, out and closing for cash, bank and card, and every movement. "Move money" between cash, bank and card.
  - **Close the day:** the Manager counts the cash; any difference from the book needs a reason and goes to "Cash over / short". After closing, no money can be recorded that day; an Admin can reopen the day (the difference entry is undone).
  - Admin dashboard: still owed to factories and cash today come from the books.
- **4b. Reports and exports (done, 2026-11-28, owner's choices):**
  - **Reports page** (Manager/Admin): profit and loss, balance sheet (on any date; profit to date sits in equity so both sides always match), sales (orders taken, sales made on delivery, money collected), purchases (factory orders approved, goods received, paid to factories), what customers owe (delivered ones due now), what is owed to factories (and advances), and profit per order (sold for − factory cost − direct expenses). This week (Monday to Sunday), this month, this year or any dates.
  - Every report downloads as **Excel** or **PDF**.
  - An expense can be entered "for" a Sale Order (a direct cost such as its delivery transport); it counts in that order's profit.
  - **Customer invoice PDF** (no tax): business name, address and phone, the customer, each item at its agreed price, total, paid, balance, payments, and a footer note. Address, phone and footer are set by the Admin in Settings. A Salesman prints invoices for their own Sale Orders only.
  - Dashboards now take every figure from the books (sales and collections this week, net profit this month, receivables, payables, cash today, margins, active staff, recent activity).
  - The brief's three worked examples are API tests run through the real screens' endpoints: order profit 48,000; closing cash 178,000; net operating profit 300,000.
  - PDFs use QuestPDF under its free Community licence (for businesses under US$1M a year in revenue).
- **Owner feedback (2026-11-29):**
  - **Users & Roles:** Admin can now edit a person's full name and username (or phone number).
  - **Staff** (the former Workers page; Manager/Admin): everyone who works here, with phone, address, role, salary and joining date. Salaries are paid per staff member; an expense can also be marked "for" a staff member (e.g. an advance or bonus).
  - **Role** is a list: Salesman, Manager and Admin (the app's own roles) plus job roles that Manager/Admin add with the **Roles** button on the Staff page (e.g. Loader, Driver, Carpenter; renamed or switched off there). Only the app roles can have a login.
  - **App login: Yes / No** on the staff form (Admin only): Yes asks for a username and password and creates their login. Typing the username of a login made earlier (under Users & Roles) that isn't on the Staff list attaches it and sets the typed password. The login's role and name follow the staff record; No (or switching the staff member off) switches the login off. A Manager adds staff without login and edits salary and commission.
  - **Users & Roles page removed (owner, 2026-11-29):** everything is on the Staff page. Sign-ins with no staff record (e.g. the first Admin) are listed there for Admin, with Reset password, Switch off/on and **Add to staff** (the new record takes over the login as it is).
  - **Factory date later than the customer's promised delivery** (owner, 2026-11-29): allowed, with an amber warning on the factory order form ("This is after the delivery date promised to the customer, …"). A past date is refused and shown in red.
  - **Commission report** (Reports → Commission): every salesman with a commission % or commission, what they earned and were paid in the dates chosen, what they are owed now, and each order with what is still outstanding; Excel/PDF. Dashboards show "Commission owed to salesmen", linking to it.
  - **View before download:** "View invoice" and a factory order's "View / print" open the PDF on screen first (a preview page), with Print, Download PDF and Open in new tab. Nothing is stored; the PDF is made each time.
  - **Paying staff:** one **Pay** button per person (the commission part always shows, Rs 0 when nothing is owed): their monthly salary for the chosen month (less anything already paid for it) and the commission owed, order by order (payments settle the oldest orders first), both filled in and changeable. Recorded as a salary payment and a commission payment, shown in their history.
  - **Salesman commission:** a Manager/Admin sets the salesman's commission on their staff record: **either** a % of the Sale Order amount **or** a fixed amount per Sale Order (e.g. 1,000 each), never both (owner, 2026-11-29). When a Sale Order the salesman took is completed (delivered and fully paid), the % of its total (or the fixed amount) is recorded once as "Sales commission" (an expense) owed to them. Manager pays it later (cash or bank, never more than owed); a mistaken payment is reversed. The rate at the time is kept on each order's commission.
  - **Factory order PDF:** "Print (PDF)" on a factory order: our heading, the factory, dates, each item with design, material, colour and quantity, and the factory cost (not when a Salesman prints it). No customer details or selling prices. Marked when not approved or cancelled.

*Checkpoint:* the owner or accountant checks the reports against hand calculations.

**Phase 5: Go-live**
- One-time Excel import from the `.xlsm`: customers, suppliers, orders, items and purchases. It runs a dry run first and shows a report before anything is written.
- Opening balances.
- Nightly `pg_dump` backup to Spaces, with a tested restore.
- Uptime monitoring.
- Security review.
- Production address `abc.selease.com` (see "Domain and hosting layout").
- A short user guide for each role.

*Progress:*
- **Production setup (done, 2026-12-05):** the first live client is **Al Badar** at `albadar.selease.com` (stack `albadar`), on its own 2 GB Droplet with 2 GB swap; the load is light (about 3 Sale Orders and 9 factory orders a day). It has its own Spaces bucket and keys, and Deploy/Migrate list `albadar`; Staging tools never run there. Owner's guide: `docs/deploy/PRODUCTION.md`.
- **Backups (done):** nightly `pg_dump` at 2:30 am Karachi, 7 days on the Droplet, 31 daily + monthly copies in Spaces, a heartbeat to healthchecks.io, `restore` with confirmation and a practice restore before go-live. Migrate backs up first.
- **Uptime monitoring (done):** `/health` checks the database; UptimeRobot watches it.
- Still to do: Excel import, opening balances, security review, user guides.

*Checkpoint:* the owner approves the import result. Staff training, then switch-over from Excel.

## What the owner does by hand (never handled by Claude)
- `git push` to GitHub (the exact command is given each time).
- Creating the Droplet, the Spaces bucket and the domain, and entering every password and key directly into GitHub Secrets or the server's `.env`.
- Starting the database-migration workflow in GitHub Actions.

## Verification (every phase)
- Run `dotnet test` and the web tests (`npm test`, Playwright) locally; CI must be green after each push to `main`.
- A manual walkthrough at phone width and desktop width in the browser.
- From Phase 2 on: deploy to staging, run the migration by hand, and smoke-test the main flow of that phase.

## First phase to build
**Phase 0 (setup), then straight on to Phase 1 (clickable prototype).**
