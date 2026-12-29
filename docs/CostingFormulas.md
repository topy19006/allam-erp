# Costing formulas

All formulas live in `AllamErp.Domain.Calculators`. The UI only displays their result.

## Printing job (`PrintingCostingService`)

- Ink grams per piece = print area (cm²) × coverage % × grams per cm².
  If the user enters direct consumption per 1000 pieces, it is converted explicitly: grams/piece = value ÷ 1000.
- Ink cost per piece = grams/piece ÷ 1000 × price per kg.
- Fixed setup = film cost × number of colours + emulsion cost × number of screens.
- Variable cost per piece = ink + piece wage + energy + solvents + recorded operating expenses.
- Job total cost = fixed setup + variable per piece × quantity + waste materials cost.
- Cost per good piece = job total cost ÷ good delivered pieces (waste included).
- Break-even quantity = fixed setup ÷ (sale price per piece − variable cost per piece).

## Wages (`WageCalculator`)

- Piece wage = eligible quantity × stage rate, where eligible = good quantity − defect quantity when the
  "deduct defects" setting is on, floored at zero.
- Monthly fixed salary is never recomputed from production logs.
- Net pay = base + piecework + overtime + allowance + bonus − loan − absence − other deductions (floored at zero).

## Inventory (`WacCalculator`)

- New average = (old quantity × old average + accepted quantity × landed unit cost) ÷ total quantity.

## Invoices (`InvoiceCalculator`)

- Line net = quantity × price − line discount (line discount cannot exceed the line value).
- Invoice discount is distributed proportionally over line nets; the rounding remainder goes to the last line.
- Tax base = line nets after discounts + taxable addition. VAT is computed per line rate.
- Total = subtotal + addition + VAT. Rounding is applied to the final line net, the tax and the total only.

## DTF (`DtfCosting`)

- Gross film length = net length ÷ (1 − defect %). Ink and powder are charged on the gross printed area.
- Materials = film + CMYK ink + white ink + powder (+ the blank when the pieces are ours) + waste %.
- Press electricity is a line of its own and is included in expenses. The lines always add up to the total.
- Every line scales with the order quantity (film area, pieces or print hours), so the only fixed cost is the
  per-sheet handling of the order. Break-even quantity = that fixed part ÷ (price per transfer − variable per
  transfer); it is not the whole labour line divided by contribution.
- Cost per cm² is charged on the printed area that was paid for, defects included.
- Negative prices or negative cost inputs are rejected (`DomainException`), never silently accepted.

## Sublimation (`SublimationCosting`)

- Consumed metres = delivered metres + waste metres.
- Materials are charged on the delivered metres and the waste line carries the waste metres, once. Charging
  materials on consumed metres and then adding a waste line counts the waste twice.
- Labour, cutting, electricity, maintenance, rent and depreciation are charged per delivered metre.
- "Cost if the fabric were ours" adds the fabric only when the fabric is the customer's; when it is ours the
  figure equals the total. The delta is the fabric money that swings either way.

## Precision

- Every money value is rounded once, to 4 decimals (`RoundingPolicy.Money`), inside the calculation.
  Two decimals are for display only. The cost sheet and the journal entry must land on the same piastre.
- Percentages keep 2 decimals; quantities keep 3.

## Silk screen calculator (`SilkScreenCosting`)

- The selling price is optional. Without it the calculator still returns the cost per piece, the job cost,
  break-even and the recommended prices for each margin level, and reports `HasSellingPrice = false`.
  Profit and margin are then left empty on screen, not shown as zero.
- A job that costs money and brings nothing is a full loss (−100 %).

## Operation mode (`OperationModeCosting`)

- A negative quantity, price, cost line, machine rate or waste percent is rejected with a clear Arabic
  message. It is never coerced to zero, because a silent zero hides an input mistake.

## Margin

- Margin is always on the selling price: margin % = profit ÷ revenue.
- A job that carries cost and no revenue is a full loss (−100 %), not a 0 % margin. When revenue and cost are
  both zero the margin is 0.
- The margin ladder (`MarginLadderCalculator`) is the reverse calculator: price = cost ÷ (1 − margin). It stops
  at the highest safe margin (99 %) and shows the 100 % row as theoretical with no price; it does not emit rows
  above the safe margin.

## Measuring the engine

`tools/Allam.CostBench` runs every cost engine on fixed scenarios (realistic order, defects, waste, decimals,
large numbers, zero and negative input) and prints the results as JSON. `reference/check.py` recomputes the
money fields from these formulas with exact decimal arithmetic and lists any mismatch.

```
dotnet run --project tools/Allam.CostBench -- --json > /tmp/cost.json
python3 tools/Allam.CostBench/reference/check.py /tmp/cost.json
```
