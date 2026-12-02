using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SoftwareEngineering.DAL.Migrations
{
    /// <inheritdoc />
    public partial class AddCoOwnerRole : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddCheckConstraint(
                name: "ck_project_members_role",
                table: "project_members",
                sql: "role IN ('Owner', 'CoOwner', 'CoExecutor', 'Reviewer')");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_project_members_role",
                table: "project_members");
        }
    }
}
