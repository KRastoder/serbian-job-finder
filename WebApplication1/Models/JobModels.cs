using System.Text.Json.Serialization;

namespace SerbianJobFinder.Models;

public sealed record JobPosting
{
    public required string Id { get; init; }
    public required string Title { get; init; }
    public required string Company { get; init; }
    public string? Location { get; init; }
    public string? WorkMode { get; init; }
    public required string Url { get; init; }
    public required string SourceId { get; init; }
    public required string SourceLabel { get; init; }
    public DateTimeOffset? PostedAt { get; init; }
    public bool PostedAtEstimated { get; init; }
    public DateTimeOffset? ValidThrough { get; init; }
    public string? Salary { get; init; }
    public IReadOnlyList<string> Tags { get; init; } = [];
    public string Seniority { get; init; } = "medior";
    public bool IsNew { get; init; }

    // Internal signal: a curated source taxonomy (Infostud standardized
    // position, Joberty domain) confirmed this is an IT listing. Used by the
    // snapshot builder and not sent to the browser.
    [JsonIgnore]
    public bool TechVerified { get; init; }
}

public sealed record JobSourceStatus(
    string Id,
    string Label,
    bool Ok,
    bool Enabled,
    int Count,
    string? Message);

public sealed record JobSearchResponse(
    string Role,
    string RoleLabel,
    IReadOnlyList<JobPosting> Jobs,
    IReadOnlyList<JobSourceStatus> Sources,
    DateTimeOffset FetchedAt,
    bool Cached,
    bool Refreshing = false);

public sealed record SourceHealth(
    string Id,
    string Label,
    bool Ok,
    bool Enabled,
    int Count,
    string? Message,
    DateTimeOffset? LastCheckedAt,
    DateTimeOffset? LastSuccessAt,
    int SuccessCount,
    int FailureCount);

public sealed record HealthResponse(
    string Status,
    DateTimeOffset CheckedAt,
    IReadOnlyList<SourceHealth> Sources);

public sealed record SourceFetchResult(
    IReadOnlyList<JobPosting> Jobs,
    bool Enabled = true,
    string? Error = null)
{
    public static SourceFetchResult Empty(bool enabled = true, string? error = null) =>
        new([], enabled, error);
}
