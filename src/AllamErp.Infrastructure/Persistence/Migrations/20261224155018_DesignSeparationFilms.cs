using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AllamErp.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class DesignSeparationFilms : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "DesignSeparations",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    DesignId = table.Column<int>(type: "int", nullable: true),
                    PrintingJobId = table.Column<int>(type: "int", nullable: true),
                    DesignName = table.Column<string>(type: "nvarchar(250)", maxLength: 250, nullable: false),
                    SourceFileName = table.Column<string>(type: "nvarchar(250)", maxLength: 250, nullable: false),
                    SourcePath = table.Column<string>(type: "nvarchar(250)", maxLength: 250, nullable: false),
                    ChannelCount = table.Column<int>(type: "int", nullable: false),
                    Dpi = table.Column<double>(type: "float", nullable: false),
                    DesignWidthCm = table.Column<double>(type: "float", nullable: false),
                    DesignHeightCm = table.Column<double>(type: "float", nullable: false),
                    InkGrams = table.Column<double>(type: "float", nullable: false),
                    PreflightScore = table.Column<int>(type: "int", nullable: false),
                    OptionsJson = table.Column<string>(type: "nvarchar(250)", maxLength: 250, nullable: true),
                    Warnings = table.Column<string>(type: "nvarchar(250)", maxLength: 250, nullable: true),
                    OutputFolder = table.Column<string>(type: "nvarchar(250)", maxLength: 250, nullable: false),
                    FilmsPdfPath = table.Column<string>(type: "nvarchar(250)", maxLength: 250, nullable: true),
                    PreviewPath = table.Column<string>(type: "nvarchar(250)", maxLength: 250, nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "datetime2(0)", nullable: false),
                    CreatedByUserId = table.Column<int>(type: "int", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DesignSeparations", x => x.Id);
                    table.ForeignKey(
                        name: "FK_DesignSeparations_Designs_DesignId",
                        column: x => x.DesignId,
                        principalTable: "Designs",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "DesignSeparationChannels",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    SeparationId = table.Column<int>(type: "int", nullable: false),
                    PressOrder = table.Column<int>(type: "int", nullable: false),
                    Name = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    Kind = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    InkHex = table.Column<string>(type: "nvarchar(250)", maxLength: 250, nullable: false),
                    AngleDegrees = table.Column<double>(type: "float", nullable: false),
                    Lpi = table.Column<double>(type: "float", nullable: false),
                    CoveragePercent = table.Column<double>(type: "float", nullable: false),
                    PreviewPath = table.Column<string>(type: "nvarchar(250)", maxLength: 250, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DesignSeparationChannels", x => x.Id);
                    table.ForeignKey(
                        name: "FK_DesignSeparationChannels_DesignSeparations_SeparationId",
                        column: x => x.SeparationId,
                        principalTable: "DesignSeparations",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_DesignSeparationChannels_SeparationId",
                table: "DesignSeparationChannels",
                column: "SeparationId");

            migrationBuilder.CreateIndex(
                name: "IX_DesignSeparations_DesignId",
                table: "DesignSeparations",
                column: "DesignId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "DesignSeparationChannels");

            migrationBuilder.DropTable(
                name: "DesignSeparations");
        }
    }
}
