using System.Text.RegularExpressions;

namespace ZeroCoolVenue.Web.Features.Reviews;

public sealed record ReviewSpamEvaluation(bool IsFlagged, string? SignalSummary);

/// <summary>
/// Heuristic spam-signal detector for post-event reviews.
/// Flags suspicious submissions for human moderation; never auto-rejects or deletes a customer review.
/// </summary>
public static partial class ReviewSpamSignalDetector
{
    private const int MaxSignalSummaryLength = 500;
    private const int LinkStuffingThreshold = 2;

    public static ReviewSpamEvaluation Evaluate(
        string reviewText,
        string? websiteHoneypot,
        bool isDuplicateText)
    {
        var signals = new List<string>(4);

        if (!string.IsNullOrWhiteSpace(websiteHoneypot))
        {
            signals.Add("HoneypotTriggered");
        }

        if (!string.IsNullOrWhiteSpace(reviewText))
        {
            var linkCount = UrlPatternRegex().Count(reviewText);
            if (linkCount >= LinkStuffingThreshold)
            {
                signals.Add($"ExcessiveLinks({linkCount})");
            }

            if (RepeatedCharacterRunRegex().IsMatch(reviewText))
            {
                signals.Add("RepeatedCharacters");
            }
        }

        if (isDuplicateText)
        {
            signals.Add("DuplicateReviewText");
        }

        if (signals.Count == 0)
        {
            return new ReviewSpamEvaluation(false, null);
        }

        var summary = string.Join("; ", signals);
        if (summary.Length > MaxSignalSummaryLength)
        {
            summary = summary[..MaxSignalSummaryLength];
        }

        return new ReviewSpamEvaluation(true, summary);
    }

    public static string NormalizeForDuplicateCheck(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return string.Empty;
        }

        return WhitespaceRunRegex().Replace(text.Trim(), " ").ToLowerInvariant();
    }

    [GeneratedRegex(@"(?:https?://|www\.)\S+", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex UrlPatternRegex();

    [GeneratedRegex(@"(.)\1{9,}", RegexOptions.CultureInvariant)]
    private static partial Regex RepeatedCharacterRunRegex();

    [GeneratedRegex(@"\s+", RegexOptions.CultureInvariant)]
    private static partial Regex WhitespaceRunRegex();
}
