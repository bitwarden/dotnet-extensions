namespace Bitwarden.Server.Sdk.Resources.Tests;

public sealed class BulkBodiesWithoutResources : TheoryData<string, string, string>
{
    private const string NotAList = "\"data\" must be a list of resources.";
    private const string NotAnObject = "A resource must be an object.";
    private const string NoAttributes = "A resource must carry its fields in an \"attributes\" object.";

    public BulkBodiesWithoutResources()
    {
        Add(new TheoryDataRow<string, string, string>(
            """
            {}
            """,
            "/data",
            NotAList)
        { TestDisplayName = "Data missing" });

        Add(new TheoryDataRow<string, string, string>(
            """
            {"data":null}
            """,
            "/data",
            NotAList)
        { TestDisplayName = "Data null" });

        Add(new TheoryDataRow<string, string, string>(
            """
            {"data":{"type":"widget","attributes":{}}}
            """,
            "/data",
            NotAList)
        { TestDisplayName = "Data an object" });

        Add(new TheoryDataRow<string, string, string>(
            """
            {"Data":[{"type":"widget","attributes":{}}]}
            """,
            "/data",
            NotAList)
        { TestDisplayName = "Data in another casing" });

        Add(new TheoryDataRow<string, string, string>(
            """
            {"data":[{"type":"widget","attributes":{}},null]}
            """,
            "/data/1",
            NotAnObject)
        { TestDisplayName = "Item null" });

        Add(new TheoryDataRow<string, string, string>(
            """
            {"data":[5]}
            """,
            "/data/0",
            NotAnObject)
        { TestDisplayName = "Item a number" });

        Add(new TheoryDataRow<string, string, string>(
            """
            {"data":[{"type":"widget","attributes":{}},{"type":"widget","name":"a"}]}
            """,
            "/data/1/attributes",
            NoAttributes)
        { TestDisplayName = "Attributes missing" });

        Add(new TheoryDataRow<string, string, string>(
            """
            {"data":[{"type":"widget","attributes":null}]}
            """,
            "/data/0/attributes",
            NoAttributes)
        { TestDisplayName = "Attributes null" });

        Add(new TheoryDataRow<string, string, string>(
            """
            {"data":[{"type":"widget","attributes":5}]}
            """,
            "/data/0/attributes",
            NoAttributes)
        { TestDisplayName = "Attributes a number" });

        Add(new TheoryDataRow<string, string, string>(
            """
            {"data":[{"type":"widget","Attributes":{"name":"a"}}]}
            """,
            "/data/0/attributes",
            NoAttributes)
        { TestDisplayName = "Attributes in another casing" });
    }
}
