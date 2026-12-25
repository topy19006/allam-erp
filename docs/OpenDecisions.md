# Open Decisions

Items that change a calculation or the data model and must be confirmed by the owner before being locked.
Last verified against code: 2026-12-25 (`main` af86f79).

## Locked

1. **Inventory valuation — WAC locked (owner, 2026-12-25).** Weighted average is
   implemented (`WacCalculator.cs`: "FIFO is deferred, CostLayers stay unused")
   and the owner decided to keep the best running method: WAC stays, FIFO is not
   activated, and the `CostLayers` table is not removed.
2. **Printing as an independent department.** Implemented with an optional link to a
   production order (`PrintingJobs.ProductionOrderId` nullable). Confirmed by the owner on 2026-12-20.
3. **Minimum printing order quantity (200).** Implemented as a setting with a logged
   administrative override.

## Still open

4. **Customer credit balance settlement.** Overpayment produces an unallocated credit
   balance (`Customer.CreditBalance`, receipt voucher; see `VoucherService.cs`,
   `SalesService.Allocation.cs`, `PrintingService.cs`). Code evidence shows the
   balance is only ever increased and displayed (`CustomerStatementViewModel`);
   consuming it against later invoices still needs owner confirmation of the workflow.
5. **E-invoice (ETA) — built, certificate pending.** The pipeline is implemented
   (`src/AllamErp.Infrastructure/Eta/EtaInvoicingService.cs`, `EtaSigner.cs`,
   `EtaInvoicingView`; see `docs/EtaInvoicing.md`). What is missing is the eSeal
   certificate and a preprod trial; until then submission stays unconfigured.
6. **شرائح ضريبة كسب العمل والتأمينات.** القيم الافتراضية شرائح القانون المصري
   الحالية وكلها إعدادات (`Payroll.IncomeTaxBrackets`, `Payroll.IncomeTaxAnnualExemption`,
   `Payroll.SocialInsuranceEmployeePct`, `Payroll.SocialInsuranceEmployerPct`,
   `Payroll.SocialInsuranceMaxWage`). محتاج تأكيد المحاسب على الأرقام المعمول بيها،
   خصوصًا حد الأجر التأميني.
7. **QuestPDF license basis.** Code sets `QuestPDF.Settings.License = LicenseType.Community`
   (e.g. `ArabicFonts.cs`, `SalesDocuments.cs`) — a technical setting, not proof of
   eligibility. The basis must be confirmed and recorded here before first commercial
   distribution (see README licensing notes).
