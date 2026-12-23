using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AllamErp.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    /// <remarks>
    /// الميجريشن دي بتقفل الفرق الوحيد اللي كان معلّق بين الموديل والـsnapshot بعد دمج الفروع السبعة:
    /// نص رسالة التكامل الصادرة كان ٢٥٠ حرف في ميجريشن التقارير والموديل بيطلب ٤٠٠٠.
    /// كل الجداول والأعمدة التانية اتولدت في ميجريشنات فروعها، فمتكررة هنا.
    /// </remarks>
    public partial class FinalModelSync : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<string>(
                name: "Body",
                table: "OutboundMessages",
                type: "nvarchar(4000)",
                maxLength: 4000,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "nvarchar(250)",
                oldMaxLength: 250);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<string>(
                name: "Body",
                table: "OutboundMessages",
                type: "nvarchar(250)",
                maxLength: 250,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "nvarchar(4000)",
                oldMaxLength: 4000);
        }
    }
}
