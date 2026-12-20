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
