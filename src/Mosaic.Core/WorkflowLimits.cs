namespace Mosaic.Core;

/// <summary>Resource bounds applied by the trusted host for each workflow.</summary>
public sealed record WorkflowLimits(
    int MaximumSteps = 12,
    int MaximumInputBytes = 32_768,
    int MaximumOutputBytes = 65_536,
    int MaximumLoopIterations = 16)
{
    /// <summary>The largest arguments one tool call may get once its references are filled in.</summary>
    public int MaximumStepArgumentBytes { get; init; } = 1_048_576;

    /// <summary>The largest result one tool call may return.</summary>
    public int MaximumStepResultBytes { get; init; } = 1_048_576;

    /// <summary>The largest size of all results together while a plan runs.</summary>
    public int MaximumTotalResultBytes { get; init; } = 8_388_608;

    internal void Validate()
    {
        if (MaximumStepArgumentBytes < 1 || MaximumStepResultBytes < 1 || MaximumTotalResultBytes < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(WorkflowLimits), "Byte limits must be positive.");
        }
        if (MaximumSteps is < 1 or > 100 || MaximumInputBytes is < 1 or > 1_048_576 || MaximumOutputBytes is < 1 or > 1_048_576 || MaximumLoopIterations is < 1 or > 100)
        {
            throw new ArgumentOutOfRangeException(nameof(WorkflowLimits), "Workflow limits are outside the supported range.");
        }
    }
}
