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
