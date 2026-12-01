using Transom.Core.Credentials;
using Transom.Core.MicroBlog;
using Transom.Core.Models;

namespace Transom.Core.Providers.MicroBlog;

/// <summary>The Micro.blog <see cref="ITimelineProvider"/> (SPEC.md §6.3).</summary>
public sealed class MicroBlogTimelineProvider : ITimelineProvider
{
    private readonly TimelineClient _client;
    private readonly ICredentialStore _credentialStore;
    private readonly string _accountId;

    /// <summary>Creates the provider for the account stored under <paramref name="accountId"/>.</summary>
    public MicroBlogTimelineProvider(TimelineClient client, ICredentialStore credentialStore, string accountId)
    {
        _client = client;
        _credentialStore = credentialStore;
        _accountId = accountId;
    }

    /// <inheritdoc />
    public async Task<TimelinePage> GetFeedAsync(FeedKind kind, PageRequest page, CancellationToken cancellationToken)
    {
        var path = kind switch
        {
            FeedKind.Timeline => "/posts/timeline",
            _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "This feed isn't supported yet."),
        };
        var token = _credentialStore.TryGet(_accountId)
            ?? throw new InvalidOperationException("No Micro.blog account is signed in.");

        return await _client.GetFeedAsync(token, path, page, cancellationToken).ConfigureAwait(false);
    }
}