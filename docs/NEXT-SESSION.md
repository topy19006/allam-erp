# Next session

Last update: 2026-12-25 (Africa/Cairo) — verified against code on `main` (af86f79).
The previous version (2026-12-21) listed silk items as "not started" that have
since been implemented; this file now reflects the code, with evidence names.

## Silk screen section — state

| Item | Status | Evidence in code |
| --- | --- | --- |
| Revert of the wrong-reference silk work | done | — |
| `SilkScreenCosting` + `PrintingJobAccounting` (Domain) | done | `src/AllamErp.Domain/Calculators/SilkScreenCosting.cs` |
| `SilkScreenService` (create/update/status/production/settle/delete/list) | done | `SilkScreenService.cs` (+ `.Flow.cs`, `.Extras.cs`, `.Department.cs` partials) |
| Silk section screen (KPIs/filters/tabs/table/cards) | done | `SilkScreenView` + `SilkScreenViewModel`, registered `Silk` |
| Job form + v2 (dark rail, margin ring, cost bar, price ruler) | done | `SilkJobFormView`/`SilkOrderFormView` + view models |
| Calculator screen (inputs, break-even, recommended prices) | done | `SilkCalculatorView` + `SilkCalculatorViewModel`, captured in ui-screenshots (`ui-29-silk-calculator.png`) |
| Six flows UI: production log, settlement, material issue/return, soft delete + change log | done | `LogProductionAsync`, `SettleAsync`/`SettleAndCloseAsync`, `IssueMaterialsAsync`/`ReturnMaterialsAsync`/`ListMaterialIssuesAsync`, `DeleteAsync`, `GetChangeLogAsync` + `SilkChangeLogView`, `SilkMaterialsView` |
| A4 workshop ticket + collection receipt | done | `SilkTicketView` (`GetTicketAsync`), `SilkReceiptView` (`GetReceiptAsync`); ticket captured (`ui-27-silk-ticket.png`) |
| Financial report rule (standalone jobs only) | done | `SilkFinancialRule.cs`, `ProfitabilityService.StandaloneFinancialAsync`; test `Standalone_financial_totals_skip_linked_cancelled_and_deleted_jobs` |
| Remaining tabs of the old silk section | done as screens | `SilkScreensView`, `SilkTechView`, `SilkQualityView`, `SilkProfitView`, `SilkMaterialsView`, `SilkChangeLogView`, `SilkReceiptView`, `SilkTicketView`, `SilkCalculatorView` — all registered under `Navigation/Registrations/Silk*Screen.cs` |

## Open items

1. Screenshot coverage: 168 registered screens, `ui-screenshots.yml` hand-captures
   33 of them. The snapshot tool already supports `--manifest` (all registrations
   + variants); the workflow now also captures the full manifest and checks every
   expected file exists. Screens that fail to render are reported by name in
   `app-shots/manifest-report.txt` instead of being silently skipped.
2. Decisions still open are tracked in `docs/OpenDecisions.md` (payroll tax/insurance
   figures need the accountant, QuestPDF license basis, ETA eSeal certificate,
   customer credit-balance settlement against later invoices). WAC is the locked
   inventory valuation (owner decision 2026-12-25: do the best; WAC stays).
3. Branch / multi-branch work was requested and then cancelled by the owner:
   SQLite, single branch. (`BranchesView` exists in the UI; do not expand it
   without a new owner decision.)
4. No delivery-date field exists in the old `PrintingJob` struct, so the summary
   strip has none (zero-invention rule below).

## Notes

- The shell content host does not scroll horizontally (`ShellWindow.xaml`); pages
  must fit and wide grids scroll inside themselves.
- `BoolToVis` is the built-in bool -> Visibility converter in `App.xaml`;
  `InverseBoolToVisibility` is the custom one. A missing resource kills the render
  and the workflow fails loudly.
- Silk demo data lives in `tools/AllamErp.UiSnapshot/Program.cs` (`SeedDemoAsync`).
- GitHub Actions billing block (2026-12-21) is resolved: the repo is public and
  runs work.

## Rules that must not be broken

- Zero invention: no field and no equation that is not in the old project
  (`docs/SILKSCREEN-PARITY.md` is the inventory, `calculations.rs` the only source of numbers).
- Every user-visible string in Arabic; numbers LTR-isolated; `decimal` only in financial paths.
- Nothing is delivered without green CI and a real render of the screen.
- Every new screen must be registered in `Navigation/Registrations/` (168 screens
  at last count) — the ui-screenshots manifest step then picks it up automatically
  and fails if its capture is missing.
