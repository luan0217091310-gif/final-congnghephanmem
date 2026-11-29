using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SaigonBite.Data.Migrations
{
    /// <summary>
    /// FR35 / NFR5: the order audit trail is append-only. Application code only inserts StateHistory rows; this trigger
    /// makes the database refuse any UPDATE or DELETE as well, so a history entry cannot be edited or removed afterwards.
    /// </summary>
    public partial class StateHistoryAppendOnly : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // EXEC keeps CREATE TRIGGER first in its own batch, also inside the idempotent docs/schema.sql script.
            migrationBuilder.Sql("""
                EXEC(N'CREATE TRIGGER [TR_StateHistory_AppendOnly] ON [StateHistory]
                AFTER UPDATE, DELETE
                AS
                BEGIN
                    SET NOCOUNT ON;
                    IF EXISTS (SELECT 1 FROM deleted)
                        THROW 51035, ''StateHistory is append-only: audit entries cannot be changed or deleted.'', 1;
                END');
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DROP TRIGGER IF EXISTS [TR_StateHistory_AppendOnly];");
        }
    }
}
