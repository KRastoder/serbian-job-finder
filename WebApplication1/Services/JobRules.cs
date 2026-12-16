using SerbianJobFinder.Models;

namespace SerbianJobFinder.Services;

/// <summary>
/// Pure snapshot rules shared by the search service and the unit tests.
/// </summary>
public static class JobRules
{
    /// <summary>
    /// A job is active when it has a posted date inside the requested window
    /// and its application deadline has not passed yet.
    /// </summary>
    public static bool IsActive(JobPosting job, DateTimeOffset now, DateTimeOffset? cutoff = null) =>
        job.PostedAt is { } postedAt
        && (cutoff is null || postedAt >= cutoff)
        && (job.ValidThrough is null || job.ValidThrough >= now);

    /// <summary>
    /// Only a real posted date from the last 24 hours counts as "Novo".
    /// Estimated dates (derived by Joberty from the expiry date) never
    /// trigger the badge.
    /// </summary>
    public static bool IsNew(JobPosting job, DateTimeOffset now) =>
        !job.PostedAtEstimated
        && job.PostedAt is { } postedAt
        && postedAt >= now.AddHours(-24);
}
