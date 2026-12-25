using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AllamErp.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class ReviewWave3 : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "CreditNoteId",
                table: "EtaDocuments",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "FilmConsumableId",
                table: "DtfOrders",
                type: "int",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "CreditNoteId",
                table: "EtaDocuments");

            migrationBuilder.DropColumn(
                name: "FilmConsumableId",
                table: "DtfOrders");
        }
    }
}
