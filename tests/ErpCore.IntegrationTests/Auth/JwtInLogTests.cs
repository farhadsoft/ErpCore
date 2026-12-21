namespace ErpCore.IntegrationTests.Auth;

/// <summary>The T78-13 guard's JWT detector on its own, without a server (GH #718).</summary>
public sealed class JwtInLogTests
{
    // {"alg":"RS256","typ":"at+jwt"} . {"sub":"1234567890"} . signature bytes
    private const string Jws = "eyJhbGciOiJSUzI1NiIsInR5cCI6ImF0K2p3dCJ9.eyJzdWIiOiIxMjM0NTY3ODkwIn0.c2lnbmF0dXJlLWJ5dGVz";

    // {"alg":"RSA-OAEP","enc":"A256CBC-HS512"} . key . iv . ciphertext . tag
    private const string Jwe = "eyJhbGciOiJSU0EtT0FFUCIsImVuYyI6IkEyNTZDQkMtSFM1MTIifQ.a2V5LWJ5dGVzLWVuYw.aXYtYnl0ZXM.Y2lwaGVy.dGFn";

    // {"alg":"dir","enc":"A256GCM"} with an empty key segment
    private const string JweDir = "eyJhbGciOiJkaXIiLCJlbmMiOiJBMjU2R0NNIn0..aXYtYnl0ZXM.Y2lwaGVy.dGFn";

    public static TheoryData<string> Hits => new()
    {
        Jws,
        Jwe,
        JweDir,
        "Authorization: Bearer " + Jws,
        "GET /api/x?access_token=" + Jws + "&y=1",
        "{\"id_token\":\"" + Jws + "\"}",
        "refresh " + Jwe + " stored",
        // Cut off after the header and its dot, as a shortened log message would be.
        "token: eyJhbGciOiJSUzI1NiIsInR5cCI6ImF0K2p3dCJ9.eyJzd…",
    };

    public static TheoryData<string> Misses => new()
    {
        // Authorize-URL values in which the runner found "eyJ" (GH #718).
        "state=OfzwSRgqguUZjeUXw-TveyJjaQeEOnDAhB_InLqWGT6&x-client-SKU=ID_NET10_0&x-client-ver=8.14.0.0",
        "code_challenge=SkPs2FCaMhae7cp1yGaheyJTSpK7Cs-8uECOzR_pkt4&code_challenge_method=S256",
        "…dq2WgJsjSFT28kxd7o-geyJcYBxH4wqpY&iss=https…",
        "state=AAAAeyJBBBB",
        // A whole JWS glued inside a longer base64url run is not at a token boundary.
        "CfDJ8abc" + Jws,
        // At a boundary and dotted, but the head is random, not JSON.
        "x eyJqXk9mZ2xvcGVy.c2Vjb25k.dGhpcmQ y",
        // Decodes to {"alg":"none"}, one dot, header shorter than 20: not a token.
        "eyJhbGciOiJub25lIn0.x",
        // JSON head without alg or enc.
        "eyJmb28iOiJiYXIifQ.eyJzdWIiOiIxIn0.c2ln",
        "eyJhbGciOiJSUzI1NiJ9 with no dot",
        "a JWT was rejected",
        "ErpCore 1.2.3 on db.example.com",
    };

    [Theory]
    [MemberData(nameof(Hits))]
    public void A_signed_or_encrypted_token_is_found(string line) => Assert.NotNull(JwtInLog.Find(line));

    [Theory]
    [MemberData(nameof(Misses))]
    public void Random_base64url_and_other_dotted_text_is_not(string line) => Assert.Null(JwtInLog.Find(line));
}
