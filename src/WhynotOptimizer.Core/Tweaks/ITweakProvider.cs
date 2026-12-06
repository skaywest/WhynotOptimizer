namespace WhynotOptimizer.Core.Tweaks;

/// <summary>
/// Read-only catalog contract. Deliberately contains no apply/execute method yet.
/// </summary>
public interface ITweakProvider
{
    IReadOnlyList<TweakDefinition> GetDefinitions();
}
