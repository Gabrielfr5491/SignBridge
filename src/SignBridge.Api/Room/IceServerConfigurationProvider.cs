using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace SignBridge.Api.Room;

/// <summary>
/// Resolves WebRTC STUN and optional TURN relay configuration, preferring short-lived HMAC ephemeral
/// TURN credentials (coturn REST API) whenever <c>SIGNBRIDGE_TURN_SHARED_SECRET</c> is configured.
/// </summary>
public sealed class IceServerConfigurationProvider
{
    public const string StunEnvVar = "SIGNBRIDGE_STUN_URLS";
    public const string TurnUrlEnvVar = "SIGNBRIDGE_TURN_URL";
    public const string TurnUsernameEnvVar = "SIGNBRIDGE_TURN_USERNAME";
    public const string TurnCredentialEnvVar = "SIGNBRIDGE_TURN_CREDENTIAL";
    public const string TurnSharedSecretEnvVar = "SIGNBRIDGE_TURN_SHARED_SECRET";
    public const string TurnTtlSecondsEnvVar = "SIGNBRIDGE_TURN_TTL_SECONDS";
    public const int DefaultTurnTtlSeconds = 600;

    private static readonly string[] DefaultStunUrls =
    [
        "stun:stun.l.google.com:19302",
        "stun:stun1.l.google.com:19302",
    ];

    public static IceConfigResponseDto GetIceConfig()
    {
        string? rawStun = Environment.GetEnvironmentVariable(StunEnvVar);
        string[] stunUrls = string.IsNullOrWhiteSpace(rawStun)
            ? DefaultStunUrls
            : rawStun.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        if (stunUrls.Length == 0)
        {
            stunUrls = DefaultStunUrls;
        }

        List<IceServerConfigDto> servers = [new IceServerConfigDto(stunUrls)];

        string? turnUrl = Environment.GetEnvironmentVariable(TurnUrlEnvVar);
        bool turnConfigured = !string.IsNullOrWhiteSpace(turnUrl);
        if (!turnConfigured)
        {
            return new IceConfigResponseDto(servers, TurnConfigured: false);
        }

        string? sharedSecret = Environment.GetEnvironmentVariable(TurnSharedSecretEnvVar);
        if (!string.IsNullOrWhiteSpace(sharedSecret))
        {
            int ttlSeconds = ResolveTurnTtlSeconds();
            (string ephemeralUser, string ephemeralCredential) = GenerateEphemeralTurnCredentials(
                sharedSecret.Trim(),
                ttlSeconds,
                DateTimeOffset.UtcNow);

            servers.Add(new IceServerConfigDto([turnUrl!.Trim()], ephemeralUser, ephemeralCredential));
            return new IceConfigResponseDto(
                servers,
                TurnConfigured: true,
                EphemeralCredentials: true,
                TtlSeconds: ttlSeconds);
        }

        string? username = Environment.GetEnvironmentVariable(TurnUsernameEnvVar);
        string? credential = Environment.GetEnvironmentVariable(TurnCredentialEnvVar);
        servers.Add(new IceServerConfigDto([turnUrl!.Trim()], username, credential));

        return new IceConfigResponseDto(servers, TurnConfigured: true, EphemeralCredentials: false, TtlSeconds: null);
    }

    [SuppressMessage(
        "Security",
        "CA5350:Do Not Use Weak Cryptographic Algorithms",
        Justification = "coturn TURN REST ephemeral credential specification (RFC/draft-uberti-behave-turn-rest) mandates HMAC-SHA1.")]
    public static (string Username, string Credential) GenerateEphemeralTurnCredentials(
        string sharedSecret,
        int ttlSeconds,
        DateTimeOffset nowUtc)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sharedSecret);
        int clampedTtl = Math.Clamp(ttlSeconds, 60, 86_400);
        long expiresAtUnix = nowUtc.ToUnixTimeSeconds() + clampedTtl;
        string nonce = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(8));
        string username = string.Create(CultureInfo.InvariantCulture, $"{expiresAtUnix}:{nonce}");

        byte[] hmac = HMACSHA1.HashData(
            Encoding.UTF8.GetBytes(sharedSecret),
            Encoding.UTF8.GetBytes(username));

        return (username, Convert.ToBase64String(hmac));
    }

    private static int ResolveTurnTtlSeconds()
    {
        string? raw = Environment.GetEnvironmentVariable(TurnTtlSecondsEnvVar);
        if (int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsed))
        {
            return Math.Clamp(parsed, 60, 86_400);
        }

        return DefaultTurnTtlSeconds;
    }
}
