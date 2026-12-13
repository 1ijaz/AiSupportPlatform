using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AiSupport.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddToolCallReference : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "reference",
                table: "tool_calls",
                type: "character varying(50)",
                maxLength: 50,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "reference",
                table: "tool_calls");
        }
    }
}
