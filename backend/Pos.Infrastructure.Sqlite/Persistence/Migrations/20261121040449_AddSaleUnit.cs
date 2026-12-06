using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Pos.Infrastructure.Sqlite.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddSaleUnit : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "SaleUnit",
                table: "product_variant",
                type: "TEXT",
                maxLength: 12,
                nullable: false,
                defaultValue: "Unit");

            migrationBuilder.AddColumn<string>(
                name: "SaleUnit",
                table: "cart_line",
                type: "TEXT",
                maxLength: 12,
                nullable: false,
                defaultValue: "Unit");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "SaleUnit",
                table: "product_variant");

            migrationBuilder.DropColumn(
                name: "SaleUnit",
                table: "cart_line");
        }
    }
}
