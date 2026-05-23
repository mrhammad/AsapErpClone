# ASAP ERP Clone Starter (WPF + JSON Schema)

This repository now contains a **WPF starter application** that mirrors the module structure of your ASAP ERP admin dashboard and stores data in JSON files.

## What is implemented

- WPF desktop app skeleton (`net8.0-windows`)
- Left-side navigation tree with modules/sub-modules similar to:
  - Dashboard
  - Contacts
  - Purchases
  - Sales
  - Finance
  - Accounting
  - Reports
  - Administration
- JSON-driven menu (`Config/navigation.json`)
- JSON-driven schemas (`Schemas/modules.json`)
- Generic CRUD UI:
  - Add record
  - Edit record
  - Delete record
  - Auto-save to JSON after add/edit/delete
- Phase 2 transaction posting workflow:
  - purchase/sales posting service implemented for inventory, contact balances, and journal updates
  - Purchase posting auto-updates:
    - stock levels (increase)
    - supplier balance (contacts)
    - journal voucher (Inventory vs Accounts Payable)
  - Sales posting auto-updates:
    - stock levels (decrease with stock validation)
    - customer balance (contacts)
    - journal voucher (Accounts Receivable vs Sales Revenue)
    - optional COGS voucher when `costAmount` is provided
- Phase 3 line-item and totals workflow:
  - line-item editor integrated inside Create Purchase / Create Invoice wizards
  - line items stored in dedicated JSON files (`purchase-lines.json`, `sales-lines.json`)
  - totals are recalculated from line items (subtotal, tax, discount, final total)
  - posting now processes each detail line for stock movement and accounting impact
- Full left-panel module implementation baseline:
  - every navigation leaf/sub-option now resolves to a concrete business schema (no plain generic fallback UI)
  - category-aware defaults (contacts, purchases, sales, products, stock, finance, accounting, reports, administration)
  - dynamic summary cards per module (e.g., total/active/value metrics)
  - dynamic search + dual filter controls across all modules
- UI polish pass:
  - prominent primary action buttons (e.g., New Contact / Create Purchase / Create Invoice)
  - modernized textboxes, combo boxes, date pickers, and data grids via global theme styles
  - cleaner panel cards, spacing, and button hierarchy across main screens and wizards
  - dedicated dashboard surface with KPI cards, financial health, business overview counters, revenue bars, and recent sales/purchase activity
- Contacts parity enhancements:
  - web-like counters (total/customers/suppliers/active/receivable)
  - four filter dimensions (contact type, business type, manager, status)
  - contact-grid style columns (type, name, mobile, opening, advance, closing, filer, status)
  - per-row quick actions (edit/delete) from grid
  - dedicated 5-step contact wizard with all major fields:
    - Basic Info, Address, Tax Info, Financial, Other
    - Next/Previous navigation and save/update flow
- Purchases/Sales parity enhancements:
  - stronger purchase/sales filter sets (supplier/customer, warehouse, payment/posting status)
  - KPI counters for list pages (total, unpaid/draft/posted, value totals)
  - schema-driven search fields aligned with invoice/purchase workflows
  - dedicated **Create Purchase** and **Create Invoice** wizard screens
    - capture major fields from web forms (header, terms, location, tax/charges, payment, notes)
    - integrate with line-items editor and totals calculation
  - purchase conversion flow now supports converting pending **Purchase Orders** into **Purchases** from the purchase wizard, with status update and success confirmation
  - dedicated **Create/Edit Purchase Order** wizard now supports order items and top-level **Convert to Purchase / GRN** action that opens Create Purchase with PO items preloaded
  - **Create Purchase** and **Create Purchase Order** now use inline on-page item rows (no popup item editor) when clicking Add Item
- SQL Server migration helper:
  - `SqlMigrationScriptBuilder` service generates `CREATE TABLE` scripts per schema

## Project structure

```text
AsapErpClone.sln
src/AsapErpClone.Wpf/
  App.xaml
  MainWindow.xaml
  Config/navigation.json
  Schemas/modules.json
  Models/
  Services/
  Views/RecordEditorWindow.xaml
```

## How data is saved

- Config files are read from the app output directory:
  - `Config/navigation.json`
  - `Schemas/modules.json`
- Record data is saved under Local AppData:
  - `%LOCALAPPDATA%/AsapErpClone/Data/*.json`
  - includes document line stores for purchase/sales
- SQL scripts are saved under:
  - `%LOCALAPPDATA%/AsapErpClone/Sql/*.sql`

## Running locally

This app targets WPF and must be built on Windows with .NET 8 SDK installed.

```bash
dotnet restore
dotnet build AsapErpClone.sln
dotnet run --project src/AsapErpClone.Wpf/AsapErpClone.Wpf.csproj
```

## JSON -> SQL Server migration plan

When you are ready to move to SQL Server:

1. Keep `moduleId` values unchanged (they are stable logical keys).
2. Use generated SQL scripts as initial table definitions.
3. Replace `JsonRecordStore` with a repository backed by EF Core / Dapper.
4. Keep UI + schema contracts the same; only swap persistence implementation.
5. Optionally write a one-time import utility to load existing JSON rows into SQL tables.

## Notes

- Not every module currently has a hand-crafted schema; if a schema is missing, the app auto-generates a default generic schema so work can continue.
- This is a functional starter, not a complete production parity clone yet.
- Transaction posting is intentionally simple and deterministic for migration readiness; it can be extended later into approval/status workflows.
- Header + line-item structure now aligns better with a future SQL Server header/detail table design.
