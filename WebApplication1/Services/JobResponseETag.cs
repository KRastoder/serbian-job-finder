using System.Security.Cryptography;
using System.Text;
using SerbianJobFinder.Models;

namespace SerbianJobFinder.Services;

/// <summary>
/// Weak ETag for a composed /api/jobs response. The snapshot timestamp makes
/// the tag change as soon as a rebuild finishes, the query signature keeps
/// different filters and sort orders separate, and the per-job signature
/// catches response-time changes such as the rolling "Novo" badge. Weak
/// validation is safe here because Brotli/Gzip variants carry the same JSON
/// meaning.
/// </summary>
public static class JobResponseETag
{
    public static string Create(
        JobSearchResponse response,
        int days,
        bool newestFirst,
        IReadOnlySet<string>? levels,
        string locationId,
        string workId)
    {
        var builder = new StringBuilder(4096);

        builder
            .Append(response.Role).Append('|')
            .Append(days).Append('|')
            .Append(newestFirst).Append('|')
            .Append(locationId).Append('|')
            .Append(workId).Append('|')
            .Append(response.Cached).Append('|')
            .Append(response.Refreshing).Append('|')
            .Append(response.FetchedAt.UtcTicks).Append('|');

        if (levels is not null)
        {
            foreach (var level in levels.Order(StringComparer.Ordinal))
            {
                builder.Append(level).Append(',');
            }
        }

        builder.Append('|');

        foreach (var job in response.Jobs)
        {
            builder
                .Append(job.Id).Append(':')
                .Append(job.IsNew ? '1' : '0')
                .Append(';');
        }

        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(builder.ToString()));
        return $"W/\"{Convert.ToHexString(hash)[..16].ToLowerInvariant()}\"";
    }
}
