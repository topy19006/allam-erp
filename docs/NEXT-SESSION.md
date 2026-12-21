# Next session - silk screen section

Last update: 2026-12-21 20:16 (Africa/Cairo)

## State

| Item | Status |
| --- | --- |
| Revert of the wrong-reference silk work | done, CI green |
| `SilkScreenCosting` + `PrintingJobAccounting` (Domain) | done, 11 tests green |
| `SilkScreenService` (create/update/status/production/settle/delete/list) | done, 7 SQLite tests green |
| Silk section screen (`SilkScreenView` + VM, KPIs/filters/7 tabs/table/cards) | done, render verified (run 50852872237) |
| Job form (17 fields + order link + artwork upload + 8 editable cost inputs) | done |
| Job form redesign (dark calculator hero, margin ring, coloured tiers, loss banner) | approved by the user, implemented, last render 50864732869 |
| Calculator screen (11 inputs, break-even, 4 prices) | not started |
| Six flows UI, production log, settlement, material issue/cancel, soft delete + change_log | not started |
| A4 workshop ticket + collection receipt | not started |
| Financial report rule (standalone jobs only) | not started |
| Remaining 12 tabs of the old silk section | not started |

## Open items

1. GitHub Actions is blocked on the account (billing): every run fails at start with
   "The job was not started because recent account payments have failed or your spending limit
   needs to be increased". Nothing can be verified until it is fixed.
2. Once CI runs again, verify commit `062bec3` (cost bars drawn from the shares, hero numbers
   right aligned) with `ui-silk-job-sqlite.png` and `ui-silk-job-loss-sqlite.png`.
3. Then the remaining flows: material issue/cancel, A4 workshop ticket, collection receipt.
2. Branch / multi-branch work was requested and then cancelled by the user: SQLite, single branch.
2. Then the calculator screen with the 11 inputs, break-even and the four recommended prices.

## Notes from the section screen slice

- The shell content host no longer scrolls horizontally (`ShellWindow.xaml`); pages must fit and
  wide grids scroll inside themselves.
- `BoolToVis` is the built-in bool -> Visibility converter in `App.xaml`; `InverseBoolToVisibility`
  is the custom one. A missing resource kills the render and the workflow fails loudly.
- Silk demo data lives in `tools/AllamErp.UiSnapshot/Program.cs` (5 jobs + 2 settlements).

## Rules that must not be broken

- Zero invention: no field and no equation that is not in the old project
  (`docs/SILKSCREEN-PARITY.md` is the inventory, `calculations.rs` the only source of numbers).
- Every user-visible string in Arabic; numbers LTR-isolated; `decimal` only in financial paths.
- Nothing is delivered without green CI and a real render of the screen.
- Every new screen must be registered in both `NavigationService.Screens` and `UiRegistration`,
  and added to `.github/workflows/ui-screenshots.yml` capture + `expected` list.
