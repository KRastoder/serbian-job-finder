using SerbianJobFinder.Models;
using SerbianJobFinder.Roles;

namespace SerbianJobFinder.Services;

/// <summary>
/// A job board that can be queried for a role. Implementations are registered
/// in display order (health endpoint and source lists follow registration
/// order) and are fanned out in parallel by <see cref="JobSearchService"/>.
/// </summary>
public interface IJobSource
{
    string Id { get; }

    string Label { get; }

    Task<SourceFetchResult> FetchAsync(JobRole role, CancellationToken cancellationToken);
}

/// <summary>
/// Optional capability for boards that can be queried more cheaply for the
/// newest listings. The 24h view uses this lane with a much shorter cache and
/// a targeted first-page query; boards without it fall back to
/// <see cref="IJobSource.FetchAsync"/>.
/// </summary>
public interface IFreshJobSource
{
    Task<SourceFetchResult> FetchFreshAsync(JobRole role, CancellationToken cancellationToken);
}
