namespace Bitwarden.Server.Sdk.Resources.Endpoints;

/// <summary>
/// Converts binding and validation keys into pointers into the request document.
/// </summary>
internal static class RequestPointer
{
    /// <summary>
    /// Turns a key such as <c>Data.Email</c> into a JSON Pointer such as <c>/data/attributes/email</c>.
    /// </summary>
    /// <param name="key">The key, as binding or validation names it. Empty refers to the document as a whole.</param>
    /// <param name="plainData">True when <c>data</c> is a bulk action's plain input rather than a resource.</param>
    internal static string For(string key, bool plainData = false)
    {
        if (string.IsNullOrEmpty(key))
        {
            return "/data";
        }

        // A body error is keyed as a JSON path ("$.data.email") whose root segment is not part
        // of a pointer. A collection's items are indexed ("$.data[1].lid", or "Data[1].Name"
        // from validation), and an index is a segment of its own in a pointer.
        var segments = Segments(key)
            .Where(segment => segment.Length > 0 && segment != "$")
            .ToArray();

        if (segments.Length == 0)
        {
            return "/data";
        }

        if (plainData)
        {
            // A key starting with "$" names the wire's own members, so an "every" in it is the caller's.
            return segments is ["data", "every" or "each", .. var rest] && !key.StartsWith('$')
                ? string.Join('/', ["/data", .. rest])
                : '/' + string.Join('/', segments);
        }

        if (segments is ["data", var index, ..] && int.TryParse(index, out _))
        {
            return segments.Length > 2 && segments[2] is not ("id" or "type" or "lid")
                ? $"/data/{index}/attributes/" + string.Join('/', segments[2..])
                : '/' + string.Join('/', segments);
        }

        // Anything below the resource itself lives under attributes on the wire.
        return segments is ["data", var member, ..] && member is not ("id" or "type")
            ? "/data/attributes/" + string.Join('/', segments[1..])
            : '/' + string.Join('/', segments);
    }

    /// <summary>
    /// A key's segments as they are named on the wire: member names camel-cased, and bracketed indexes and
    /// dictionary keys kept as they are.
    /// </summary>
    private static IEnumerable<string> Segments(string key)
    {
        var at = 0;

        while (at < key.Length)
        {
            if (key[at] == '[')
            {
                var close = key.IndexOf(']', at + 1);
                var end = close < 0 ? key.Length : close;

                yield return key[(at + 1)..end].Replace("~", "~0", StringComparison.Ordinal).Replace("/", "~1", StringComparison.Ordinal);

                at = end + 1;
            }
            else if (key[at] == '.')
            {
                at++;
            }
            else
            {
                var end = key.IndexOfAny(['.', '['], at);
                end = end < 0 ? key.Length : end;

                yield return char.ToLowerInvariant(key[at]) + key[(at + 1)..end];

                at = end;
            }
        }
    }
}
