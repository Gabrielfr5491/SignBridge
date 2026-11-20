namespace SignBridge.Core.Geometry;

/// <summary>
/// Semantic inflection categories derived from wrist displacement vectors on directional verbs.
/// </summary>
public enum DirectionalVerbDirection
{
    /// <summary>
    /// No dominant horizontal or sagittal directional inflection exceeds the threshold.
    /// </summary>
    None = 0,

    /// <summary>
    /// Movement directed outward from signer (+Z in glTF): first-person subject to second-person object (<c>1S_TO_2S</c>).
    /// </summary>
    FirstToSecond = 1,

    /// <summary>
    /// Movement directed inward toward signer (-Z in glTF): second-person subject to first-person object (<c>2S_TO_1S</c>).
    /// </summary>
    SecondToFirst = 2,

    /// <summary>
    /// Lateral movement along +X in glTF (<c>LEFT_TO_RIGHT</c>).
    /// </summary>
    LeftToRight = 3,

    /// <summary>
    /// Lateral movement along -X in glTF (<c>RIGHT_TO_LEFT</c>).
    /// </summary>
    RightToLeft = 4,
}

/// <summary>
/// Canonical wire strings shared between geometry evaluation, semantic pivot translation and SignalR contracts.
/// </summary>
public static class DirectionalVerbCodes
{
    public const string None = "NONE";
    public const string FirstToSecond = "1S_TO_2S";
    public const string SecondToFirst = "2S_TO_1S";
    public const string LeftToRight = "LEFT_TO_RIGHT";
    public const string RightToLeft = "RIGHT_TO_LEFT";

    /// <summary>
    /// Maps a <see cref="DirectionalVerbDirection"/> enum value to its canonical wire string.
    /// </summary>
    public static string ToWireCode(DirectionalVerbDirection direction)
    {
        return direction switch
        {
            DirectionalVerbDirection.None => None,
            DirectionalVerbDirection.FirstToSecond => FirstToSecond,
            DirectionalVerbDirection.SecondToFirst => SecondToFirst,
            DirectionalVerbDirection.LeftToRight => LeftToRight,
            DirectionalVerbDirection.RightToLeft => RightToLeft,
            _ => throw new ArgumentOutOfRangeException(nameof(direction), direction, "Unknown directional verb direction."),
        };
    }
}

