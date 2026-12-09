using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SimpleAccountingAppNew.Migrations
{
    /// <inheritdoc />
    public partial class AddQuantityTakeoffSystem : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "BrickMaterials",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    Name = table.Column<string>(type: "TEXT", nullable: false),
                    Length = table.Column<double>(type: "REAL", nullable: false),
                    Width = table.Column<double>(type: "REAL", nullable: false),
                    Height = table.Column<double>(type: "REAL", nullable: false),
                    MortarThicknessHorizontal = table.Column<double>(type: "REAL", nullable: false),
                    MortarThicknessVertical = table.Column<double>(type: "REAL", nullable: false),
                    WeightPerPiece = table.Column<double>(type: "REAL", nullable: false),
                    WallType = table.Column<string>(type: "TEXT", nullable: false),
                    WallThickness = table.Column<double>(type: "REAL", nullable: false),
                    DefaultWastePercentage = table.Column<double>(type: "REAL", nullable: false),
                    IsActive = table.Column<bool>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_BrickMaterials", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "QuantityTakeoffs",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    ProjectName = table.Column<string>(type: "TEXT", nullable: false),
                    BuildingName = table.Column<string>(type: "TEXT", nullable: false),
                    Floor = table.Column<string>(type: "TEXT", nullable: false),
                    DrawingNumber = table.Column<string>(type: "TEXT", nullable: false),
                    RevisionNumber = table.Column<string>(type: "TEXT", nullable: false),
                    TakeoffDate = table.Column<DateTime>(type: "TEXT", nullable: false),
                    TakeoffBy = table.Column<string>(type: "TEXT", nullable: false),
                    ReviewedBy = table.Column<string>(type: "TEXT", nullable: false),
                    Status = table.Column<string>(type: "TEXT", nullable: false),
                    DrawingFilePath = table.Column<string>(type: "TEXT", nullable: true),
                    DrawingUnit = table.Column<string>(type: "TEXT", nullable: true),
                    UnitConversionFactor = table.Column<double>(type: "REAL", nullable: false),
                    Notes = table.Column<string>(type: "TEXT", nullable: true),
                    TotalWallArea = table.Column<double>(type: "REAL", nullable: false),
                    TotalNetArea = table.Column<double>(type: "REAL", nullable: false),
                    TotalBrickCount = table.Column<double>(type: "REAL", nullable: false),
                    TotalMortarVolume = table.Column<double>(type: "REAL", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_QuantityTakeoffs", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "Walls",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    QuantityTakeoffId = table.Column<int>(type: "INTEGER", nullable: false),
                    WallNumber = table.Column<string>(type: "TEXT", nullable: false),
                    Floor = table.Column<string>(type: "TEXT", nullable: false),
                    Location = table.Column<string>(type: "TEXT", nullable: false),
                    WallType = table.Column<string>(type: "TEXT", nullable: false),
                    Length = table.Column<double>(type: "REAL", nullable: false),
                    Height = table.Column<double>(type: "REAL", nullable: false),
                    Thickness = table.Column<double>(type: "REAL", nullable: false),
                    NetArea = table.Column<double>(type: "REAL", nullable: false),
                    Source = table.Column<string>(type: "TEXT", nullable: false),
                    LayerName = table.Column<string>(type: "TEXT", nullable: true),
                    BlockHandle = table.Column<string>(type: "TEXT", nullable: true),
                    IsApproved = table.Column<bool>(type: "INTEGER", nullable: false),
                    Notes = table.Column<string>(type: "TEXT", nullable: true),
                    TotalDoorArea = table.Column<double>(type: "REAL", nullable: false),
                    TotalWindowArea = table.Column<double>(type: "REAL", nullable: false),
                    TotalColumnArea = table.Column<double>(type: "REAL", nullable: false),
                    TotalBeamArea = table.Column<double>(type: "REAL", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Walls", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Walls_QuantityTakeoffs_QuantityTakeoffId",
                        column: x => x.QuantityTakeoffId,
                        principalTable: "QuantityTakeoffs",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "WallDeductions",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    WallId = table.Column<int>(type: "INTEGER", nullable: false),
                    DeductionType = table.Column<string>(type: "TEXT", nullable: false),
                    DeductionNumber = table.Column<string>(type: "TEXT", nullable: false),
                    Width = table.Column<double>(type: "REAL", nullable: false),
                    Height = table.Column<double>(type: "REAL", nullable: false),
                    Count = table.Column<int>(type: "INTEGER", nullable: false),
                    DeductionPercentage = table.Column<double>(type: "REAL", nullable: false),
                    Source = table.Column<string>(type: "TEXT", nullable: false),
                    LayerName = table.Column<string>(type: "TEXT", nullable: true),
                    BlockHandle = table.Column<string>(type: "TEXT", nullable: true),
                    Notes = table.Column<string>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_WallDeductions", x => x.Id);
                    table.ForeignKey(
                        name: "FK_WallDeductions_Walls_WallId",
                        column: x => x.WallId,
                        principalTable: "Walls",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_WallDeductions_WallId",
                table: "WallDeductions",
                column: "WallId");

            migrationBuilder.CreateIndex(
                name: "IX_Walls_QuantityTakeoffId",
                table: "Walls",
                column: "QuantityTakeoffId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "BrickMaterials");

            migrationBuilder.DropTable(
                name: "WallDeductions");

            migrationBuilder.DropTable(
                name: "Walls");

            migrationBuilder.DropTable(
                name: "QuantityTakeoffs");
        }
    }
}
