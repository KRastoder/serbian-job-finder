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

    /// <summary>
    /// Evaluates If-None-Match with RFC 9110 weak comparison: opaque tags match
    /// byte-for-byte regardless of whether either side carries the W/ prefix.
    /// Accepting either form avoids needless full responses when a client or
    /// proxy normalizes the validator. A lone "*" matches any tag.
    /// </summary>
    public static bool MatchesIfNoneMatch(string? header, string etag)
    {
        if (string.IsNullOrWhiteSpace(header)
            || string.IsNullOrWhiteSpace(etag))
        {
            return false;
        }

        var target = StripWeakPrefix(etag.Trim());

        foreach (var raw in header.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (raw == "*")
            {
                return true;
            }

            var candidate = StripWeakPrefix(raw);

            if (candidate.Length > 0 && candidate.Equals(target, StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    private static string StripWeakPrefix(string value) =>
        value.StartsWith("W/", StringComparison.Ordinal) ? value[2..] : value;
}
