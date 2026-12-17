using Saraj.Core.Safety;

namespace Saraj.App.Agent;

/// <summary>
/// Runs the optional second check before a review card shows, and adds its note to the card. A doubtful answer
/// makes the card need a click (or Enter): a spoken yes or a snap won't approve it. The check never approves anything.
/// </summary>
internal sealed class SecondCheckGate(IReviewGate inner, Func<ISecondCheck?> checker, Func<string> recentWords) : IReviewGate
{
    public async Task<bool> RequestAsync(ReviewRequest request, CancellationToken cancellationToken)
    {
        if (checker() is { } check && await check.CheckAsync(request, recentWords(), cancellationToken).ConfigureAwait(false) is { } opinion)
        {
            var reason = string.IsNullOrWhiteSpace(opinion.Reason) ? "" : $" ({opinion.Reason.TrimEnd('.')})";
            request = request with
            {
                Check = opinion.Verdict switch
                {
                    VerdictKind.Allow => $"Second check: this fits what you asked{reason}.",
                    VerdictKind.Review => $"Second check: not sure this is what you asked{reason}.",
                    _ => $"Second check: this doesn't look like what you asked{reason}. Approve only if you're sure.",
                },
                NeedsClick = opinion.Verdict == VerdictKind.Block,
            };
        }

        return await inner.RequestAsync(request, cancellationToken).ConfigureAwait(false);
    }
}
