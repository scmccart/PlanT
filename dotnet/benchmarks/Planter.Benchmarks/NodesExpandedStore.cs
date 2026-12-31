using System.Globalization;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace Planter.Benchmarks;

/// <summary>
/// The hand-off <see cref="NodesExpandedColumn"/> and <see cref="NodesExpandedDiagnoser"/> share
/// with every benchmark class's <c>[GlobalSetup]</c>.
/// </summary>
/// <remarks>
/// BenchmarkDotNet runs each benchmark case in its own isolated child process by default, so an
/// in-memory registry populated in <c>[GlobalSetup]</c> (which executes in that child process) is
/// invisible to the column and diagnoser, which run back in the host process once results are
/// reported — an in-process <c>ConcurrentDictionary</c> does not cross that boundary. This store
/// instead writes one small file per benchmark case under a fixed, independently-computed
/// directory (<see cref="RepoLocator.RepoRoot"/>-relative, so both processes agree on the path
/// without any shared state), and reads it back the same way.
/// </remarks>
internal static class NodesExpandedStore
{
    private static readonly string Directory = Path.Combine(RepoLocator.RepoRoot, "artifacts", "benchmarks", "nodes-expanded");

    /// <summary>Clears any stale files from a previous run; call once, in the host process, before any benchmark case runs.</summary>
    public static void Reset()
    {
        if (System.IO.Directory.Exists(Directory))
        {
            System.IO.Directory.Delete(Directory, recursive: true);
        }

        System.IO.Directory.CreateDirectory(Directory);
    }

    /// <summary>Records <paramref name="nodesExpanded"/> for this benchmark case; called from <c>[GlobalSetup]</c>, which runs in the case's own child process.</summary>
    public static void Write(Type benchmarkType, int nodesExpanded, IEnumerable<object?> paramValues)
    {
        System.IO.Directory.CreateDirectory(Directory);
        File.WriteAllText(PathFor(benchmarkType, paramValues), nodesExpanded.ToString(CultureInfo.InvariantCulture));
    }

    /// <summary>Reads back what <see cref="Write"/> recorded for this benchmark case; called from the host process once the case's child process has reported its results.</summary>
    public static bool TryRead(Type benchmarkType, IEnumerable<object?> paramValues, out int nodesExpanded)
    {
        var path = PathFor(benchmarkType, paramValues);
        if (File.Exists(path) && int.TryParse(File.ReadAllText(path), NumberStyles.Integer, CultureInfo.InvariantCulture, out nodesExpanded))
        {
            return true;
        }

        nodesExpanded = 0;
        return false;
    }

    // The sanitized prefix is for human readability when browsing artifacts/benchmarks/nodes-expanded/
    // only; it is lossy (distinct keys can sanitize to the same prefix), so uniqueness across
    // distinct keys is carried entirely by the SHA-256 suffix below.
    private static string PathFor(Type benchmarkType, IEnumerable<object?> paramValues)
    {
        var key = BuildKey(benchmarkType, paramValues);
        var prefix = SanitizeForFileName(key);
        if (prefix.Length > 80)
        {
            prefix = prefix[..80];
        }

        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key)))[..16];
        return Path.Combine(Directory, $"{prefix}_{hash}.txt");
    }

    private static string BuildKey(Type benchmarkType, IEnumerable<object?> paramValues) =>
        benchmarkType.FullName + "|" + string.Join("|", paramValues.Select(static v => v?.ToString() ?? "null"));

    private static string SanitizeForFileName(string key) =>
        new([.. key.Select(static c => char.IsLetterOrDigit(c) ? c : '_')]);
}