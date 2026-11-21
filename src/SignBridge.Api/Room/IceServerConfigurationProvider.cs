namespace SignBridge.Api.Room;

/// <summary>
/// Resolves WebRTC STUN and optional TURN relay configuration from environment/configuration settings.
/// </summary>
public sealed class IceServerConfigurationProvider
{
    public const string StunEnvVar = "SIGNBRIDGE_STUN_URLS";
    public const string TurnUrlEnvVar = "SIGNBRIDGE_TURN_URL";
    public const string TurnUsernameEnvVar = "SIGNBRIDGE_TURN_USERNAME";
    public const string TurnCredentialEnvVar = "SIGNBRIDGE_TURN_CREDENTIAL";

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
        if (turnConfigured)
        {
            string? username = Environment.GetEnvironmentVariable(TurnUsernameEnvVar);
            string? credential = Environment.GetEnvironmentVariable(TurnCredentialEnvVar);
            servers.Add(new IceServerConfigDto([turnUrl!.Trim()], username, credential));
        }

        return new IceConfigResponseDto(servers, turnConfigured);
    }
}

