using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Griffin.Database.Core;

#nullable disable

namespace Griffin.Database.Migrations;

/// <summary>
/// Server-wide JSON state that belongs to no single account (the guilds and their members, applications and settings). The account states have a
/// foreign key to their account, so shared data had nowhere to live. Read and written with plain SQL by <c>ServerStateStore</c>.
/// </summary>
[DbContext(typeof(GriffinDbContext))]
[Migration("20261217120000_AddServerStates")]
public sealed class AddServerStates : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) =>
        migrationBuilder.Sql("""
            CREATE TABLE IF NOT EXISTS "ServerStates" (
                "Key" character varying(128) PRIMARY KEY,
                "Json" jsonb NOT NULL,
                "UpdatedAt" timestamp with time zone NOT NULL
            );
            """);

    protected override void Down(MigrationBuilder migrationBuilder) =>
        migrationBuilder.Sql("""DROP TABLE IF EXISTS "ServerStates";""");
}
