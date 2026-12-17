using Saraj.Core.Logging;
using Saraj.Core.Safety;

namespace Saraj.App.Agent;

/// <summary>
/// The review pause: holds the one action waiting for your approval and takes your answer from the panel's
/// Approve and Cancel (or Enter and Esc), from what you say ("yes", "no"), or from a snap if you turned that on.
/// It waits as long as you need (decision D6); stopping or ending the session counts as no.
/// </summary>
internal sealed class ReviewCoordinator : IReviewGate
{
    private readonly Lock gate = new();
    private TaskCompletionSource<bool>? pending;
    private ReviewRequest? request;

    /// <summary>Raised with the request when one starts waiting, and with null when it's answered.</summary>
    public event EventHandler<ReviewRequest?>? Changed;

    public ReviewRequest? Pending
    {
        get
        {
            lock (gate)
            {
                return request;
            }
        }
    }

    public async Task<bool> RequestAsync(ReviewRequest review, CancellationToken cancellationToken)
    {
        var answer = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (gate)
        {
            pending?.TrySetResult(false);
            pending = answer;
            request = review;
        }

        Log.Info($"Review pause ({review.Rule}): waiting for your answer.");
        Changed?.Invoke(this, review);
        try
        {
            using (cancellationToken.Register(() => answer.TrySetResult(false)))
            {
                return await answer.Task.ConfigureAwait(false);
            }
        }
        finally
        {
            var cleared = false;
            lock (gate)
            {
                if (pending == answer)
                {
                    pending = null;
                    request = null;
                    cleared = true;
                }
            }

            if (cleared)
            {
                Changed?.Invoke(this, null);
            }
        }
    }

    /// <param name="deliberate">False for a snap: a card that needs a click ignores it.</param>
    public bool Approve(string how, bool deliberate = true)
    {
        if (!deliberate && Pending is { NeedsClick: true })
        {
            return false;
        }

        return Answer(true, how);
    }

    public bool Decline(string how) => Answer(false, how);

    /// <summary>Your words, while a review waits. True when they answered it.</summary>
    public bool AnswerSpoken(string said) => SpokenAnswer.Review(said) switch
    {
        SpokenCommand.Yes => Approve("by voice", deliberate: false),
        SpokenCommand.No => Decline("by voice"),
        _ => false,
    };

    private bool Answer(bool approve, string how)
    {
        TaskCompletionSource<bool>? waiting;
        lock (gate)
        {
            waiting = pending;
        }

        if (waiting is null || !waiting.TrySetResult(approve))
        {
            return false;
        }

        Log.Info($"Review answered {how}: {(approve ? "approved" : "declined")}.");
        return true;
    }
}
