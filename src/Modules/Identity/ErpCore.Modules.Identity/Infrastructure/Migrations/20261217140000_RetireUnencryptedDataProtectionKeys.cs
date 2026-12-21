using ErpCore.Modules.Identity.Infrastructure;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ErpCore.Modules.Identity.Infrastructure.Migrations
{
    /// <summary>
    /// The Data Protection keys written before GH #7 sit in <c>identity.data_protection_keys</c> as plaintext XML, so a database dump
    /// or backup handed over the keys that read the session cookie and the email links. From GH #7 on every new key is encrypted with
    /// the Data Protection certificate; this migration deletes the old plaintext ones. Encrypted keys and revocation rows stay.
    /// Everyone signs in once more, and email-confirmation, password-reset and invitation links that were not used yet must be sent
    /// again. It runs as the owner role (the migrator), so the app role never needs DELETE on the table.
    ///
    /// The markers are element names of the framework's key XML, pinned against real framework output by
    /// <c>DataProtectionKeyFormatTests</c>: a plaintext key holds <c>&lt;masterKey</c>, an encrypted one holds
    /// <c>&lt;encryptedSecret</c> in its place.
    ///
    /// Attributes-only, like <see cref="GrantReportingPermissions"/>: it changes data, not the model, so there is no target model to
    /// snapshot.
    /// </summary>
    [DbContext(typeof(IdentityDbContext))]
    [Migration("20261217140000_RetireUnencryptedDataProtectionKeys")]
    internal partial class RetireUnencryptedDataProtectionKeys : Migration
    {
        internal const string PlaintextMarker = "<masterKey";

        internal const string EncryptedMarker = "<encryptedSecret";

        /// <summary>The one statement, against <paramref name="table"/> so a test can run it on a scratch table of the same shape.</summary>
        internal static string DeleteStatement(string table) =>
            $"DELETE FROM {table} WHERE strpos(xml, '{PlaintextMarker}') > 0 AND strpos(xml, '{EncryptedMarker}') = 0;";

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(DeleteStatement("identity.data_protection_keys"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Nothing: deleted key material is not restorable, by design.
        }
    }
}
