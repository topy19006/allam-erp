using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AllamErp.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class EtaInvoicing : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "EtaDocuments",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    InvoiceId = table.Column<int>(type: "int", nullable: false),
                    InternalId = table.Column<string>(type: "nvarchar(250)", maxLength: 250, nullable: false),
                    DocumentType = table.Column<string>(type: "nvarchar(250)", maxLength: 250, nullable: false),
                    DocumentTypeVersion = table.Column<string>(type: "nvarchar(250)", maxLength: 250, nullable: false),
                    Environment = table.Column<string>(type: "nvarchar(250)", maxLength: 250, nullable: false),
                    Uuid = table.Column<string>(type: "nvarchar(250)", maxLength: 250, nullable: true),
                    LongId = table.Column<string>(type: "nvarchar(250)", maxLength: 250, nullable: true),
                    SubmissionId = table.Column<string>(type: "nvarchar(250)", maxLength: 250, nullable: true),
                    Status = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    StatusDetail = table.Column<string>(type: "nvarchar(250)", maxLength: 250, nullable: true),
                    TotalAmount = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: false),
                    CanonicalHash = table.Column<string>(type: "nvarchar(250)", maxLength: 250, nullable: true),
                    DocumentPath = table.Column<string>(type: "nvarchar(250)", maxLength: 250, nullable: true),
                    IssuedAt = table.Column<DateTime>(type: "datetime2(0)", nullable: false),
                    SignedAt = table.Column<DateTime>(type: "datetime2(0)", nullable: true),
                    SubmittedAt = table.Column<DateTime>(type: "datetime2(0)", nullable: true),
                    StatusCheckedAt = table.Column<DateTime>(type: "datetime2(0)", nullable: true),
                    Attempts = table.Column<int>(type: "int", nullable: false),
                    LastError = table.Column<string>(type: "nvarchar(250)", maxLength: 250, nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "datetime2(0)", nullable: false),
                    CreatedByUserId = table.Column<int>(type: "int", nullable: true),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_EtaDocuments", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "EtaItemCodes",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    ItemId = table.Column<int>(type: "int", nullable: false),
                    ItemType = table.Column<string>(type: "nvarchar(250)", maxLength: 250, nullable: false),
                    ItemCode = table.Column<string>(type: "nvarchar(250)", maxLength: 250, nullable: false),
                    UnitType = table.Column<string>(type: "nvarchar(250)", maxLength: 250, nullable: false),
                    TaxSubType = table.Column<string>(type: "nvarchar(250)", maxLength: 250, nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "datetime2(0)", nullable: false),
                    UpdatedByUserId = table.Column<int>(type: "int", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_EtaItemCodes", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "EtaSubmissionAttempts",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    EtaDocumentRecordId = table.Column<int>(type: "int", nullable: false),
                    Kind = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    HttpStatus = table.Column<int>(type: "int", nullable: false),
                    Ok = table.Column<bool>(type: "bit", nullable: false),
                    StartedAt = table.Column<DateTime>(type: "datetime2(0)", nullable: false),
                    DurationMs = table.Column<int>(type: "int", nullable: false),
                    Notes = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    CreatedByUserId = table.Column<int>(type: "int", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_EtaSubmissionAttempts", x => x.Id);
                });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "EtaDocuments");

            migrationBuilder.DropTable(
                name: "EtaItemCodes");

            migrationBuilder.DropTable(
                name: "EtaSubmissionAttempts");
        }
    }
}
