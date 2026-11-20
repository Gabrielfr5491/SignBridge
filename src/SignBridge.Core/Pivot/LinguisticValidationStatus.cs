namespace SignBridge.Core.Pivot;

/// <summary>
/// Canonical linguistic validation states for concepts, regional variants, fingerspelling maps and false cognates (Rule #4).
/// </summary>
public static class LinguisticValidationStatus
{
    /// <summary>
    /// Item seeded or imported without verified linguistic citation + deaf reviewer sign-off yet.
    /// </summary>
    public const string PendingValidation = "PENDENTE_VALIDACAO";

    /// <summary>
    /// Item verified against cited linguistic documentation and reviewed by a deaf signer.
    /// </summary>
    public const string Validated = "VALIDADO";

    /// <summary>
    /// Returns whether <paramref name="status"/> matches one of the supported validation status constants.
    /// </summary>
    public static bool IsValid(string? status)
    {
        return string.Equals(status, PendingValidation, StringComparison.Ordinal)
            || string.Equals(status, Validated, StringComparison.Ordinal);
    }

    /// <summary>
    /// Ensures <paramref name="status"/> is one of the allowed validation constants.
    /// </summary>
    public static void EnsureValid(string? status, string paramName)
    {
        if (!IsValid(status))
        {
            throw new ArgumentException(
                $"Validation status '{status}' must be '{PendingValidation}' or '{Validated}'.",
                paramName);
        }
    }
}
