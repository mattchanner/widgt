using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Widgt.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddWidgetRevision : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Revision",
                table: "Widgets",
                type: "TEXT",
                nullable: false,
                defaultValue: ""
            );
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(name: "Revision", table: "Widgets");
        }
    }
}
