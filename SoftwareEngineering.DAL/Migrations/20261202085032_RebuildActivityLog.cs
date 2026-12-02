using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace SoftwareEngineering.DAL.Migrations
{
    /// <summary>
    /// Перебудова activity_logs під історію змін (№12).
    /// Таблицю видаляємо і створюємо заново, а не змінюємо: id переходить з uuid на bigint з автонумерацією,
    /// а PostgreSQL не перетворює uuid на число. Даних не втрачаємо — до цієї міграції в таблицю ніхто не писав.
    /// </summary>
    public partial class RebuildActivityLog : Migration
    {
        private const string AllowedActions =
            "action IN ('TaskCreated', 'TaskCopied', 'TaskRenamed', 'DescriptionChanged', 'PriorityChanged', 'CategoryChanged', " +
            "'StatusChanged', 'DeadlineChanged', 'Assigned', 'Unassigned', 'TaskDeleted', 'SubtaskAdded', 'SubtaskCompleted', " +
            "'SubtaskReopened', 'SubtaskDeleted', 'CommentAdded', 'CommentDeleted', 'SubmittedForReview', 'Approved', " +
            "'ReturnedForRevision', 'ProjectRenamed', 'MemberAdded', 'MemberRemoved', 'MemberLeft', 'RoleChanged', 'OwnershipTransferred')";

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(name: "activity_logs");

            migrationBuilder.CreateTable(
                name: "activity_logs",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    project_id = table.Column<Guid>(type: "uuid", nullable: false),
                    task_id = table.Column<Guid>(type: "uuid", nullable: true),
                    task_title = table.Column<string>(type: "character varying(220)", maxLength: 220, nullable: true),
                    actor_id = table.Column<Guid>(type: "uuid", nullable: true),
                    target_user_id = table.Column<Guid>(type: "uuid", nullable: true),
                    action = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    old_value = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    new_value = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()"),
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_activity_logs", x => x.id);
                    table.CheckConstraint("ck_activity_logs_action", AllowedActions);
                    table.ForeignKey(
                        name: "fk_activity_logs_projects_project_id",
                        column: x => x.project_id,
                        principalTable: "projects",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_activity_logs_tasks_task_id",
                        column: x => x.task_id,
                        principalTable: "tasks",
                        principalColumn: "id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "fk_activity_logs_users_actor_id",
                        column: x => x.actor_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "fk_activity_logs_users_target_user_id",
                        column: x => x.target_user_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateIndex(
                name: "ix_activity_logs_actor_id",
                table: "activity_logs",
                column: "actor_id");

            migrationBuilder.CreateIndex(
                name: "ix_activity_logs_project_id_id",
                table: "activity_logs",
                columns: new[] { "project_id", "id" });

            migrationBuilder.CreateIndex(
                name: "ix_activity_logs_target_user_id_id",
                table: "activity_logs",
                columns: new[] { "target_user_id", "id" });

            migrationBuilder.CreateIndex(
                name: "ix_activity_logs_task_id_id",
                table: "activity_logs",
                columns: new[] { "task_id", "id" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Повертаємо стару (невикористовувану) форму таблиці
            migrationBuilder.DropTable(name: "activity_logs");

            migrationBuilder.CreateTable(
                name: "activity_logs",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    task_id = table.Column<Guid>(type: "uuid", nullable: false),
                    message = table.Column<string>(type: "text", nullable: false),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_activity_logs", x => x.id);
                    table.ForeignKey(
                        name: "fk_activity_logs_tasks_task_id",
                        column: x => x.task_id,
                        principalTable: "tasks",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_activity_logs_task_id",
                table: "activity_logs",
                column: "task_id");
        }
    }
}
