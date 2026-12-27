using System.Globalization;
using Bitwarden.Server.Sdk.Resources.Querying;

namespace Bitwarden.Server.Sdk.Service.Tests.TestHost;

internal static class ParityAnswers
{
    public static ParityItem Item(string id, string note) => new() { Id = id, Name = "item", Quantity = 1, Note = note };

    public static Paged<ParityItem> Three(string note) =>
        new([Item("one", note), Item("two", note), Item("three", note)], 3);

    // A record formats its values in the current culture, so the recorded answers would differ between machines.
    public static string Invariant(Func<string> note)
    {
        var culture = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;

        try
        {
            return note();
        }
        finally
        {
            CultureInfo.CurrentCulture = culture;
        }
    }
}
