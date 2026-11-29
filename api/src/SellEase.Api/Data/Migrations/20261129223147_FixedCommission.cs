using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SellEase.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class FixedCommission : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<decimal>(
                name: "CommissionFixed",
                table: "Workers",
                type: "numeric(18,2)",
                precision: 18,
                scale: 2,
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "IsFixed",
                table: "SalesCommissions",
                type: "boolean",
                nullable: false,
                defaultValue: false);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "CommissionFixed",
                table: "Workers");

            migrationBuilder.DropColumn(
                name: "IsFixed",
                table: "SalesCommissions");
        }
    }
}
