using ZeroCoolVenue.Shared.UI.Features.Setup;

namespace ZeroCoolVenue.Web.Features.Setup;

public sealed record SetupStepEvaluationInput(
    string StepKey,
    string Classification,
    string Status);

public sealed record SetupProgressCalculationResult(
    int ProgressPercent,
    int CompletedApplicableCount,
    int TotalApplicableCount,
    int RequiredRemainingCount,
    int RecommendedRemainingCount,
    bool CanRequestGoLive,
    string? RecommendedNextStepKey);

public static class SetupProgressCalculator
{
    public static bool CountsTowardProgress(string classification, string status)
    {
        if (string.Equals(classification, SetupStepClassifications.Optional, StringComparison.Ordinal))
        {
            return false;
        }

        if (string.Equals(status, SetupStepStatuses.NotAvailableYet, StringComparison.Ordinal))
        {
            return false;
        }

        return string.Equals(classification, SetupStepClassifications.Required, StringComparison.Ordinal)
            || string.Equals(classification, SetupStepClassifications.Recommended, StringComparison.Ordinal);
    }

    public static bool IsAddressed(string classification, string status)
    {
        if (string.Equals(status, SetupStepStatuses.Complete, StringComparison.Ordinal))
        {
            return true;
        }

        return string.Equals(classification, SetupStepClassifications.Recommended, StringComparison.Ordinal)
            && string.Equals(status, SetupStepStatuses.Skipped, StringComparison.Ordinal);
    }

    public static SetupProgressCalculationResult Calculate(
        IReadOnlyList<SetupStepEvaluationInput> steps,
        SelfServeSetupPolicyOptions? policyOptions = null)
    {
        ArgumentNullException.ThrowIfNull(steps);
        _ = policyOptions ?? new SelfServeSetupPolicyOptions();

        var totalApplicable = 0;
        var completedApplicable = 0;
        var requiredRemaining = 0;
        var recommendedRemaining = 0;
        var nonReviewRequiredIncomplete = 0;

        string? firstIncompleteRequired = null;
        string? reviewStepKey = null;
        var reviewComplete = false;
        string? firstIncompleteRecommended = null;

        foreach (var step in steps)
        {
            var isRequired = string.Equals(step.Classification, SetupStepClassifications.Required, StringComparison.Ordinal);
            var isRecommended = string.Equals(step.Classification, SetupStepClassifications.Recommended, StringComparison.Ordinal);
            var isNotAvailable = string.Equals(step.Status, SetupStepStatuses.NotAvailableYet, StringComparison.Ordinal);
            var isComplete = string.Equals(step.Status, SetupStepStatuses.Complete, StringComparison.Ordinal);
            var isReviewStep = string.Equals(step.StepKey, SetupStepKeys.ReviewGoLive, StringComparison.Ordinal);

            if (isReviewStep)
            {
                reviewStepKey = step.StepKey;
                reviewComplete = isComplete;
            }

            if (CountsTowardProgress(step.Classification, step.Status))
            {
                totalApplicable++;
                if (IsAddressed(step.Classification, step.Status))
                {
                    completedApplicable++;
                }
            }

            if (isRequired && !isNotAvailable)
            {
                if (!isComplete)
                {
                    requiredRemaining++;
                    if (!isReviewStep)
                    {
                        nonReviewRequiredIncomplete++;
                        firstIncompleteRequired ??= step.StepKey;
                    }
                }
            }
            else if (isRecommended && !isNotAvailable)
            {
                if (!IsAddressed(step.Classification, step.Status))
                {
                    recommendedRemaining++;
                    firstIncompleteRecommended ??= step.StepKey;
                }
            }
        }

        var progressPercent = totalApplicable == 0
            ? 100
            : (int)Math.Round(completedApplicable * 100.0 / totalApplicable, MidpointRounding.AwayFromZero);

        var canRequestGoLive = nonReviewRequiredIncomplete == 0;

        var nextStepKey = firstIncompleteRequired
            ?? (canRequestGoLive && !reviewComplete ? reviewStepKey : null)
            ?? firstIncompleteRecommended;

        return new SetupProgressCalculationResult(
            ProgressPercent: progressPercent,
            CompletedApplicableCount: completedApplicable,
            TotalApplicableCount: totalApplicable,
            RequiredRemainingCount: requiredRemaining,
            RecommendedRemainingCount: recommendedRemaining,
            CanRequestGoLive: canRequestGoLive,
            RecommendedNextStepKey: nextStepKey);
    }
}
