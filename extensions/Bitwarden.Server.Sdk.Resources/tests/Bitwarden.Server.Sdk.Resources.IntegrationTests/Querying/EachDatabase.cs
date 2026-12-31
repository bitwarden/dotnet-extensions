using Bitwarden.Server.Sdk.Database;

namespace Bitwarden.Server.Sdk.Resources.IntegrationTests.Querying;

public sealed class EachDatabase : TheoryData<DatabaseProvider>
{
    public EachDatabase()
        : base(Enum.GetValues<DatabaseProvider>())
    {
    }
}
