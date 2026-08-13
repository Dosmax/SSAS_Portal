using System.Security.Cryptography;
using System.Text;

namespace SsasStudio.Api.Contracts.Metadata;

/// <summary>
/// Produces the opaque <c>physicalKey</c> the browser uses to tell that a Level and its
/// underlying Column are the same field, so it can refuse to place both on one axis
/// (TASK-0017's duplicate guard).
///
/// The browser used to build that key itself, by concatenating the table and column names --
/// which is precisely why the physical column name had to be on the wire, hidden columns
/// included. The key is computed here instead, and the name stays on the server (TASK-0023).
///
/// It is a keyed hash, not a hash: a bare digest of "Table::Column" would still be an oracle,
/// since anyone can hash a guessed name and compare. The key is random per process, so the
/// digest cannot be reversed or confirmed, and it is stable for as long as any one client
/// session's metadata snapshot is. Nothing persists it: the analysis definition stores object
/// IDs, and the guard re-resolves them against whatever snapshot is current.
/// </summary>
public static class PhysicalKeyProtector
{
    private static readonly byte[] Key = RandomNumberGenerator.GetBytes(32);

    /// <summary>
    /// The same table/column pair always yields the same key within one process, which is
    /// what makes the Level-versus-Column comparison work; different pairs practically never
    /// collide. The separator is a NUL rather than "::" so that ("A::B", "C") and
    /// ("A", "B::C") cannot produce one key -- a column name may legitimately contain a
    /// colon.
    /// </summary>
    public static string Compute(string tableName, string columnName)
    {
        var payload = Encoding.UTF8.GetBytes($"{tableName}\0{columnName}");
        var digest = HMACSHA256.HashData(Key, payload);

        // 128 bits, URL-safe and padding-free: enough that a collision is not a practical
        // concern for one model's field count, short enough to keep the payload small.
        return Convert.ToBase64String(digest.AsSpan(0, 16))
            .Replace('+', '-')
            .Replace('/', '_')
            .TrimEnd('=');
    }
}
