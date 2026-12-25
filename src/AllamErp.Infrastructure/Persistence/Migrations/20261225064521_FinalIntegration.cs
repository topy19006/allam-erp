using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AllamErp.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class FinalIntegration : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "ParentWarehouseId",
                table: "Warehouses",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "CustomerGoodsPerUnit",
                table: "ProductionOrders",
                type: "decimal(18,4)",
                precision: 18,
                scale: 4,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<decimal>(
                name: "MachineDepreciationPerUnit",
                table: "ProductionOrders",
                type: "decimal(18,4)",
                precision: 18,
                scale: 4,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<decimal>(
                name: "MachineOutsourcePerUnit",
                table: "ProductionOrders",
                type: "decimal(18,4)",
                precision: 18,
                scale: 4,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<decimal>(
                name: "CustomerGoodsPerUnit",
                table: "PrintingJobs",
                type: "decimal(18,4)",
                precision: 18,
                scale: 4,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<decimal>(
                name: "MachineDepreciationPerUnit",
                table: "PrintingJobs",
                type: "decimal(18,4)",
                precision: 18,
                scale: 4,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<decimal>(
                name: "MachineOutsourcePerUnit",
                table: "PrintingJobs",
                type: "decimal(18,4)",
                precision: 18,
                scale: 4,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<string>(
                name: "Kind",
                table: "Invoices",
                type: "nvarchar(30)",
                maxLength: 30,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<string>(
                name: "Notes",
                table: "CustomerCustodies",
                type: "nvarchar(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "ProductionOrderId",
                table: "CustomerCustodies",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "RollCount",
                table: "CustomerCustodies",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<byte[]>(
                name: "RowVersion",
                table: "CustomerCustodies",
                type: "rowversion",
                rowVersion: true,
                nullable: false,
                defaultValue: new byte[0]);

            migrationBuilder.CreateTable(
                name: "CustomerCustodyCounts",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    SessionNumber = table.Column<string>(type: "nvarchar(250)", maxLength: 250, nullable: false),
                    CustomerId = table.Column<int>(type: "int", nullable: true),
                    CountDate = table.Column<DateOnly>(type: "date", nullable: false),
                    Status = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    Notes = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    ApprovedByUserId = table.Column<int>(type: "int", nullable: true),
                    ApprovedAt = table.Column<DateTime>(type: "datetime2(0)", nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "datetime2(0)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CustomerCustodyCounts", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "CustomerCustodyVouchers",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    VoucherNumber = table.Column<string>(type: "nvarchar(250)", maxLength: 250, nullable: false),
                    CustomerId = table.Column<int>(type: "int", nullable: false),
                    CustodyId = table.Column<int>(type: "int", nullable: false),
                    Kind = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    VoucherDate = table.Column<DateOnly>(type: "date", nullable: false),
                    Metres = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: false),
                    RollCount = table.Column<int>(type: "int", nullable: false),
                    RollWidthCm = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: false),
                    FabricDesc = table.Column<string>(type: "nvarchar(250)", maxLength: 250, nullable: false),
                    ProductionOrderId = table.Column<int>(type: "int", nullable: true),
                    CountSessionId = table.Column<int>(type: "int", nullable: true),
                    Notes = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    CreatedByUserId = table.Column<int>(type: "int", nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "datetime2(0)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CustomerCustodyVouchers", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "DepartmentTransfers",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    TransferDate = table.Column<DateOnly>(type: "date", nullable: false),
                    FromDepartment = table.Column<string>(type: "nvarchar(250)", maxLength: 250, nullable: false),
                    ToDepartment = table.Column<string>(type: "nvarchar(250)", maxLength: 250, nullable: false),
                    Amount = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: false),
                    Reason = table.Column<string>(type: "nvarchar(400)", maxLength: 400, nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "datetime2(0)", nullable: false),
                    CreatedByUserId = table.Column<int>(type: "int", nullable: true),
                    IsDeleted = table.Column<bool>(type: "bit", nullable: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DepartmentTransfers", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "DtfConsumables",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    Code = table.Column<string>(type: "nvarchar(60)", maxLength: 60, nullable: false),
                    Kind = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    Name = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    ItemId = table.Column<int>(type: "int", nullable: true),
                    WidthCm = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: false),
                    RollLengthM = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: false),
                    UnitVolumeMlOrG = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: false),
                    UnitCost = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: false),
                    ManualQty = table.Column<decimal>(type: "decimal(18,3)", precision: 18, scale: 3, nullable: false),
                    MinQty = table.Column<decimal>(type: "decimal(18,3)", precision: 18, scale: 3, nullable: false),
                    IsActive = table.Column<bool>(type: "bit", nullable: false),
                    IsDeleted = table.Column<bool>(type: "bit", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime2(0)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DtfConsumables", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "DtfConsumptionRates",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    QualityMode = table.Column<string>(type: "nvarchar(250)", maxLength: 250, nullable: false),
                    CmykMlPerM2 = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: false),
                    WhiteMlPerM2 = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: false),
                    PowderGPerM2 = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: false),
                    DefaultWhiteCoveragePct = table.Column<decimal>(type: "decimal(5,2)", precision: 5, scale: 2, nullable: false),
                    InkLossPct = table.Column<decimal>(type: "decimal(5,2)", precision: 5, scale: 2, nullable: false),
                    PowderLossPct = table.Column<decimal>(type: "decimal(5,2)", precision: 5, scale: 2, nullable: false),
                    CalibratedAt = table.Column<DateOnly>(type: "date", nullable: false),
                    Notes = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    IsDeleted = table.Column<bool>(type: "bit", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DtfConsumptionRates", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "DtfMaintenanceLogs",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    PrinterId = table.Column<int>(type: "int", nullable: false),
                    MaintType = table.Column<string>(type: "nvarchar(250)", maxLength: 250, nullable: false),
                    MaintDate = table.Column<DateOnly>(type: "date", nullable: false),
                    Cost = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: false),
                    MetersSinceLast = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: false),
                    Notes = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "datetime2(0)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DtfMaintenanceLogs", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "DtfOrders",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    OrderNumber = table.Column<string>(type: "nvarchar(250)", maxLength: 250, nullable: false),
                    CustomerId = table.Column<int>(type: "int", nullable: false),
                    ProductionOrderId = table.Column<int>(type: "int", nullable: true),
                    JobName = table.Column<string>(type: "nvarchar(250)", maxLength: 250, nullable: false),
                    PrinterId = table.Column<int>(type: "int", nullable: true),
                    PressProfileId = table.Column<int>(type: "int", nullable: true),
                    QualityMode = table.Column<string>(type: "nvarchar(250)", maxLength: 250, nullable: false),
                    WhiteInkMode = table.Column<bool>(type: "bit", nullable: false),
                    WhiteCoveragePct = table.Column<decimal>(type: "decimal(5,2)", precision: 5, scale: 2, nullable: false),
                    QtyRequired = table.Column<int>(type: "int", nullable: false),
                    QtyProduced = table.Column<int>(type: "int", nullable: false),
                    DefectQty = table.Column<int>(type: "int", nullable: false),
                    Stage = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    Status = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    SellingPriceTotal = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: false),
                    EstimatedCostTotal = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: false),
                    CostPerPiece = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: false),
                    MarginPct = table.Column<decimal>(type: "decimal(9,2)", precision: 9, scale: 2, nullable: false),
                    FilmLengthM = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: false),
                    FilmAreaM2 = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: false),
                    PrintedAreaM2 = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: false),
                    SheetsCount = table.Column<int>(type: "int", nullable: false),
                    PackingEfficiencyPct = table.Column<decimal>(type: "decimal(5,2)", precision: 5, scale: 2, nullable: false),
                    ArtworkPath = table.Column<string>(type: "nvarchar(400)", maxLength: 400, nullable: true),
                    Notes = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    DueDate = table.Column<DateOnly>(type: "date", nullable: true),
                    DesignApprovedAt = table.Column<DateTime>(type: "datetime2(0)", nullable: true),
                    CompletedAt = table.Column<DateTime>(type: "datetime2(0)", nullable: true),
                    IsDeleted = table.Column<bool>(type: "bit", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime2(0)", nullable: false),
                    CreatedByUserId = table.Column<int>(type: "int", nullable: true),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false),
                    Department = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    Mode = table.Column<int>(type: "int", nullable: false),
                    MachineOwned = table.Column<bool>(type: "bit", nullable: false),
                    WastePercent = table.Column<decimal>(type: "decimal(5,2)", precision: 5, scale: 2, nullable: false),
                    MachineDepreciationPerUnit = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: false),
                    MachineOutsourcePerUnit = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: false),
                    CustomerGoodsPerUnit = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DtfOrders", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "DtfPressProfiles",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    Code = table.Column<string>(type: "nvarchar(60)", maxLength: 60, nullable: false),
                    GarmentType = table.Column<string>(type: "nvarchar(250)", maxLength: 250, nullable: false),
                    PressTempC = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: false),
                    PressSeconds = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: false),
                    PressCostPerHour = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: false),
                    OvenCostPerHour = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: false),
                    PiecesPerHour = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: false),
                    IsActive = table.Column<bool>(type: "bit", nullable: false),
                    IsDeleted = table.Column<bool>(type: "bit", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DtfPressProfiles", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "DtfPrinters",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    Code = table.Column<string>(type: "nvarchar(60)", maxLength: 60, nullable: false),
                    Name = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    PrintableWidthCm = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: false),
                    SpeedDraftM2Hr = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: false),
                    SpeedNormalM2Hr = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: false),
                    SpeedHighM2Hr = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: false),
                    WhiteInkMode = table.Column<bool>(type: "bit", nullable: false),
                    ElectricityKw = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: false),
                    ElectricityTariff = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: false),
                    PurchaseCost = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: false),
                    LifeHours = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: false),
                    HeadCost = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: false),
                    HeadLifeM2 = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: false),
                    MonthlyMaintenance = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: false),
                    MonthlyHours = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: false),
                    WasteInkMlPerJob = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: false),
                    MaintenanceEveryMeters = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: false),
                    IsActive = table.Column<bool>(type: "bit", nullable: false),
                    IsDeleted = table.Column<bool>(type: "bit", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime2(0)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DtfPrinters", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "DtfSheets",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    SheetNumber = table.Column<string>(type: "nvarchar(250)", maxLength: 250, nullable: false),
                    PrinterId = table.Column<int>(type: "int", nullable: true),
                    QualityMode = table.Column<string>(type: "nvarchar(250)", maxLength: 250, nullable: false),
                    RollWidthCm = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: false),
                    PlannedLengthM = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: false),
                    UsedLengthM = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: false),
                    SpoiledLengthM = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: false),
                    Status = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    LayoutJson = table.Column<string>(type: "nvarchar(250)", maxLength: 250, nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "datetime2(0)", nullable: false),
                    IsDeleted = table.Column<bool>(type: "bit", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DtfSheets", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "SublimationOrders",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    OrderNumber = table.Column<string>(type: "nvarchar(250)", maxLength: 250, nullable: false),
                    CustomerId = table.Column<int>(type: "int", nullable: false),
                    ProductionOrderId = table.Column<int>(type: "int", nullable: true),
                    Status = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    OrderDate = table.Column<DateOnly>(type: "date", nullable: false),
                    DueDate = table.Column<DateOnly>(type: "date", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime2(0)", nullable: false),
                    CreatedByUserId = table.Column<int>(type: "int", nullable: true),
                    IsDeleted = table.Column<bool>(type: "bit", nullable: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false),
                    DesignName = table.Column<string>(type: "nvarchar(250)", maxLength: 250, nullable: true),
                    DesignImage = table.Column<string>(type: "nvarchar(250)", maxLength: 250, nullable: true),
                    FabricMetres = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: false),
                    RollWidthCm = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: false),
                    FabricIsCustomerOwned = table.Column<bool>(type: "bit", nullable: false),
                    FabricPricePerMetre = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: false),
                    FabricItemId = table.Column<int>(type: "int", nullable: true),
                    CustomerCustodyId = table.Column<int>(type: "int", nullable: true),
                    PressTemperatureC = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: false),
                    PressSeconds = table.Column<int>(type: "int", nullable: false),
                    PressPressure = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: false),
                    PressProfile = table.Column<string>(type: "nvarchar(250)", maxLength: 250, nullable: true),
                    PaperPricePerSqm = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: false),
                    PaperWidthCm = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: false),
                    InkMlPerSqm = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: false),
                    InkPricePerLitre = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: false),
                    ProtectivePaperPricePerSqm = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: false),
                    ElectricityCostPerMetre = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: false),
                    LabourCostPerMetre = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: false),
                    CuttingPrepCostPerMetre = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: false),
                    MaintenanceCostPerMetre = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: false),
                    RentCostPerMetre = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: false),
                    DepreciationCostPerMetre = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: false),
                    OutsourceCostPerMetre = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: false),
                    SalePricePerMetre = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: false),
                    MaterialsCost = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: false),
                    LabourCost = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: false),
                    ExpensesCost = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: false),
                    WasteCost = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: false),
                    FabricCost = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: false),
                    TotalCost = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: false),
                    CostPerMetre = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: false),
                    Revenue = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: false),
                    Profit = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: false),
                    MarginPct = table.Column<decimal>(type: "decimal(9,2)", precision: 9, scale: 2, nullable: false),
                    CostIfFabricOwned = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: false),
                    Notes = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    CompletedAt = table.Column<DateTime>(type: "datetime2(0)", nullable: true),
                    Department = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    Mode = table.Column<int>(type: "int", nullable: false),
                    MachineOwned = table.Column<bool>(type: "bit", nullable: false),
                    WastePercent = table.Column<decimal>(type: "decimal(5,2)", precision: 5, scale: 2, nullable: false),
                    MachineDepreciationPerUnit = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: false),
                    MachineOutsourcePerUnit = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: false),
                    CustomerGoodsPerUnit = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SublimationOrders", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "SublimationRolls",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    RollNumber = table.Column<string>(type: "nvarchar(250)", maxLength: 250, nullable: false),
                    WidthCm = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: false),
                    MetresAvailable = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: false),
                    GramsPerSqm = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: false),
                    Status = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    WarehouseId = table.Column<int>(type: "int", nullable: true),
                    ItemId = table.Column<int>(type: "int", nullable: true),
                    PricePerMetre = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: false),
                    Notes = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "datetime2(0)", nullable: false),
                    IsDeleted = table.Column<bool>(type: "bit", nullable: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SublimationRolls", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "CustomerCustodyCountLines",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    SessionId = table.Column<int>(type: "int", nullable: false),
                    CustodyId = table.Column<int>(type: "int", nullable: false),
                    SystemMetres = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: false),
                    CountedMetres = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: false),
                    VarianceMetres = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: false),
                    VoucherId = table.Column<int>(type: "int", nullable: true),
                    Notes = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CustomerCustodyCountLines", x => x.Id);
                    table.ForeignKey(
                        name: "FK_CustomerCustodyCountLines_CustomerCustodyCounts_SessionId",
                        column: x => x.SessionId,
                        principalTable: "CustomerCustodyCounts",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "DtfOrderCostLines",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    OrderId = table.Column<int>(type: "int", nullable: false),
                    Category = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    Description = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: false),
                    Basis = table.Column<string>(type: "nvarchar(250)", maxLength: 250, nullable: false),
                    Amount = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: false),
                    IsFixed = table.Column<bool>(type: "bit", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DtfOrderCostLines", x => x.Id);
                    table.ForeignKey(
                        name: "FK_DtfOrderCostLines_DtfOrders_OrderId",
                        column: x => x.OrderId,
                        principalTable: "DtfOrders",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "DtfOrderDesigns",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    OrderId = table.Column<int>(type: "int", nullable: false),
                    Name = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    WidthCm = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: false),
                    HeightCm = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: false),
                    Qty = table.Column<int>(type: "int", nullable: false),
                    AllowRotation = table.Column<bool>(type: "bit", nullable: false),
                    CustomerApproved = table.Column<bool>(type: "bit", nullable: false),
                    ImagePath = table.Column<string>(type: "nvarchar(250)", maxLength: 250, nullable: true),
                    Notes = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DtfOrderDesigns", x => x.Id);
                    table.ForeignKey(
                        name: "FK_DtfOrderDesigns_DtfOrders_OrderId",
                        column: x => x.OrderId,
                        principalTable: "DtfOrders",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "DtfStageEvents",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    OrderId = table.Column<int>(type: "int", nullable: false),
                    Stage = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    At = table.Column<DateTime>(type: "datetime2(0)", nullable: false),
                    UserId = table.Column<int>(type: "int", nullable: true),
                    Notes = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DtfStageEvents", x => x.Id);
                    table.ForeignKey(
                        name: "FK_DtfStageEvents_DtfOrders_OrderId",
                        column: x => x.OrderId,
                        principalTable: "DtfOrders",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "DtfSheetLogs",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    SheetId = table.Column<int>(type: "int", nullable: false),
                    WorkDate = table.Column<DateOnly>(type: "date", nullable: false),
                    EmployeeId = table.Column<int>(type: "int", nullable: true),
                    MetersPrinted = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: false),
                    MetersSpoiled = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: false),
                    SpoilReason = table.Column<string>(type: "nvarchar(250)", maxLength: 250, nullable: true),
                    CmykMl = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: false),
                    WhiteMl = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: false),
                    PowderOutG = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: false),
                    PowderReturnedG = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: false),
                    CuringMinutes = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: false),
                    PressedGoodQty = table.Column<int>(type: "int", nullable: false),
                    PressedDefectQty = table.Column<int>(type: "int", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime2(0)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DtfSheetLogs", x => x.Id);
                    table.ForeignKey(
                        name: "FK_DtfSheetLogs_DtfSheets_SheetId",
                        column: x => x.SheetId,
                        principalTable: "DtfSheets",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "SublimationCostLines",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    OrderId = table.Column<int>(type: "int", nullable: false),
                    LineKey = table.Column<string>(type: "nvarchar(250)", maxLength: 250, nullable: false),
                    Label = table.Column<string>(type: "nvarchar(250)", maxLength: 250, nullable: false),
                    Bucket = table.Column<string>(type: "nvarchar(250)", maxLength: 250, nullable: false),
                    PerMetre = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: false),
                    Total = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: false),
                    Basis = table.Column<string>(type: "nvarchar(250)", maxLength: 250, nullable: true),
                    IsExcluded = table.Column<bool>(type: "bit", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SublimationCostLines", x => x.Id);
                    table.ForeignKey(
                        name: "FK_SublimationCostLines_SublimationOrders_OrderId",
                        column: x => x.OrderId,
                        principalTable: "SublimationOrders",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "SublimationStageLogs",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    OrderId = table.Column<int>(type: "int", nullable: false),
                    Stage = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    WorkDate = table.Column<DateOnly>(type: "date", nullable: false),
                    MetresIn = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: false),
                    MetresOut = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: false),
                    MetresDefect = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: false),
                    EmployeeId = table.Column<int>(type: "int", nullable: true),
                    MinutesWorked = table.Column<decimal>(type: "decimal(18,3)", precision: 18, scale: 3, nullable: false),
                    Cost = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime2(0)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SublimationStageLogs", x => x.Id);
                    table.ForeignKey(
                        name: "FK_SublimationStageLogs_SublimationOrders_OrderId",
                        column: x => x.OrderId,
                        principalTable: "SublimationOrders",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Warehouses_ParentWarehouseId",
                table: "Warehouses",
                column: "ParentWarehouseId");

            migrationBuilder.CreateIndex(
                name: "IX_CustomerCustodies_CustomerId_CreatedAt",
                table: "CustomerCustodies",
                columns: new[] { "CustomerId", "CreatedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_CustomerCustodies_CustomerId_IsDeleted",
                table: "CustomerCustodies",
                columns: new[] { "CustomerId", "IsDeleted" });

            migrationBuilder.CreateIndex(
                name: "IX_CustomerCustodies_ProductionOrderId",
                table: "CustomerCustodies",
                column: "ProductionOrderId");

            migrationBuilder.CreateIndex(
                name: "IX_CustomerCustodies_WarehouseId",
                table: "CustomerCustodies",
                column: "WarehouseId");

            migrationBuilder.CreateIndex(
                name: "IX_CustomerCustodyCountLines_SessionId_CustodyId",
                table: "CustomerCustodyCountLines",
                columns: new[] { "SessionId", "CustodyId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_CustomerCustodyCounts_SessionNumber",
                table: "CustomerCustodyCounts",
                column: "SessionNumber",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_CustomerCustodyVouchers_CustodyId_VoucherDate",
                table: "CustomerCustodyVouchers",
                columns: new[] { "CustodyId", "VoucherDate" });

            migrationBuilder.CreateIndex(
                name: "IX_CustomerCustodyVouchers_CustomerId_VoucherDate",
                table: "CustomerCustodyVouchers",
                columns: new[] { "CustomerId", "VoucherDate" });

            migrationBuilder.CreateIndex(
                name: "IX_CustomerCustodyVouchers_VoucherNumber",
                table: "CustomerCustodyVouchers",
                column: "VoucherNumber",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_DtfConsumables_Code",
                table: "DtfConsumables",
                column: "Code",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_DtfConsumables_Kind_IsActive",
                table: "DtfConsumables",
                columns: new[] { "Kind", "IsActive" });

            migrationBuilder.CreateIndex(
                name: "IX_DtfConsumptionRates_QualityMode",
                table: "DtfConsumptionRates",
                column: "QualityMode",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_DtfMaintenanceLogs_PrinterId_MaintDate",
                table: "DtfMaintenanceLogs",
                columns: new[] { "PrinterId", "MaintDate" });

            migrationBuilder.CreateIndex(
                name: "IX_DtfOrderCostLines_OrderId",
                table: "DtfOrderCostLines",
                column: "OrderId");

            migrationBuilder.CreateIndex(
                name: "IX_DtfOrderDesigns_OrderId",
                table: "DtfOrderDesigns",
                column: "OrderId");

            migrationBuilder.CreateIndex(
                name: "IX_DtfOrders_CustomerId_CreatedAt",
                table: "DtfOrders",
                columns: new[] { "CustomerId", "CreatedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_DtfOrders_OrderNumber",
                table: "DtfOrders",
                column: "OrderNumber",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_DtfOrders_Status_Stage",
                table: "DtfOrders",
                columns: new[] { "Status", "Stage" });

            migrationBuilder.CreateIndex(
                name: "IX_DtfPressProfiles_Code",
                table: "DtfPressProfiles",
                column: "Code",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_DtfPrinters_Code",
                table: "DtfPrinters",
                column: "Code",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_DtfSheetLogs_SheetId_WorkDate",
                table: "DtfSheetLogs",
                columns: new[] { "SheetId", "WorkDate" });

            migrationBuilder.CreateIndex(
                name: "IX_DtfSheets_SheetNumber",
                table: "DtfSheets",
                column: "SheetNumber",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_DtfSheets_Status_CreatedAt",
                table: "DtfSheets",
                columns: new[] { "Status", "CreatedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_DtfStageEvents_OrderId",
                table: "DtfStageEvents",
                column: "OrderId");

            migrationBuilder.CreateIndex(
                name: "IX_SublimationCostLines_OrderId",
                table: "SublimationCostLines",
                column: "OrderId");

            migrationBuilder.CreateIndex(
                name: "IX_SublimationStageLogs_OrderId",
                table: "SublimationStageLogs",
                column: "OrderId");
            migrationBuilder.AddColumn<DateOnly>(
                name: "TrialDate",
                table: "DesignSeparations",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "TrialFabric",
                table: "DesignSeparations",
                type: "nvarchar(250)",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "TrialGarmentColor",
                table: "DesignSeparations",
                type: "nvarchar(250)",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "TrialNotes",
                table: "DesignSeparations",
                type: "nvarchar(250)",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "TrialRecordedAt",
                table: "DesignSeparations",
                type: "datetime2(0)",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "TrialRecordedByUserId",
                table: "DesignSeparations",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "TrialResult",
                table: "DesignSeparations",
                type: "nvarchar(250)",
                nullable: true);

        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "CustomerCustodyCountLines");

            migrationBuilder.DropTable(
                name: "CustomerCustodyVouchers");

            migrationBuilder.DropTable(
                name: "DepartmentTransfers");

            migrationBuilder.DropTable(
                name: "DtfConsumables");

            migrationBuilder.DropTable(
                name: "DtfConsumptionRates");

            migrationBuilder.DropTable(
                name: "DtfMaintenanceLogs");

            migrationBuilder.DropTable(
                name: "DtfOrderCostLines");

            migrationBuilder.DropTable(
                name: "DtfOrderDesigns");

            migrationBuilder.DropTable(
                name: "DtfPressProfiles");

            migrationBuilder.DropTable(
                name: "DtfPrinters");

            migrationBuilder.DropTable(
                name: "DtfSheetLogs");

            migrationBuilder.DropTable(
                name: "DtfStageEvents");

            migrationBuilder.DropTable(
                name: "SublimationCostLines");

            migrationBuilder.DropTable(
                name: "SublimationRolls");

            migrationBuilder.DropTable(
                name: "SublimationStageLogs");

            migrationBuilder.DropTable(
                name: "CustomerCustodyCounts");

            migrationBuilder.DropTable(
                name: "DtfSheets");

            migrationBuilder.DropTable(
                name: "DtfOrders");

            migrationBuilder.DropTable(
                name: "SublimationOrders");

            migrationBuilder.DropIndex(
                name: "IX_Warehouses_ParentWarehouseId",
                table: "Warehouses");

            migrationBuilder.DropIndex(
                name: "IX_CustomerCustodies_CustomerId_CreatedAt",
                table: "CustomerCustodies");

            migrationBuilder.DropIndex(
                name: "IX_CustomerCustodies_CustomerId_IsDeleted",
                table: "CustomerCustodies");

            migrationBuilder.DropIndex(
                name: "IX_CustomerCustodies_ProductionOrderId",
                table: "CustomerCustodies");

            migrationBuilder.DropIndex(
                name: "IX_CustomerCustodies_WarehouseId",
                table: "CustomerCustodies");

            migrationBuilder.DropColumn(
                name: "ParentWarehouseId",
                table: "Warehouses");

            migrationBuilder.DropColumn(
                name: "CustomerGoodsPerUnit",
                table: "ProductionOrders");

            migrationBuilder.DropColumn(
                name: "MachineDepreciationPerUnit",
                table: "ProductionOrders");

            migrationBuilder.DropColumn(
                name: "MachineOutsourcePerUnit",
                table: "ProductionOrders");

            migrationBuilder.DropColumn(
                name: "CustomerGoodsPerUnit",
                table: "PrintingJobs");

            migrationBuilder.DropColumn(
                name: "MachineDepreciationPerUnit",
                table: "PrintingJobs");

            migrationBuilder.DropColumn(
                name: "MachineOutsourcePerUnit",
                table: "PrintingJobs");

            migrationBuilder.DropColumn(
                name: "Kind",
                table: "Invoices");

            migrationBuilder.DropColumn(
                name: "Notes",
                table: "CustomerCustodies");

            migrationBuilder.DropColumn(
                name: "ProductionOrderId",
                table: "CustomerCustodies");

            migrationBuilder.DropColumn(
                name: "RollCount",
                table: "CustomerCustodies");

            migrationBuilder.DropColumn(
                name: "RowVersion",
                table: "CustomerCustodies");
            migrationBuilder.DropColumn(
                name: "TrialDate",
                table: "DesignSeparations");

            migrationBuilder.DropColumn(
                name: "TrialFabric",
                table: "DesignSeparations");

            migrationBuilder.DropColumn(
                name: "TrialGarmentColor",
                table: "DesignSeparations");

            migrationBuilder.DropColumn(
                name: "TrialNotes",
                table: "DesignSeparations");

            migrationBuilder.DropColumn(
                name: "TrialRecordedAt",
                table: "DesignSeparations");

            migrationBuilder.DropColumn(
                name: "TrialRecordedByUserId",
                table: "DesignSeparations");

            migrationBuilder.DropColumn(
                name: "TrialResult",
                table: "DesignSeparations");

        }
    }
}
