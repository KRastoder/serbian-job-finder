namespace SerbianJobFinder.Roles;

public static class JobSourceCatalog
{
    private static readonly HashSet<string> LocalSourceIds =
        new(StringComparer.Ordinal) { "infostud", "helloworld", "joberty", "linkedin", "startit" };

    public static bool IsLocal(string? sourceId) =>
        !string.IsNullOrWhiteSpace(sourceId) && LocalSourceIds.Contains(sourceId);
}
