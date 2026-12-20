# Acceptance checklist

| Phase | Acceptance criteria | State |
|---|---|---|
| 0 | `dotnet build` succeeds; one-way layer dependencies; login and permissions; audit log; RowVersion test; two devices on one LAN database; manual backup and restore | in progress |
| 1 | Unbalanced or closed-period entries rejected; sequential numbers under concurrency; no partial posting; trial balance balanced after 200 entries; reopening a period requires a manager and a reason | not started |
| 2 | Customers/suppliers/items CRUD with soft delete; search by name or SKU; balances on the statement; no units screen | not started |
| 3 | Invoice total = net + addition + VAT; quote-to-invoice keeps the quote price; partial and excess payment; receipt increases accepted quantity only; stock value equals the ledger; VAT return matches the ledger | not started |
| 4 | Multiple workers in one batch sheet; invalid row skipped with a reason; capacity guard; stage and order status update; sewing order works without printing; wages never paid twice | not started |
| 5 | Costing examples match manual calculation; fixed setup separated; piece/thousand/batch conversions correct; waste and wage work in both modes; due uses printed quantity when present; full cycle from material receipt to collection on two devices | not started |
| 6 | Net pay matches the formula; monthly salary does not repeat with piecework; payroll entry balanced; a locked payroll cannot be edited | not started |
| 7 | Reports match the ledger; bank reconciliation suggests matches within ±5 days then allows manual confirmation; adjustment difference posts an entry; monthly depreciation never exceeds depreciable value | not started |
| 8 | Valid key works, expired key switches to read-only with export and backup; clean-machine install; three devices together; restore works | not started |
