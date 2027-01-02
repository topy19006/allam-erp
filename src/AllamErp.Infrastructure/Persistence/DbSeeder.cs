using System.Security.Cryptography;
using AllamErp.Application.Abstractions;
using AllamErp.Application.Services;
using AllamErp.Domain.Entities;
using AllamErp.Shared;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Infrastructure.Persistence;

/// <summary>
/// First-run data: roles, the default admin (password must be changed at first login),
/// the chart of accounts with its mappings, warehouses, stages, shifts and the fiscal year.
/// Idempotent: it only runs when the database has no roles yet.
/// </summary>
public sealed class DbSeeder
{
    public const string DefaultAdminUserName = "admin";

    /// <summary>
    /// بند ٦: مفيش كلمة سر مدير ثابتة معروفة. الحساب بيتعمل بكلمة سر عشوائية مش معروفة لأي حد،
    /// والبرنامج بيطلب من صاحب الجهاز يعيّن كلمة السر عند أول تشغيل (FirstRunSetupService).
    /// </summary>
    public static string GenerateInitialPassword()
    {
        const string alphabet = "ABCDEFGHJKLMNPQRSTUVWXYZabcdefghijkmnpqrstuvwxyz23456789@#$%";
        var bytes = RandomNumberGenerator.GetBytes(20);
        var buffer = new char[20];
        for (var i = 0; i < buffer.Length; i++) buffer[i] = alphabet[bytes[i] % alphabet.Length];
        return new string(buffer);
    }

    private readonly AppDbContext _db;
    private readonly IPasswordHasher _hasher;
    private readonly IClock _clock;

    /// <summary>علامة أول تشغيل اللي بتخلي شاشة الدخول تطلب تعيين كلمة سر المدير.</summary>
    public const string FirstRunSettingKey = "Security.FirstRunPending";

    public DbSeeder(AppDbContext db, IPasswordHasher hasher, IClock clock)
    {
        _db = db;
        _hasher = hasher;
        _clock = clock;
    }

    public async Task SeedAsync(CancellationToken cancellationToken = default)
    {
        await SeedRolesAndAdminAsync(cancellationToken);
        await SeedSettingsAsync(cancellationToken);
        await SeedChartOfAccountsAsync(cancellationToken);
        await SeedAccountingIntegrityAsync(cancellationToken);
        await SeedWarehousesAndStagesAsync(cancellationToken);
        await SeedFiscalYearAsync(cancellationToken);
        await SeedPayrollTaxBracketsAsync(cancellationToken);
        await SeedDtfAsync(cancellationToken);
        await SeedWarehouseTreeAsync(cancellationToken);
        await SeedDemoDepartmentOrdersAsync(cancellationToken);
    }

    /// <summary>
    /// شجرة المخازن من أول تشغيل: مخزن مركزي واحد، وتحته مخازن الأقسام الأربعة والتام والهالك.
    /// من غيرها شاشة المخازن بتفتح على ملاحظة «اضبط الشجرة» — ومحمد مش هيقراها، هيفتكر البرنامج بايظ.
    /// بتربط بس اللي ملوش أب، فمخزن ظبطه المستخدم بنفسه مبيتلمسش.
    /// </summary>
    private async Task SeedWarehouseTreeAsync(CancellationToken cancellationToken)
    {
        var central = await _db.Warehouses.FirstOrDefaultAsync(
            w => !w.IsDeleted && w.Kind == WarehouseKinds.Central, cancellationToken);
        if (central is null)
        {
            central = new Warehouse { Code = "CENTER", NameAr = "المخزن المركزي", Kind = WarehouseKinds.Central };
            _db.Warehouses.Add(central);
            await _db.SaveChangesAsync(cancellationToken);
        }

        // مخزن أمانة العملاء: قماش العميل بيتجرد لوحده ومش في قيمة المخزون. وجوده متسجل
        // هنا مرة واحدة، عشان شاشة ضبط الشجرة وشاشة المخازن وفلاتر المخزن كلهم يقرأوا
        // نفس السجل — قبل كده كان سطر ثابت في كود الشجرة، فماكانش بيتعرّف ولا بيتفلتر.
        var custody = await _db.Warehouses.FirstOrDefaultAsync(
            w => !w.IsDeleted && w.Kind == WarehouseKinds.Custody, cancellationToken);
        if (custody is null)
        {
            _db.Warehouses.Add(new Warehouse
            {
                Code = "CUSTODY",
                NameAr = "أمانة عملاء",
                Kind = WarehouseKinds.Custody,
                ParentWarehouseId = central.Id
            });
            await _db.SaveChangesAsync(cancellationToken);
        }

        var orphans = await _db.Warehouses
            .Where(w => !w.IsDeleted && w.ParentWarehouseId == null && w.Id != central.Id)
            .ToListAsync(cancellationToken);

        var linked = 0;
        foreach (var warehouse in orphans)
        {
            if (!WarehouseKinds.IsDepartmentKind(warehouse.Kind) && !WarehouseKinds.IsCentralOwned(warehouse.Kind))
                continue;

            warehouse.ParentWarehouseId = central.Id;
            linked++;
        }

        if (linked > 0) await _db.SaveChangesAsync(cancellationToken);
    }

    /// <summary>
    /// بيانات تجريبية لأقسام الإنتاج — بتشتغل بس لما <c>ALLAM_DEMO_DATA=1</c>
    /// (أداة اللقطات بتظبطه). مش بتتحط في تنصيب حقيقي عشان مايتخلقش أوامر وهمية عند العميل.
    /// </summary>
    private async Task SeedDemoDepartmentOrdersAsync(CancellationToken cancellationToken = default)
    {
#if DEBUG
        // بيانات الديمو بتتزرع في بناء التطوير بس. في Release السطر ده بيتشال من الكومبايل،
        // فحتى لو حد حط ALLAM_DEMO_DATA=1 على جهاز عميل، مفيش أوامر وهمية هتتدخل في أرقامه.
        if (Environment.GetEnvironmentVariable("ALLAM_DEMO_DATA") != "1") return;
#else
        return;
#endif
        if (await _db.Set<DtfOrder>().AnyAsync(cancellationToken)) return;

        var today = DateOnly.FromDateTime(_clock.UtcNow);
        var customer = await _db.Set<Customer>().OrderBy(c => c.Id).FirstOrDefaultAsync(cancellationToken);
        if (customer is null)
        {
            customer = new Customer { Code = "C-DEMO", Name = "عميل تجريبي" };
            _db.Set<Customer>().Add(customer);
            await _db.SaveChangesAsync(cancellationToken);
        }

        for (var i = 1; i <= 2; i++)
        {
            _db.Set<DtfOrder>().Add(new DtfOrder
            {
                OrderNumber = $"DTF-DEMO-{i:00}",
                CustomerId = customer.Id,
                JobName = i == 1 ? "تيشيرت أمامي" : "ظهر جاكيت",
                QtyRequired = i * 40,
                Department = Departments.Dtf,
                Mode = OperationMode.PrintForOthers,
                MachineOwned = true,
                CreatedAt = _clock.UtcNow,
                DueDate = today.AddDays(3 + i),
                Status = "new"
            });
        }

        for (var i = 1; i <= 2; i++)
        {
            _db.Set<SublimationOrder>().Add(new SublimationOrder
            {
                OrderNumber = $"SUB-DEMO-{i:00}",
                CustomerId = customer.Id,
                DesignName = i == 1 ? "بانر ٢×١" : "قماش رياضي",
                Department = Departments.Sub,
                Mode = OperationMode.PrintForOthers,
                MachineOwned = true,
                OrderDate = today.AddDays(-i),
                DueDate = today.AddDays(4 + i),
                CreatedAt = _clock.UtcNow,
                Status = "new"
            });
        }

        for (var i = 1; i <= 2; i++)
        {
            _db.Set<PrintingJob>().Add(new PrintingJob
            {
                JobNumber = $"SLK-DEMO-{i:00}",
                CustomerId = customer.Id,
                DesignName = i == 1 ? "لوجو صدر" : "نص ظهر",
                QtyRequired = i * 60,
                Department = Departments.Silk,
                Mode = OperationMode.PrintForOthers,
                MachineOwned = true,
                Status = "prep"
            });
        }

        for (var i = 1; i <= 2; i++)
        {
            _db.Set<ProductionOrder>().Add(new ProductionOrder
            {
                OrderNumber = $"SWG-DEMO-{i:00}",
                CustomerId = customer.Id,
                ProductName = i == 1 ? "قميص رجالي" : "تيشيرت أطفال",
                Qty = i * 50,
                Department = Departments.Sewing,
                Mode = OperationMode.CmtForOthers,
                MachineOwned = true,
                OrderDate = today.AddDays(-i),
                DueDate = today.AddDays(5 + i),
                Status = "new"
            });
        }

        await _db.SaveChangesAsync(cancellationToken);
    }

    /// <summary>
    /// قسم DTF: إعدادات القسم + طابعة وخامات ومعدلات استهلاك ومكبس كنقطة بداية.
    /// كل الأرقام دي بيانات قابلة للتعديل — مش ثوابت في الكود، والتكلفة بتتحسب من اللي المستخدم مسجله.
    /// </summary>
    private async Task SeedDtfAsync(CancellationToken cancellationToken)
    {
        var dtfSettings = new (string Key, string Value, string Type)[]
        {
            (DtfSettingKeys.SideMarginCm, "1", "decimal"),
            (DtfSettingKeys.TopBottomMarginCm, "1.5", "decimal"),
            (DtfSettingKeys.DesignGapCm, "0.5", "decimal"),
            (DtfSettingKeys.MaxSheetLengthM, "5", "decimal"),
            (DtfSettingKeys.DefectRatePct, "0", "decimal"),
            (DtfSettingKeys.HandlingMinPerSheet, "5", "decimal"),
            (DtfSettingKeys.HandlingMinPerPiece, "0.25", "decimal"),
            (DtfSettingKeys.LabourRatePerHour, "50", "decimal"),
            (DtfSettingKeys.RentPerMonth, "0", "decimal"),
            (DtfSettingKeys.MonthlyMachineHours, "160", "decimal"),
            (DtfSettingKeys.OutsourcePerHour, "0", "decimal"),
            (DtfSettingKeys.DefaultMode, "print_for_others", "string"),
            (DtfSettingKeys.DefaultQualityMode, DtfQualityMode.Normal, "string")
        };

        var existingSettings = await _db.AppSettings.Select(s => s.Key).ToListAsync(cancellationToken);
        foreach (var (key, value, type) in dtfSettings)
        {
            if (existingSettings.Contains(key)) continue;
            _db.AppSettings.Add(new AppSetting { Key = key, Value = value, DataType = type });
        }

        // نسبة العيوب كانت بتتزرع ٣٪ وتزوّد خامات كل أمر من غير ما حد يدخلها.
        // بقت صفر، والقيمة القديمة (٣ بالظبط) بتتصفّر مرة واحدة بس — أي رقم تاني
        // (كتبه محمد بنفسه) مبيتلمسش، والعلامة بتمنع التصفير يتكرر.
        const string defectResetKey = "Dtf.DefectRatePct.SeedReset";
        var seededDefect = await _db.AppSettings
            .FirstOrDefaultAsync(s => s.Key == DtfSettingKeys.DefectRatePct, cancellationToken);
        if (seededDefect is not null && seededDefect.Value == "3"
            && !await _db.AppSettings.AnyAsync(s => s.Key == defectResetKey, cancellationToken))
        {
            seededDefect.Value = "0";
            _db.AppSettings.Add(new AppSetting { Key = defectResetKey, Value = "1", DataType = "bool" });
        }

        if (!await _db.Warehouses.AnyAsync(w => w.Kind == WarehouseKinds.Dtf, cancellationToken))
        {
            _db.Warehouses.Add(new Warehouse { Code = "DTF", NameAr = "مخزن DTF", Kind = WarehouseKinds.Dtf });
        }

        // مخزن السبليميشن: أمر القسم بيتصرف منه القماش والورق، والأمانة بتتسجل عليه.
        if (!await _db.Warehouses.AnyAsync(w => w.Kind == WarehouseKinds.Sub, cancellationToken))
        {
            _db.Warehouses.Add(new Warehouse { Code = "SUB", NameAr = "مخزن السبليميشن", Kind = WarehouseKinds.Sub });
        }

        if (!await _db.DtfPrinters.AnyAsync(cancellationToken))
        {
            _db.DtfPrinters.Add(new DtfPrinter
            {
                Code = "DTF-P1", Name = "طابعة DTF 60 سم (2 هيد)", PrintableWidthCm = 60m,
                SpeedDraftM2Hr = 18m, SpeedNormalM2Hr = 12m, SpeedHighM2Hr = 8m, WhiteInkMode = true,
                ElectricityKw = 2.5m, ElectricityTariff = 2.5m, PurchaseCost = 180000m, LifeHours = 10000m,
                HeadCost = 25000m, HeadLifeM2 = 2000m, MonthlyMaintenance = 1500m, MonthlyHours = 160m,
                WasteInkMlPerJob = 5m, MaintenanceEveryMeters = 2000m, CreatedAt = _clock.UtcNow
            });
        }

        // خامات DTF: بتتسجل بالوحدة والحد الأدنى، والصنف الحقيقي في المخزن بيتعمل عند أول استخدام
        // للقسم (DtfService.EnsureMasterDataAsync) — عشان تسجيل بيانات قسم ميعملش أصناف في مخزن حد تاني.
        if (!await _db.DtfConsumables.AnyAsync(cancellationToken))
        {
            var dtfConsumables = new (string Code, string Kind, string Name, decimal WidthCm, decimal RollLengthM,
                decimal PackSize, decimal UnitCost, decimal MinQty)[]
            {
                ("DTF-FLM-60", DtfConsumableKind.Film, "رول فيلم DTF 60 سم × 100 م", 60m, 100m, 100m, 4500m, 50m),
                ("DTF-PWD-1K", DtfConsumableKind.Powder, "بودرة بوليمر بيضاء (1 كجم)", 0m, 0m, 1000m, 350m, 500m),
                ("DTF-INK-CMYK", DtfConsumableKind.CmykInk, "طقم أحبار CMYK (1000 مل)", 0m, 0m, 1000m, 650m, 300m),
                ("DTF-INK-WHT", DtfConsumableKind.WhiteInk, "حبر أبيض DTF (1000 مل)", 0m, 0m, 1000m, 800m, 300m),
                ("DTF-CLN-1L", DtfConsumableKind.Cleaning, "سائل تنظيف الهيد (1 لتر)", 0m, 0m, 1000m, 300m, 200m)
            };

            foreach (var row in dtfConsumables)
            {
                _db.DtfConsumables.Add(new DtfConsumable
                {
                    Code = row.Code, Kind = row.Kind, Name = row.Name, WidthCm = row.WidthCm,
                    RollLengthM = row.RollLengthM, UnitVolumeMlOrG = row.PackSize, UnitCost = row.UnitCost,
                    MinQty = row.MinQty, CreatedAt = _clock.UtcNow
                });
            }
        }

        if (!await _db.DtfConsumptionRates.AnyAsync(cancellationToken))
        {
            var today = DateOnly.FromDateTime(_clock.UtcNow);
            _db.DtfConsumptionRates.AddRange(
                new DtfConsumptionRate
                {
                    QualityMode = DtfQualityMode.Draft, CmykMlPerM2 = 6.5m, WhiteMlPerM2 = 9.5m,
                    PowderGPerM2 = 14m, DefaultWhiteCoveragePct = 80m, InkLossPct = 5m, PowderLossPct = 8m,
                    CalibratedAt = today, Notes = "معايرة مبدئية — عدّلها على أرقام طابعتك"
                },
                new DtfConsumptionRate
                {
                    QualityMode = DtfQualityMode.Normal, CmykMlPerM2 = 9m, WhiteMlPerM2 = 13m,
                    PowderGPerM2 = 18m, DefaultWhiteCoveragePct = 80m, InkLossPct = 5m, PowderLossPct = 8m,
                    CalibratedAt = today, Notes = "معايرة مبدئية — عدّلها على أرقام طابعتك"
                },
                new DtfConsumptionRate
                {
                    QualityMode = DtfQualityMode.High, CmykMlPerM2 = 12.5m, WhiteMlPerM2 = 17.5m,
                    PowderGPerM2 = 22m, DefaultWhiteCoveragePct = 80m, InkLossPct = 5m, PowderLossPct = 8m,
                    CalibratedAt = today, Notes = "معايرة مبدئية — عدّلها على أرقام طابعتك"
                });
        }

        if (!await _db.DtfPressProfiles.AnyAsync(cancellationToken))
        {
            _db.DtfPressProfiles.Add(new DtfPressProfile
            {
                Code = "DTF-PRS-TSH", GarmentType = "تيشيرت قطن", PressTempC = 160m, PressSeconds = 15m,
                PressCostPerHour = 25m, OvenCostPerHour = 35m, PiecesPerHour = 60m
            });
        }

        await _db.SaveChangesAsync(cancellationToken);
    }

    /// <summary>
    /// شرائح ضريبة كسب العمل الافتراضية — قابلة للتعديل بالكامل من الإعدادات،
    /// والمسير مش بيستخدمها غير لما «تشغيل ضريبة كسب العمل» يكون مفعّل.
    /// </summary>
    private async Task SeedPayrollTaxBracketsAsync(CancellationToken cancellationToken)
    {
        if (await _db.PayrollTaxBrackets.AnyAsync(cancellationToken)) return;

        _db.PayrollTaxBrackets.AddRange(
            new PayrollTaxBracket { Seq = 1, FromAmount = 0m, ToAmount = 40000m, RatePct = 0m },
            new PayrollTaxBracket { Seq = 2, FromAmount = 40000m, ToAmount = 55000m, RatePct = 10m },
            new PayrollTaxBracket { Seq = 3, FromAmount = 55000m, ToAmount = 70000m, RatePct = 15m },
            new PayrollTaxBracket { Seq = 4, FromAmount = 70000m, ToAmount = 200000m, RatePct = 20m },
            new PayrollTaxBracket { Seq = 5, FromAmount = 200000m, ToAmount = 400000m, RatePct = 22.5m },
            new PayrollTaxBracket { Seq = 6, FromAmount = 400000m, ToAmount = 1200000m, RatePct = 25m },
            new PayrollTaxBracket { Seq = 7, FromAmount = 1200000m, ToAmount = null, RatePct = 27.5m });

        await _db.SaveChangesAsync(cancellationToken);
    }

    private async Task SeedRolesAndAdminAsync(CancellationToken cancellationToken)
    {
        if (await _db.Roles.AnyAsync(cancellationToken)) return;

        var admin = new Role
        {
            Name = "Admin", NameAr = "مدير النظام", CanViewCost = true,
            Description = "صاحب الورشة أو المسؤول: كل الصلاحيات على كل الأقسام، وبيشوف التكلفة والأرباح."
        };
        var accountant = new Role
        {
            Name = "Accountant", NameAr = "محاسب", CanViewCost = true,
            Description = "القيود والفواتير والسندات والمطابقة البنكية والتقارير المالية. مفيش حذف."
        };
        var production = new Role
        {
            Name = "Production", NameAr = "إنتاج وخياطة", CanViewCost = true,
            Description = "أوامر التشغيل والمراحل والتسليم والهالك. مفيش حسابات ولا رواتب."
        };
        var printing = new Role
        {
            Name = "Printing", NameAr = "طباعة", CanViewCost = true,
            Description = "السلك سكرين: أوامر الطباعة والخامات والجودة وتكلفة الأمر. مفيش رواتب."
        };
        var sales = new Role
        {
            Name = "Sales", NameAr = "مبيعات", CanViewCost = false,
            Description = "الفواتير وعروض الأسعار والعملاء والتحصيل. مفيش تكلفة ولا ربح ولا حذف."
        };
        var viewer = new Role
        {
            Name = "Viewer", NameAr = "مشاهدة فقط", CanViewCost = false,
            Description = "قراءة فقط لكل الشاشات من غير أي إضافة أو تعديل أو حذف. للعرض والمراجعة."
        };

        _db.Roles.AddRange(admin, accountant, production, printing, sales, viewer);
        await _db.SaveChangesAsync(cancellationToken);

        foreach (var module in Modules.All)
        {
            _db.RolePermissions.Add(new RolePermission
            {
                RoleId = admin.Id, ModuleKey = module,
                CanView = true, CanCreate = true, CanEdit = true, CanDelete = true, CanExport = true
            });
        }

        AddPermissions(accountant.Id, new[]
        {
            Modules.Dashboard, Modules.Parties, Modules.Items, Modules.Stock, Modules.Purchases,
            Modules.Sales, Modules.Accounting, Modules.Reports
        }, view: true, create: true, edit: true, delete: false);

        AddPermissions(production.Id, new[]
        {
            Modules.Dashboard, Modules.Items, Modules.Stock, Modules.Production, Modules.ProductionLog, Modules.Reports
        }, view: true, create: true, edit: true, delete: false);

        AddPermissions(printing.Id, new[]
        {
            Modules.Dashboard, Modules.Items, Modules.Stock, Modules.Printing, Modules.ProductionLog, Modules.Sales, Modules.Reports
        }, view: true, create: true, edit: true, delete: false);

        AddPermissions(sales.Id, new[]
        {
            Modules.Dashboard, Modules.Parties, Modules.Items, Modules.Sales, Modules.Reports
        }, view: true, create: true, edit: true, delete: false);

        AddPermissions(viewer.Id, Modules.All, view: true, create: false, edit: false, delete: false, export: false);

        _db.Users.Add(new User
        {
            UserName = DefaultAdminUserName,
            FullName = "محمد علام",
            RoleId = admin.Id,
            // كلمة سر عشوائية مش معروفة لأي حد: صاحب الجهاز بيعيّن واحدة عند أول تشغيل.
            PasswordHash = _hasher.Hash(GenerateInitialPassword()),
            MustChangePassword = true,
            IsActive = true,
            CreatedAt = _clock.UtcNow,
            LastPasswordChangeAt = _clock.UtcNow
        });


        await _db.SaveChangesAsync(cancellationToken);
    }

    private void AddPermissions(int roleId, IEnumerable<string> modules, bool view, bool create, bool edit, bool delete,
        bool export = true)
    {
        foreach (var module in modules.Distinct())
        {
            _db.RolePermissions.Add(new RolePermission
            {
                RoleId = roleId, ModuleKey = module,
                CanView = view, CanCreate = create, CanEdit = edit, CanDelete = delete,
                // المشاهدة فقط بتقرا على الشاشة، والتصدير صلاحية مستقلة (بند ٣).
                CanExport = view && export
            });
        }
    }

    private async Task SeedSettingsAsync(CancellationToken cancellationToken)
    {
        if (await _db.AppSettings.AnyAsync(cancellationToken)) return;

        var defaults = new (string Key, string Value, string Type, decimal? Min, decimal? Max)[]
        {
            (SettingKeys.DefaultVatRatePct, "14", "decimal", 0, 100),
            (SettingKeys.MinPrintingOrderQty, "200", "int", 1, 100000),
            (SettingKeys.AllowNegativeStock, "false", "bool", null, null),
            (SettingKeys.DeductDefectsFromWage, "false", "bool", null, null),
            (SettingKeys.CompanyName, "علام تكستايل", "string", null, null),
            (SettingKeys.CompanyTaxNo, "", "string", null, null),
            (SettingKeys.BackupFolder, "", "string", null, null),
            (SettingKeys.DesignFolder, "", "string", null, null),
            (SettingKeys.CurrencySymbol, "ج.م", "string", null, null),
            (SettingKeys.CurrencyDecimals, "2", "int", 0, 4),
            (SettingKeys.InvoiceHeader, "علام تكستايل - بلبيس - الشرقية", "string", null, null),
            (SettingKeys.FiscalYearStartMonth, "1", "int", 1, 12),
            (SettingKeys.WeekendDay, "5", "int", 0, 6),
            (SettingKeys.OvertimeFactor, "1.5", "decimal", 1, 3),
            (SettingKeys.MaxAbsenceDays, "3", "int", 0, 30),
            (SettingKeys.MinMarginPct, "10", "decimal", 0, 100),
            (SettingKeys.PaperSize, "A4", "string", null, null),
            (SettingKeys.BackupFrequency, "daily", "string", null, null),
            (SettingKeys.BackupKeepCount, "14", "int", 1, 365),
            (FirstRunSettingKey, "true", "bool", null, null),
            (SettingKeys.CreditGraceDays, "7", "int", 0, 365),
            (SettingKeys.BlockOverdueCustomers, "true", "bool", null, null),
            (SettingKeys.InvoiceApprovalThreshold, "0", "decimal", 0, null),
            (SettingKeys.MinInvoiceTotal, "0", "decimal", 0, null),
            (SettingKeys.StatementDayOfMonth, "1", "int", 1, 28),
            (SettingKeys.CollectionReminderDays, "30,60,90", "string", null, null),
            (SettingKeys.AnnualLeaveDays, "21", "decimal", 0, 60),
            (SettingKeys.MaxCarryForwardDays, "10", "decimal", 0, 60),
            (SettingKeys.OvertimeRoundingMinutes, "15", "int", 0, 60),
            (SettingKeys.ContractAlertDays, "30", "int", 1, 365),
            (SettingKeys.IncomeTaxEnabled, "true", "bool", null, null),
            (SettingKeys.PersonalExemptionAnnual, "20000", "decimal", 0, null),
            (SettingKeys.SocialInsuranceEnabled, "true", "bool", null, null),
            (SettingKeys.EmployeeInsurancePct, "11", "decimal", 0, 100),
            (SettingKeys.EmployerInsurancePct, "18.75", "decimal", 0, 100),
            (SettingKeys.InsurableMinWage, "2700", "decimal", 0, null),
            (SettingKeys.InsurableMaxWage, "16700", "decimal", 0, null),
            // المفاتيح القديمة: المسير مابقاش يقراها (بقى يقرا جدول الأعوام تحت)، بس بنسيبها
            // بأرقام ٢٠٢٦ الصح عشان أي حد يفتح القاعدة ما يتلخبطش برقم قديم غلط.
            (AdminSettingKeys.InsuranceWageLimitsSpec,
                AllamErp.Domain.Calculators.InsuranceWageLimits.DefaultSpec, "string", 0, null),
            (SettingKeys.EndOfServiceFirst5Months, "0.5", "decimal", 0, 3),
            (SettingKeys.EndOfServiceAfter5Months, "1", "decimal", 0, 3),
            (SettingKeys.MonthlyWorkHours, "240", "int", 1, 400)
        };

        foreach (var (key, value, type, min, max) in defaults)
        {
            _db.AppSettings.Add(new AppSetting { Key = key, Value = value, DataType = type, MinValue = min, MaxValue = max });
        }

        await _db.SaveChangesAsync(cancellationToken);
    }

    private async Task SeedChartOfAccountsAsync(CancellationToken cancellationToken)
    {
        if (await _db.Accounts.AnyAsync(cancellationToken)) return;

        var accounts = new (string Code, string Name, string Type, string Side, bool Header)[]
        {
            ("1", "الأصول", "asset", "debit", true),
            ("11", "النقدية وما يعادلها", "asset", "debit", true),
            ("1110", "الخزينة النقدية", "asset", "debit", false),
            ("1120", "البنك", "asset", "debit", false),
            ("12", "المدينون", "asset", "debit", true),
            ("1210", "عملاء", "asset", "debit", false),
            ("13", "المخزون", "asset", "debit", true),
            ("1310", "مخزون الخامات", "asset", "debit", false),
            ("14", "أصول أخرى", "asset", "debit", true),
            ("1410", "سلف العاملين", "asset", "debit", false),
            ("1420", "ضريبة المدخلات", "asset", "debit", false),
            ("15", "الأصول الثابتة", "asset", "debit", true),
            ("1510", "الأصول الثابتة", "asset", "debit", false),
            ("1520", "مجمع الإهلاك", "asset", "credit", false),
            ("1620", "تشغيل بين الأقسام", "asset", "debit", false),
            ("2", "الالتزامات", "liability", "credit", true),
            ("21", "الدائنون", "liability", "credit", true),
            ("2110", "موردون", "liability", "credit", false),
            ("2120", "ضريبة المخرجات", "liability", "credit", false),
            ("2130", "رواتب مستحقة", "liability", "credit", false),
            ("2140", "ضريبة خصم وإضافة", "liability", "credit", false),
            ("2150", "دفعات مقدمة من العملاء", "liability", "credit", false),
            ("3", "حقوق الملكية", "equity", "credit", true),
            ("3110", "أرصدة افتتاحية", "equity", "credit", false),
            ("3120", "أرباح محتجزة", "equity", "credit", false),
            ("4", "الإيرادات", "revenue", "credit", true),
            ("4110", "إيرادات مبيعات", "revenue", "credit", false),
            ("4120", "إيرادات طباعة", "revenue", "credit", false),
            ("4130", "إيرادات أخرى", "revenue", "credit", false),
            ("4210", "خصومات مسموحة", "revenue", "debit", false),
            ("5", "المصروفات", "expense", "debit", true),
            ("5110", "تكلفة المبيعات", "expense", "debit", false),
            ("5120", "أجور مباشرة", "expense", "debit", false),
            ("5210", "مصروفات تشغيل", "expense", "debit", false),
            ("5220", "رواتب وأجور", "expense", "debit", false),
            ("5230", "إهلاك", "expense", "debit", false),
            ("5240", "مصاريف بنكية", "expense", "debit", false),
            ("5250", "عمولات مندوبين", "expense", "debit", false),
            ("5260", "هالك وتالف", "expense", "debit", false),
            ("2160", "ضريبة كسب العمل مستحقة", "liability", "credit", false),
            ("2170", "تأمينات اجتماعية مستحقة", "liability", "credit", false),
            ("2180", "مخصص مكافأة نهاية الخدمة", "liability", "credit", false),
            ("2190", "عمولات مستحقة", "liability", "credit", false)
        };

        foreach (var (code, name, type, side, header) in accounts)
        {
            _db.Accounts.Add(new Account
            {
                Code = code, Name = name, AccountType = type, NormalSide = side, IsHeader = header, IsActive = true
            });
        }

        var mappings = new (string Key, string Code)[]
        {
            (AccountKeys.Cash, "1110"),
            (AccountKeys.Bank, "1120"),
            (AccountKeys.AccountsReceivable, "1210"),
            (AccountKeys.Inventory, "1310"),
            (AccountKeys.LoansReceivable, "1410"),
            (AccountKeys.InputVat, "1420"),
            (AccountKeys.FixedAssets, "1510"),
            (AccountKeys.InterDepartment, "1620"),
            (AccountKeys.AccumulatedDepreciation, "1520"),
            (AccountKeys.AccountsPayable, "2110"),
            (AccountKeys.OutputVat, "2120"),
            (AccountKeys.SalariesPayable, "2130"),
            (AccountKeys.WithholdingTax, "2140"),
            (AccountKeys.CustomerAdvances, "2150"),
            (AccountKeys.OpeningBalanceEquity, "3110"),
            (AccountKeys.RetainedEarnings, "3120"),
            (AccountKeys.SalesRevenue, "4110"),
            (AccountKeys.PrintingRevenue, "4120"),
            (AccountKeys.OtherRevenue, "4130"),
            (AccountKeys.DiscountsAllowed, "4210"),
            (AccountKeys.CostOfGoodsSold, "5110"),
            (AccountKeys.DirectWages, "5120"),
            (AccountKeys.OperatingExpenses, "5210"),
            (AccountKeys.SalariesExpense, "5220"),
            (AccountKeys.DepreciationExpense, "5230"),
            (AccountKeys.BankFees, "5240"),
            (AccountKeys.CommissionsExpense, "5250"),
            (AccountKeys.ScrapExpense, "5260"),
            (AccountKeys.IncomeTaxPayable, "2160"),
            (AccountKeys.SocialInsurancePayable, "2170"),
            (AccountKeys.EndOfServiceProvision, "2180"),
            (AccountKeys.CommissionsPayable, "2190")
        };

        foreach (var (key, code) in mappings)
        {
            _db.AccountMappings.Add(new AccountMapping { MappingKey = key, AccountCode = code, Description = key });
        }

        _db.CostCenters.AddRange(
            new CostCenter { Code = "SEWING", NameAr = "قسم الخياطة", Department = Departments.Sewing },
            new CostCenter { Code = "PRINTING", NameAr = "قسم الطباعة", Department = Departments.Silk },
            new CostCenter { Code = "DTF", NameAr = "قسم DTF", Department = Departments.Dtf },
            new CostCenter { Code = "SUB", NameAr = "قسم السبلميشن", Department = Departments.Sub },
            new CostCenter { Code = "ADMIN", NameAr = "إداري" });

        _db.CashBoxes.Add(new CashBox
        {
            Code = "MAIN", Name = "الخزينة الرئيسية", BoxType = "cash", AccountCode = "1110", Balance = 0m
        });

        await _db.SaveChangesAsync(cancellationToken);
    }

    /// <summary>
    /// حسابات وإعدادات القسم ٢ (دقة المحاسبة). بتتضاف لقاعدة موجودة بالفعل كمان،
    /// عشان التحديث مايحتاجش إعادة تهيئة — بتضيف الناقص بس ومش بتلمس الموجود.
    /// </summary>
    private async Task SeedAccountingIntegrityAsync(CancellationToken cancellationToken)
    {
        var additions = new (string Code, string Name, string Type, string Side)[]
        {
            ("2160", "ضريبة كسب العمل مستحقة", "liability", "credit"),
            ("2170", "تأمينات اجتماعية مستحقة", "liability", "credit"),
            ("2180", "مخصص مكافأة نهاية الخدمة", "liability", "credit"),
            ("5250", "مصروف مكافأة نهاية الخدمة", "expense", "debit"),
            ("5260", "فروق جرد الخزينة", "expense", "debit"),
            ("5270", "فروق تقريب", "expense", "debit"),
            ("5280", "فروق عملة", "expense", "debit"),
            ("5290", "فروق تسوية بنكية", "expense", "debit"),
            ("5310", "حصة الشركة في التأمينات", "expense", "debit"),
            ("1620", "تشغيل بين الأقسام", "asset", "debit")
        };

        var existingCodes = await _db.Accounts.Select(a => a.Code).ToListAsync(cancellationToken);
        foreach (var (code, name, type, side) in additions)
        {
            if (existingCodes.Contains(code)) continue;
            _db.Accounts.Add(new Account
            {
                Code = code, Name = name, AccountType = type, NormalSide = side, IsHeader = false, IsActive = true
            });
        }

        var mappings = new (string Key, string Code)[]
        {
            (AccountKeys.IncomeTaxPayable, "2160"),
            (AccountKeys.SocialInsurancePayable, "2170"),
            (AccountKeys.EndOfServiceProvision, "2180"),
            (AccountKeys.EndOfServiceExpense, "5250"),
            (AccountKeys.CashVariance, "5260"),
            (AccountKeys.RoundingDifference, "5270"),
            (AccountKeys.FxDifference, "5280"),
            (AccountKeys.BankAdjustments, "5290"),
            (AccountKeys.SocialInsuranceExpense, "5310"),
            (AccountKeys.InterDepartment, "1620")
        };

        var existingKeys = await _db.AccountMappings.Select(m => m.MappingKey).ToListAsync(cancellationToken);
        foreach (var (key, code) in mappings)
        {
            if (existingKeys.Contains(key)) continue;
            _db.AccountMappings.Add(new AccountMapping { MappingKey = key, AccountCode = code, Description = key });
        }

        // مراكز التكلفة لازم تكون مربوطة بأقسامها، وإلا قيود الأقسام مش هتتجمّع في أرباح الأقسام.
        var departmentCenters = new (string Code, string Name, string Department)[]
        {
            ("SEWING", "قسم الخياطة", Departments.Sewing),
            ("PRINTING", "قسم الطباعة", Departments.Silk),
            ("DTF", "قسم DTF", Departments.Dtf),
            ("SUB", "قسم السبلميشن", Departments.Sub)
        };
        var centers = await _db.CostCenters.ToListAsync(cancellationToken);
        foreach (var (code, name, department) in departmentCenters)
        {
            var center = centers.FirstOrDefault(c => c.Code == code);
            if (center is null)
            {
                _db.CostCenters.Add(new CostCenter { Code = code, NameAr = name, Department = department });
                continue;
            }

            // القاعدة القديمة: المركز موجود بس مش مربوط بقسم — بنربطه من غير ما نلمس أي قيد قديم.
            if (string.IsNullOrWhiteSpace(center.Department) || center.Department == Departments.General)
                center.Department = department;
        }

        if (!await _db.CurrencyRates.AnyAsync(cancellationToken))
        {
            _db.CurrencyRates.Add(new CurrencyRate
            {
                Code = CurrencyCodes.Base,
                NameAr = "جنيه مصري",
                Rate = 1m,
                EffectiveDate = new DateOnly(2000, 1, 1),
                IsActive = true,
                CreatedAt = _clock.UtcNow
            });
        }

        await _db.SaveChangesAsync(cancellationToken);
        await SeedAccountingSettingsAsync(cancellationToken);
    }

    private async Task SeedAccountingSettingsAsync(CancellationToken cancellationToken)
    {
        var defaults = new (string Key, string Value, string Type)[]
        {
            (AdminSettingKeys.MaxDocumentAmount, "0", "decimal"),
            (AdminSettingKeys.LargeAmountConfirmThreshold, "0", "decimal"),
            (AdminSettingKeys.PostCogsOnInvoice, "true", "bool"),
            (AdminSettingKeys.IncomeTaxEnabled, "true", "bool"),
            (AdminSettingKeys.IncomeTaxBrackets, "40000:0,55000:10,70000:15,200000:20,400000:22.5,0:25", "string"),
            (AdminSettingKeys.IncomeTaxAnnualExemption, "20000", "decimal"),
            (AdminSettingKeys.SocialInsuranceEnabled, "true", "bool"),
            (AdminSettingKeys.SocialInsuranceEmployeePct, "11", "decimal"),
            (AdminSettingKeys.SocialInsuranceEmployerPct, "18.75", "decimal"),
            (AdminSettingKeys.SocialInsuranceMaxWage, "0", "decimal"),
            (AdminSettingKeys.EndOfServiceProvisionEnabled, "false", "bool"),
            (AdminSettingKeys.EndOfServiceFirstFiveYearsMonths, "1", "decimal"),
            (AdminSettingKeys.EndOfServiceAfterFiveYearsMonths, "1.5", "decimal"),
            (AdminSettingKeys.EndOfServiceMaxMonths, "24", "decimal")
        };

        var existing = await _db.AppSettings.Select(s => s.Key).ToListAsync(cancellationToken);
        foreach (var (key, value, type) in defaults)
        {
            if (existing.Contains(key)) continue;
            _db.AppSettings.Add(new AppSetting { Key = key, Value = value, DataType = type });
        }

        await _db.SaveChangesAsync(cancellationToken);
    }

    private async Task SeedWarehousesAndStagesAsync(CancellationToken cancellationToken)
    {
        if (!await _db.Warehouses.AnyAsync(cancellationToken))
        {
            _db.Warehouses.AddRange(
                new Warehouse { Code = "GARMENT", NameAr = "خامات الخياطة", Kind = "garment" },
                new Warehouse { Code = "PRINTING", NameAr = "مخزن الطباعة", Kind = "printing" },
                new Warehouse { Code = "FINISHED", NameAr = "مخزن التام", Kind = "finished" },
                new Warehouse { Code = "SCRAP", NameAr = "مخزن الهالك", Kind = "scrap" });
        }

        if (!await _db.ProductionStages.AnyAsync(cancellationToken))
        {
            _db.ProductionStages.AddRange(
                new ProductionStage { Name = "قص", SortOrder = 1 },
                new ProductionStage { Name = "خياطة", SortOrder = 2 },
                new ProductionStage { Name = "تشطيب", SortOrder = 3 },
                new ProductionStage { Name = "كي", SortOrder = 4 },
                new ProductionStage { Name = "تعبئة", SortOrder = 5 });
        }

        if (!await _db.Shifts.AnyAsync(cancellationToken))
        {
            _db.Shifts.AddRange(
                new Shift
                {
                    Name = "الوردية الصباحية",
                    Kind = "morning",
                    StartTime = new TimeOnly(8, 0),
                    EndTime = new TimeOnly(16, 0),
                    GraceMinutes = 15,
                    LateDeductionPerMin = 0m,
                    IsDefault = true
                },
                new Shift
                {
                    Name = "الوردية المسائية",
                    Kind = "evening",
                    StartTime = new TimeOnly(16, 0),
                    EndTime = new TimeOnly(0, 0),
                    GraceMinutes = 15,
                    LateDeductionPerMin = 0m
                },
                new Shift
                {
                    Name = "الوردية الليلية",
                    Kind = "night",
                    StartTime = new TimeOnly(0, 0),
                    EndTime = new TimeOnly(8, 0),
                    GraceMinutes = 15,
                    LateDeductionPerMin = 0m
                });
        }

        await _db.SaveChangesAsync(cancellationToken);
    }

    private async Task SeedFiscalYearAsync(CancellationToken cancellationToken)
    {
        // السنة الحالية **واللي فاتت**: محمد بيثبّت البرنامج أول يوم في السنة وبيسجّل شغل إمبارح،
        // وقيد بتاريخ من سنة مش موجودة بيترفض «لا توجد سنة مالية تغطي تاريخ القيد». الدالة
        // بتعمل السنة **لو مش موجودة بس**، فقاعدة فيها السنوات دي أصلًا مبتتلمسش.
        var today = _clock.Today.Year;
        foreach (var year in new[] { today - 1, today })
        {
            if (await _db.FiscalYears.AnyAsync(y => y.YearCode == year, cancellationToken)) continue;
            await AddFiscalYearAsync(year, cancellationToken);
        }
    }

    private async Task AddFiscalYearAsync(int year, CancellationToken cancellationToken)
    {
        var fiscalYear = new FiscalYear
        {
            YearCode = year,
            StartDate = new DateOnly(year, 1, 1),
            EndDate = new DateOnly(year, 12, 31),
            Status = FiscalStatus.Open
        };

        for (var month = 1; month <= 12; month++)
        {
            var start = new DateOnly(year, month, 1);
            var end = start.AddMonths(1).AddDays(-1);
            fiscalYear.Periods.Add(new FiscalPeriod
            {
                PeriodNo = month,
                NameAr = start.ToString("MMMM", new System.Globalization.CultureInfo("ar-EG")),
                StartDate = start,
                EndDate = end,
                Status = FiscalStatus.Open
            });
        }

        _db.FiscalYears.Add(fiscalYear);
        await _db.SaveChangesAsync(cancellationToken);
    }
}
