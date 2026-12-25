# Acceptance checklist

Verified 2026-12-25 against `tests/` (810 test methods). A criterion is marked
**covered** only when a named test exercises it; **no test** means the behaviour
may exist in code but nothing proves it — it is not marked done.

## Phase 0 — foundation

| Criterion | State | Evidence |
|---|---|---|
| `dotnet build` succeeds | covered by CI | `build-check.yml` / `ci.yml` on windows-latest |
| One-way layer dependencies | covered by project graph, no test | Shared ← Domain ← Application ← Infrastructure ← Wpf (`ProjectReference` chain); no architecture test asserts it |
| Login and permissions | covered | `Valid_credentials_return_a_session_with_permissions`, `Users_permissions_pin_and_policy_work_end_to_end`, `Saving_a_party_without_permission_is_blocked` |
| Audit log | covered | `Audit_retention_exports_before_it_trims`, `Hard_delete_needs_a_permission_a_reason_and_a_typed_name` |
| RowVersion test | covered | `RowVersion_rejects_a_stale_update_from_another_device` |
| Two devices on one LAN database | **no test** | RowVersion test simulates a stale update; no real two-device/LAN run recorded |
| Manual backup and restore | covered | `Restore_test_opens_the_backup_and_counts_its_rows`, `Scheduled_backup_runs_when_due_and_restore_requires_manager`, `Backup_encryption_round_trips_and_rejects_another_key` |

## Phase 1 — accounting core

| Criterion | State | Evidence |
|---|---|---|
| Unbalanced entries rejected | covered | `Unbalanced_entry_is_rejected` |
| Closed-period entries rejected | covered | `Posting_into_a_closed_period_is_rejected` |
| Sequential numbers under concurrency | covered | `Document_numbers_never_repeat_under_concurrency` |
| No partial posting | **no test** | no atomicity/rollback test found |
| Trial balance balanced after 200 entries | covered | `Trial_balance_stays_balanced_after_two_hundred_entries` |
| Reopening a period requires manager + reason | covered | `Reopening_a_period_needs_a_manager_and_a_reason` |

## Phase 2 — master data

| Criterion | State | Evidence |
|---|---|---|
| Customers/suppliers/items CRUD with soft delete | partially covered | `Soft_deleted_rows_disappear_from_every_query_that_forgets_the_filter`, `A_soft_deleted_sku_can_be_reused_by_a_new_item`; no single CRUD end-to-end test per entity |
| Search by name or SKU | **no test** | no search test found |
| Balances on the statement | covered | `Customer_statement_matches_the_customer_balance` |
| No units screen | covered by absence | no Units registration among the 168 screens (units follow department: `Units_follow_the_department_and_the_heading_names_the_unit`) |

## Phase 3 — sales / purchases

| Criterion | State | Evidence |
|---|---|---|
| Invoice total = net + addition + VAT | covered | `Invoice_total_equals_net_plus_addition_plus_vat`, `Total_equals_subtotal_plus_addition_plus_vat` |
| Quote-to-invoice keeps the quote price | covered | `Converting_a_quote_to_an_invoice_keeps_the_quoted_price` |
| Partial payment | partially covered | `Settlement_walks_from_unpaid_to_partial_to_fully_paid` (printing settlement); no partial invoice-payment test by that name |
| Excess payment | covered | `Excess_receipt_becomes_an_unallocated_customer_credit` |
| Receipt increases accepted quantity only | partially covered | `Partial_receipt_updates_only_what_arrived_and_leaves_the_rest_open`; accepted-vs-rejected split not named |
| Stock value equals the ledger | partially covered | `Inventory_reconciliation_reports_the_difference_with_the_ledger` (reports difference; equality assertion not named) |
| VAT return matches the ledger | covered | `Monthly_vat_report_matches_documents_against_the_ledger` |

## Phase 4 — production

| Criterion | State | Evidence |
|---|---|---|
| Multiple workers in one batch sheet | **no test** | no batch-sheet test found |
| Invalid row skipped with a reason | **no test** | — |
| Capacity guard | covered | `Capacity_guards_scheduling_and_maintenance_machines_cannot_be_scheduled` |
| Stage and order status update | **no test** by that name | status flows exist in services; no named test |
| Sewing order works without printing | **no test** | — |
| Wages never paid twice | **no test** | `Payroll_accrual_posts_once` covers accrual posting once, not wage payment duplication |

## Phase 5 — silk costing

| Criterion | State | Evidence |
|---|---|---|
| Costing examples match manual calculation | covered | `SilkScreenCosting` tests in Domain.Tests (e.g. `Fixed_setup_is_film_per_colour_plus_emulsion_per_screen`) |
| Fixed setup separated | covered | `Fixed_setup_is_film_per_colour_plus_emulsion_per_screen` |
| Piece/thousand/batch conversions correct | partially covered | `Direct_consumption_per_thousand_pieces_is_converted_explicitly`, `Unit_conversion_is_used_to_reach_the_base_unit`; batch conversion not named |
| Waste and wage work in both modes | partially covered | `Cost_per_good_piece_includes_waste_materials`, `Waste_is_an_input_and_zero_means_no_waste_line`; both-modes wage not named |
| Due uses printed quantity when present | covered | `Amount_due_prefers_printed_quantity`, `Printed_quantity_wins_over_required_quantity` |
| Full cycle material receipt → collection on two devices | **no test** | single-device service tests only |

## Phase 6 — payroll

| Criterion | State | Evidence |
|---|---|---|
| Net pay matches the formula | covered | `Payroll_net_subtracts_deductions`, `Payroll_net_is_floored_at_zero` |
| Monthly salary does not repeat with piecework | partially covered | `Piece_worker_has_no_base_salary_or_absence_deduction`; mixed monthly+piecework repeat not named |
| Payroll entry balanced | covered | `Payroll_tax_and_insurance_come_from_the_settings_and_balance_the_entry` |
| Locked payroll cannot be edited | **no test** by that name | lock exists in service; no named test |

## Phase 7 — reports / assets

| Criterion | State | Evidence |
|---|---|---|
| Reports match the ledger | partially covered | `Ledger_closes_on_the_same_balance_the_trial_balance_shows`, VAT/inventory reconciliation tests; not every report |
| Bank reconciliation suggests matches ±5 days, manual confirm | partially covered | `Bank_reconciliation_matches_by_amount_and_posts_the_difference`; ±5-day suggestion window not named |
| Adjustment difference posts an entry | covered | same bank-reconciliation test (posts the difference) |
| Monthly depreciation never exceeds depreciable value | partially covered | `Fixed_asset_depreciates_once_per_month_and_book_value_moves`; cap at depreciable value not named |

## Phase 8 — licensing / install

| Criterion | State | Evidence |
|---|---|---|
| Valid key works | covered | `A_code_issued_by_the_panel_activates_the_same_machine`, `license-e2e.yml` |
| Expired key → read-only with export and backup | partially covered | `Rolling_the_clock_back_more_than_a_day_makes_the_license_read_only`, `An_expired_code_is_rejected`; export/backup while read-only not named |
| Clean-machine install | covered by CI | `installer-verify.yml` |
| Three devices together | **no test** | — |
| Restore works | covered | `Restore_test_opens_the_backup_and_counts_its_rows` + design-backup check in ui-screenshots |
