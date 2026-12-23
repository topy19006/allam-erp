# Open Decisions

Items that change a calculation or the data model and must be confirmed by the owner before being locked.

1. **Inventory valuation.** Weighted average (WAC) is implemented as the MVP default and FIFO is deferred
   (`CostLayers` exists but is not used). Confirm WAC as the locked decision.
2. **Customer credit balance.** Invoice-level overpayment is rejected; a payment that exceeds the amount due on
   a printing job or customer account produces an unallocated credit balance represented through a receipt
   voucher and `Customer.CreditBalance`. The representation is implemented, the settlement workflow with later
   invoices still needs confirmation.
3. **Printing as an independent department.** Implemented as an independent department with an optional link to a
   production order (`PrintingJobs.ProductionOrderId` nullable). Confirmed by the owner on 2026-12-20.
4. **E-invoice (ETA).** Deferred until an eSeal certificate exists. Not implemented.
5. **Minimum printing order quantity (200).** Implemented as a setting with a logged administrative override.

6. **FIFO مقابل WAC (القسم ٢، بند ٢٩).** WAC شغال ومثبَّت كما هو، و`CostLayers` موجودة وغير مستخدمة.
   القرار النهائي لمحمد لسه معلّق؛ لحد ما يقرر: مفيش تفعيل لـFIFO ومفيش شيل للجداول.
7. **شرائح ضريبة كسب العمل والتأمينات (القسم ٢، بنود ٣٧-٣٨).** القيم الافتراضية شرائح القانون المصري
   الحالية وكلها إعدادات (`Payroll.IncomeTaxBrackets`, `Payroll.IncomeTaxAnnualExemption`,
   `Payroll.SocialInsuranceEmployeePct`, `Payroll.SocialInsuranceEmployerPct`, `Payroll.SocialInsuranceMaxWage`).
   محتاج تأكيد المحاسب على الأرقام المعمول بيها، خصوصًا حد الأجر التأميني.
