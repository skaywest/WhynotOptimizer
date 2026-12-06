namespace WhynotOptimizer.Core.Tweaks;

/// <summary>
/// Metadata for a reviewed Windows setting. Definitions are descriptive only;
/// execution support will be added only after a safe rollback is implemented.
/// </summary>
public sealed record TweakDefinition(
    string Id,
    string Name,
    string Description,
    string Category,
    string RiskLevel,
    bool RequiresAdministrator,
    bool IsAvailable);
