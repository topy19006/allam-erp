using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AllamErp.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AlignSublimationFabricOwnership : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // نوع التشغيل بقى مصدر الحقيقة لملكية القماش:
            // Mode = 0 (لحسابي) → القماش بتاعنا، أي نوع تشغيل تاني → القماش بتاع العميل.
            // الميجريشن دي بتصحح أي أمر قديم اتسجل بملكية مخالفة لنوع تشغيله.
            migrationBuilder.Sql(
                "UPDATE SublimationOrders SET FabricIsCustomerOwned = CASE WHEN Mode = 0 THEN 0 ELSE 1 END;");


        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {

        }
    }
}
