namespace ErpCore.IntegrationTests.Auth;

/// <summary>Where the test clients come back to; nothing listens there, the test reads the redirect itself.</summary>
internal static class TestCallbacks
{
    public const string PkceClientId = "erpcore-test";

    public const string RedirectUri = "https://localhost/test-callback";
}
