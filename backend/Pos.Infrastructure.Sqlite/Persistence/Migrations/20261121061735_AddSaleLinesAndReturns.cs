using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Pos.Infrastructure.Sqlite.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddSaleLinesAndReturns : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Kind",
                table: "sale",
                type: "TEXT",
                maxLength: 16,
                nullable: false,
                defaultValue: "Sale");

            migrationBuilder.AddColumn<Guid>(
                name: "OriginalSaleId",
                table: "sale",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ReturnReason",
                table: "sale",
                type: "TEXT",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "DiscountBasisPoints",
                table: "cart_line",
                type: "INTEGER",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<long>(
                name: "DiscountMinor",
                table: "cart_line",
                type: "INTEGER",
                nullable: false,
                defaultValue: 0L);

            migrationBuilder.CreateTable(
                name: "sale_line",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    SaleId = table.Column<Guid>(type: "TEXT", nullable: false),
                    ProductVariantId = table.Column<Guid>(type: "TEXT", nullable: true),
                    Description = table.Column<string>(type: "TEXT", maxLength: 200, nullable: false),
                    QuantityMilli = table.Column<long>(type: "INTEGER", nullable: false),
                    UnitPriceMinor = table.Column<long>(type: "INTEGER", nullable: false),
                    SaleUnit = table.Column<string>(type: "TEXT", maxLength: 12, nullable: false),
                    DiscountBasisPoints = table.Column<int>(type: "INTEGER", nullable: false),
                    DiscountMinor = table.Column<long>(type: "INTEGER", nullable: false),
                    TaxRateBp = table.Column<int>(type: "INTEGER", nullable: false),
                    PricesIncludeTax = table.Column<bool>(type: "INTEGER", nullable: false),
                    NetMinor = table.Column<long>(type: "INTEGER", nullable: false),
                    TaxMinor = table.Column<long>(type: "INTEGER", nullable: false),
                    TotalMinor = table.Column<long>(type: "INTEGER", nullable: false),
                    RateSource = table.Column<string>(type: "TEXT", maxLength: 16, nullable: true),
                    RateMicros = table.Column<long>(type: "INTEGER", nullable: true),
                    RateVersion = table.Column<long>(type: "INTEGER", nullable: true),
                    OriginalSaleLineId = table.Column<Guid>(type: "TEXT", nullable: true),
                    CreatedAt = table.Column<long>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_sale_line", x => x.Id);
                    table.ForeignKey(
                        name: "FK_sale_line_sale_SaleId",
                        column: x => x.SaleId,
                        principalTable: "sale",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_sale_line_OriginalSaleLineId",
                table: "sale_line",
                column: "OriginalSaleLineId");

            migrationBuilder.CreateIndex(
                name: "IX_sale_line_SaleId",
                table: "sale_line",
                column: "SaleId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "sale_line");

            migrationBuilder.DropColumn(
                name: "Kind",
                table: "sale");

            migrationBuilder.DropColumn(
                name: "OriginalSaleId",
                table: "sale");

            migrationBuilder.DropColumn(
                name: "ReturnReason",
                table: "sale");

            migrationBuilder.DropColumn(
                name: "DiscountBasisPoints",
                table: "cart_line");

            migrationBuilder.DropColumn(
                name: "DiscountMinor",
                table: "cart_line");
        }
    }
}
