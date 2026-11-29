using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ChatWithCode.Data.Migrations
{
    /// <inheritdoc />
    public partial class SeparateChatAndEmbeddingProviders : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.RenameColumn(
                name: "provider",
                table: "model_settings",
                newName: "embedding_provider");

            migrationBuilder.AddColumn<string>(
                name: "chat_api_key_protected",
                table: "model_settings",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "chat_base_url",
                table: "model_settings",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "chat_provider",
                table: "model_settings",
                type: "character varying(32)",
                maxLength: 32,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "embedding_api_key_protected",
                table: "model_settings",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "embedding_base_url",
                table: "model_settings",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "embedding_max_input_tokens",
                table: "model_settings",
                type: "integer",
                nullable: true);

            // Until now one provider served both chat and embeddings: keep it for both.
            migrationBuilder.Sql("UPDATE model_settings SET chat_provider = embedding_provider;");

            // Existing installs get a one-time notice asking an admin to check the providers.
            migrationBuilder.AddColumn<bool>(
                name: "providers_confirmed",
                table: "model_settings",
                type: "boolean",
                nullable: false,
                defaultValue: false);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "chat_api_key_protected",
                table: "model_settings");

            migrationBuilder.DropColumn(
                name: "chat_base_url",
                table: "model_settings");

            migrationBuilder.DropColumn(
                name: "chat_provider",
                table: "model_settings");

            migrationBuilder.DropColumn(
                name: "embedding_api_key_protected",
                table: "model_settings");

            migrationBuilder.DropColumn(
                name: "embedding_base_url",
                table: "model_settings");

            migrationBuilder.DropColumn(
                name: "embedding_max_input_tokens",
                table: "model_settings");

            migrationBuilder.DropColumn(
                name: "providers_confirmed",
                table: "model_settings");

            migrationBuilder.RenameColumn(
                name: "embedding_provider",
                table: "model_settings",
                newName: "provider");
        }
    }
}
