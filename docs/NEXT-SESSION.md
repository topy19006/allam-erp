# Next session - silk screen section

Last update: 2026-12-21 21:53 (Africa/Cairo)

## State

| Item | Status |
| --- | --- |
| Revert of the wrong-reference silk work | done, CI green |
| `SilkScreenCosting` + `PrintingJobAccounting` (Domain) | done, 11 tests green |
| `SilkScreenService` (create/update/status/production/settle/delete/list) | done, 7 SQLite tests green |
| Silk section screen (`SilkScreenView` + VM, KPIs/filters/7 tabs/table/cards) | done, render verified (run 50852872237) |
| Job form (17 fields + order link + artwork upload + 8 editable cost inputs) | done |
| Job form v2 (dark rail on the right, 158px ring, flat cost bar, LTR price ruler, 2-column order card) | approved by the user, implemented, render 50883659480 green |
| Calculator screen (11 inputs, break-even, 4 prices) | not started |
| Six flows UI, production log, settlement, material issue/cancel, soft delete + change_log | not started |
| A4 workshop ticket + collection receipt | not started |
| Financial report rule (standalone jobs only) | not started |
| Remaining 12 tabs of the old silk section | not started |

## Latest visual pass (run 50883659480)

- Columns: rail 320px fixed on the right, form takes the rest (~500px).
- Order card is 2 columns x 3 rows so no field truncates; spec card stays 4 columns.
- Combos (`BareCombo`) are transparent inside the field shell; `ComboIcon` uses
  `HorizontalAlignment="Left"` because RTL mirrors it to the physical right.
- Ruler: `RulerWidth = 288`, chip packing in `BuildRuler` prevents overlap, and the
  break-even label jumps above the axis when it would touch the price pin label.
- Notes card fills the column height; the artwork drop zone stays a fixed 132px square.
- Open: the design card still reads a bit empty in a tall window (cosmetic only).

## Open items

1. GitHub Actions is blocked on the account (billing): every run fails at start with
   "The job was not started because recent account payments have failed or your spending limit
   needs to be increased". FIXED: the repo is public now and runs work again.
   - Code state matches the screenshot the user approved: the bar change was reverted in `6ba370a`.
   - Mockup v2 (full-height dark rail, margin ring, segmented cost bar, price ruler, compact
     3-column form) is with the user for approval. Source: `/downloads/mockups/gen_v2.py` ->
     `silk-job-v2-profit.png` / `silk-job-v2-loss.png`. The price ruler must stay one linear
     scale drawn as SVG with explicit coordinates.
   - No delivery date field exists in the old `PrintingJob` struct, so the summary strip has none.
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
