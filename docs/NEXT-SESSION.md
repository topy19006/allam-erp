# Next session - silk screen section

Last update: 2026-12-21 18:45 (Africa/Cairo)

## State

| Item | Status |
| --- | --- |
| Revert of the wrong-reference silk work | done, CI green |
| `SilkScreenCosting` + `PrintingJobAccounting` (Domain) | done, 11 tests green |
| `SilkScreenService` (create/update/status/production/settle/delete/list) | done, 7 SQLite tests green |
| Silk section screen (`SilkScreenView` + VM, KPIs/filters/7 tabs/table/cards) | code pushed, render under verification |
| Job form (17 fields + automatic number + live calculator) | not started |
| Calculator screen (11 inputs, break-even, 4 prices) | not started |
| Six flows UI, production log, settlement, material issue/cancel, soft delete + change_log | not started |
| A4 workshop ticket + collection receipt | not started |
| Financial report rule (standalone jobs only) | not started |
| Remaining 12 tabs of the old silk section | not started |

## Open items

1. Verify render run of commit `d05e3b0`: five KPI cards visible, status column fully inside the
   table, no horizontal scrolling of the page (scrolling inside the grid only).
2. Send the clean screenshot to main.
3. Build the job form: 17 fields from `docs/SILKSCREEN-PARITY.md`, automatic
   `PRINT-YYYYMMDD-HHMMSS` number, live figures from `SilkScreenCosting`.
4. Then the calculator screen with the 11 inputs, break-even and the four recommended prices.

## Rules that must not be broken

- Zero invention: no field and no equation that is not in the old project
  (`docs/SILKSCREEN-PARITY.md` is the inventory, `calculations.rs` the only source of numbers).
- Every user-visible string in Arabic; numbers LTR-isolated; `decimal` only in financial paths.
- Nothing is delivered without green CI and a real render of the screen.
- Every new screen must be registered in both `NavigationService.Screens` and `UiRegistration`,
  and added to `.github/workflows/ui-screenshots.yml` capture + `expected` list.
