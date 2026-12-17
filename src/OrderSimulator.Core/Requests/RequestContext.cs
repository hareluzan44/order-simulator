namespace OrderSimulator.Core.Requests;

/// <summary>
/// Data that belongs to one HTTP request. Must be Scoped: shared between requests,
/// one user's identity would end up in another user's order.
/// </summary>
public sealed class RequestContext
{
    public Guid CorrelationId { get; private set; }
    public DateTimeOffset StartTime { get; private set; }
    public string UserAgent { get; private set; } = "";

    /// <summary>Null until the caller is authenticated.</summary>
    public string? UserId { get; private set; }

    public void Start(Guid correlationId, DateTimeOffset startTime, string userAgent)
    {
        CorrelationId = correlationId;
        StartTime = startTime;
        UserAgent = userAgent;
    }

    public void SetUser(string? userId) => UserId = userId;
}
