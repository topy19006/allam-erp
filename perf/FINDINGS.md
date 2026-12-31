# قياس زمن فتح الشاشات — النتيجة لحد دلوقتي

تشغيل القياس: https://github.com/topy19006/allam-erp/actions/runs/53042978368
الفرع: `perf/screen-timing` · الملفات الخام: فرع `perf/screens-53042978368`

## اللي اتقاس

١٦٣ شاشة فيها صفوف. ١١ شاشة من غير جداول (Activation، Approvals، DesignLibrary، FinancialReport، HrContracts، RegistrationMarkers، SeparationPreferences، SeparationRecovery، SilkReceipt، SilkTicket، SystemStatus) ما اتقاستش — القياس بيقف عند «الأرقام ظهرت»، وهي مالهاش أرقام.

| المقياس | ١٢ فاتورة | ٢٠٠٠ فاتورة |
|---|---|---|
| الوسيط | 727ms | 719ms |
| أبطأ شاشة | ProductionStages 1290ms | ProductionStages 1425ms |
| أبطأ ٥ | ProductionStages 1290 · ReportStockAging 1097 · SewingOrders 1093 · Stock 1084 · Printing 1077 | ProductionStages 1425 · StockReports 1215 · CustomerFabricCustody 1196 · SewingOrders 1196 · ReportStockAging 1188 |

الشاشة اللي صفوفها كبرت من ١٥ لـ٥٠٠ (PaperCenter): **873 → 923ms** (+50ms).

الشاشات اللي عدد صفوفها كبر فعلًا مع الداتا: PaperCenter 15→500 · EtaInvoicing 17→300 · CreditNotes 17→200 · PartyStatement 6→144 · SalesInstallments 9→100 · SalesReturnsQuality 17→100 · Invoice 15→80 · CustomerStatement 6→54 · InvoiceEditor 4→30.

## الاستنتاج

**الداتا الكبيرة مابتعملش فرق (727 → 719).** يعني التكلفة **ثابتة في كل شاشة**، مش في الصفوف ولا في الاستعلامات.

**N+1:** مسح الكود بمطابقة أقواس دقيقة (جسم اللوب نفسه) لقى **صفر** استعلام جوه لوب في مسار قراءة. اللي لقيناه كله في مسارات كتابة/دمج: `PartiesQueryService.Extras.cs:363` (دمج طرفين)، `InventoryService.Reservations.cs:179`، `VoucherService.cs:73`. المرشحين اللي طلعوا في المسح الأول (Employees، CustomerFabricCustody) طلعوا false positives — الاستعلام بعد اللوب، مش جواه.

## الكاش

`NavigationService.HasReload` بيقبل حالتين: `IReloadableScreen` (٧ شاشات) **أو** أي ViewModel عندها `public Task LoadAsync()` — ودي ١٣٣ ViewModel.
`MaxCachedScreens = 8` (LRU). يعني أي تنقّل بعد ٨ شاشات بيعيد البناء من الصفر: scope جديد + DbContext جديد + ViewModel جديد + شجرة XAML كاملة.

## اللي لسه مش مقيس (اتلغى بسبب طابور رانرز)

1. **زيارة من الكاش (HIT) مقابل بناء كامل** — الكود على الفرع بيطبع `HIT|<screen>|<ms>` لكل شاشة.
2. **الذاكرة عند كاش ٨ / ١٦ / ٢٤** — بيطبع `MEM|<limit>|<workingSetMB>|<managedMB>`.
3. **تقسيم الزمن**: create / data+tree / layout / render — بيطبع `PROF|<screen>|<create>|<total>|<layout>|<render>|<items>`.
4. **عدد استعلامات SQL لكل شاشة** — بيطبع `queries-2000.tsv` من لوج EF.

كل ده محتاج تشغيل واحد للـworkflow `perf-screens` لما الطابور يفضى.
