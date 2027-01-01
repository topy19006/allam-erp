﻿using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AllamErp.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// علامة «المكافأة اتدفعت في مسير»: المسير اللي رحّلها وسطره. المخالصة بتستثني المدفوع،
    /// والمسير مايدفعهاش تاني. من غير العلامة دي كان ممكن تتدفع مرتين (مسير + مخالصة).
    /// </summary>
    public partial class PayrollPaidAdjustmentMarker : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "PayrollLineId",
                table: "EmployeeAdjustments",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "PayrollRunId",
                table: "EmployeeAdjustments",
                type: "int",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(name: "PayrollLineId", table: "EmployeeAdjustments");
            migrationBuilder.DropColumn(name: "PayrollRunId", table: "EmployeeAdjustments");
        }
    }
}
