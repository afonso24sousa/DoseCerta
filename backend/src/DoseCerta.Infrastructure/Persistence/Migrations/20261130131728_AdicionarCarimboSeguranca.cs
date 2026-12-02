using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace DoseCerta.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AdicionarCarimboSeguranca : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "CarimboSeguranca",
                schema: "dbo",
                table: "Utilizador",
                type: "uniqueidentifier",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "CarimboSeguranca",
                schema: "dbo",
                table: "Utilizador");
        }
    }
}
