using System.ComponentModel.DataAnnotations;
using System.Reflection;
using System.Text.Json;
using Bitwarden.Server.Sdk.Errors;
using Bitwarden.Server.Sdk.Resources.Endpoints;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Primitives;

namespace Bitwarden.Server.Sdk.Resources.Tests.Endpoints;

public sealed class RequestRefusalTests
{
    [Fact]
    public async Task Unprocessable_Errors_InModelStateOrderWithTheirSources()
    {
        var http = Http();
        var sources = new Dictionary<string, ErrorSource> { ["q"] = new() { Parameter = "q" } };

        await RequestRefusal.Unprocessable([new("Data.Email", "Bad email."), new("q", "Bad query.")], sources, []).ExecuteAsync(http);

        Assert.Equal(422, http.Response.StatusCode);
        var errors = Errors(http);
        Assert.Collection(
            errors,
            error =>
            {
                Assert.Equal("Bad query.", error.Detail);
                Assert.Equal("q", error.Parameter);
                Assert.Null(error.Pointer);
            },
            error =>
            {
                Assert.Equal("Bad email.", error.Detail);
                Assert.Null(error.Parameter);
                Assert.Equal("/data/attributes/email", error.Pointer);
            });
        Assert.All(errors, error => Assert.Equal("422", error.Status));
    }

    [Fact]
    public async Task Errors_Status_WrittenWithIt()
    {
        var http = Http();

        await RequestRefusal.Errors(409, [new Error { Status = "409", Detail = "Taken." }]).ExecuteAsync(http);

        Assert.Equal(409, http.Response.StatusCode);
        Assert.Equal("Taken.", Assert.Single(Errors(http)).Detail);
    }

    [Theory]
    [InlineData(new[] { "many" }, "many")]
    [InlineData(new[] { "1", "2" }, "1,2")]
    public void CheckSimple_HeaderNotAValue_RefusedAsJoined(string[] sent, string value)
    {
        var http = Http();
        http.Request.Headers["X-Count"] = new StringValues(sent);

        var (errors, _) = CheckSimple("count", ValuePlace.Header, required: true, http, modelName: "X-Count");

        Assert.Equal([new ModelError("X-Count", $"The value '{value}' is not valid.")], errors);
    }

    [Fact]
    public void CheckSimple_RouteValueNotAValue_RefusedWithAPointer()
    {
        var http = Http();
        http.Request.RouteValues["count"] = "many";

        var (errors, sources) = CheckSimple("count", ValuePlace.RouteOrQuery, required: true, http);

        Assert.Equal([new ModelError("count", "The value 'many' is not valid.")], errors);
        Assert.Equal("/count", sources["count"].Pointer);
    }

    [Fact]
    public void CheckSimple_RouteOnlyValueAbsent_Required()
    {
        var http = Http("?count=1");

        var (errors, _) = CheckSimple("count", ValuePlace.Route, required: true, http);

        Assert.Equal([new ModelError("count", "The count field is required.")], errors);
    }

    [Fact]
    public void CheckSimple_RouteOrQueryNotInTheRoute_ReadFromTheQuery()
    {
        var (errors, sources) = CheckSimple("count", ValuePlace.RouteOrQuery, required: true, Http("?count=x"));

        Assert.Equal([new ModelError("count", "The value 'x' is not valid.")], errors);
        Assert.Equal("count", sources["count"].Parameter);
    }

    [Theory]
    [InlineData("?count=x&count=2", "The value 'x,2' is not valid.")]
    [InlineData("?count=2&count=x", null)]
    [InlineData("?count=&count=2", "The value '2' is invalid.")]
    public void CheckSimple_SentTwice_TheFirstChecked(string query, string? refusal)
    {
        var (errors, _) = CheckSimple("count", ValuePlace.Query, required: true, Http(query));

        Assert.Equal(refusal is null ? [] : [new ModelError("count", refusal)], errors);
    }

    [Theory]
    [InlineData("?count=", "")]
    [InlineData("?count=%20", " ")]
    public void CheckSimple_BlankForAValueThatCannotBeNull_Invalid(string query, string value)
    {
        var (errors, _) = CheckSimple("count", ValuePlace.Query, required: true, Http(query));

        Assert.Equal([new ModelError("count", $"The value '{value}' is invalid.")], errors);
    }

    [Theory]
    [InlineData("limit")]
    [InlineData("name")]
    public void CheckSimple_EmptyForAValueThatCanBeNull_Nothing(string name)
    {
        var (errors, _) = CheckSimple(name, ValuePlace.Query, required: false, Http($"?{name}="));

        Assert.Empty(errors);
    }

    [Fact]
    public void CheckSimple_ArrayWithBadValues_EachNamed()
    {
        var (errors, _) = CheckSimple("ids", ValuePlace.Query, required: false, Http("?ids=1&ids=&ids=x&ids=%20&ids=y"));

        Assert.Equal(
            [
                new ModelError("ids", "The value '' is invalid."),
                new ModelError("ids", "The value 'x' is not valid."),
                new ModelError("ids", "The value ' ' is invalid."),
                new ModelError("ids", "The value 'y' is not valid."),
            ],
            errors);
    }

    [Fact]
    public void CheckSimple_WhitespaceForANullableValue_NotValid()
    {
        var (errors, _) = CheckSimple("limit", ValuePlace.Query, required: false, Http("?limit=%20"));

        Assert.Equal([new ModelError("limit", "The value ' ' is not valid.")], errors);
    }

    [Theory]
    [InlineData("?title=x&title=", null)]
    [InlineData("?title=&title=x", "The title field is required.")]
    public void CheckSimple_SentTwiceOnceBlank_TheFirstChecked(string query, string? refusal)
    {
        var (errors, _) = CheckSimple("title", ValuePlace.Query, required: true, Http(query));

        Assert.Equal(refusal is null ? [] : [("title", refusal)], errors.Select(error => (error.Key, error.Message)));
    }

    [Fact]
    public void CheckSimple_StringArrayWithABlankValue_ValidatedWithNoneInItsPlace()
    {
        var (errors, _) = CheckSimple("names", ValuePlace.Query, required: false, Http("?names=a&names=%20"));

        Assert.Empty(errors);
    }

    [Theory]
    [InlineData("a, ,b,c", null)]
    [InlineData("a,b", "The field codes must be a string or array type with a minimum length of '3'.")]
    public void CheckSimple_HeaderArray_SplitAtCommas(string value, string? refusal)
    {
        var http = Http();
        http.Request.Headers["X-Codes"] = value;

        var (errors, _) = CheckSimple("codes", ValuePlace.Header, required: false, http, modelName: "X-Codes");

        Assert.Equal(refusal is null ? [] : [new ModelError("X-Codes", refusal)], errors);
    }

    [Fact]
    public void CheckMembers_QueryModel_EachMemberThatDoesNotParseByItsSentName()
    {
        var http = Http("?n=many&Flag=maybe&Label=anything&Child=x");
        http.Request.RouteValues["Size"] = "huge";
        http.Request.Headers["X-Level"] = "high";
        var errors = new List<ModelError>();

        RequestRefusal.CheckMembers(http, Parameter(nameof(Handlers.Members), "query"), errors);

        Assert.Equal(
            [
                new ModelError("n", "The value 'many' is not valid for Count."),
                new ModelError("Flag", "The value 'maybe' is not valid for Flag."),
                new ModelError("Size", "The value 'huge' is not valid for Size."),
                new ModelError("X-Level", "The value 'high' is not valid for Level."),
            ],
            errors);
    }

    [Fact]
    public void CheckSimple_NumberTheEnumerationDoesNotHave_Invalid()
    {
        var (errors, _) = CheckSimple("color", ValuePlace.Query, required: true, Http("?color=99"));

        Assert.Equal([new ModelError("color", "The value '99' is invalid.")], errors);
    }

    [Fact]
    public void CheckMembers_NumberTheEnumerationDoesNotHave_Invalid()
    {
        var errors = new List<ModelError>();

        RequestRefusal.CheckMembers(Http("?Color=99"), Parameter(nameof(Handlers.Members), "query"), errors);

        Assert.Equal([new ModelError("Color", "The value '99' is invalid.")], errors);
    }

    [Fact]
    public void CheckMembers_HeaderOfAPositionalRecord_ReadFromTheHeader()
    {
        var http = Http("?X-Count=1");
        http.Request.Headers["X-Count"] = "many";
        var errors = new List<ModelError>();

        RequestRefusal.CheckMembers(http, Parameter(nameof(Handlers.Positional), "query"), errors);

        Assert.Equal([new ModelError("X-Count", "The value 'many' is not valid for Count.")], errors);
    }

    [Fact]
    public void CheckMembers_FormModel_ReadFromTheForm()
    {
        var http = Form(new() { ["n"] = "many" });
        var errors = new List<ModelError>();

        RequestRefusal.CheckMembers(http, Parameter(nameof(Handlers.Members), "form"), errors);

        Assert.Equal([new ModelError("n", "The value 'many' is not valid for Count.")], errors);
    }

    [Fact]
    public void CheckMembers_FormModelWithoutAForm_Nothing()
    {
        var errors = new List<ModelError>();

        RequestRefusal.CheckMembers(Http("?n=many"), Parameter(nameof(Handlers.Members), "form"), errors);

        Assert.Empty(errors);
    }

    [Fact]
    public void EmptyModel_PositionalRecord_ItsDefaults()
    {
        Assert.Equal(new Upload(null!, 0, 5, DayOfWeek.Monday, null), RequestRefusal.EmptyModel(typeof(Upload)));
    }

    [Fact]
    public void EmptyModel_ClassWithAParameterlessConstructor_ThatOne()
    {
        Assert.Equal(0, Assert.IsType<Model>(RequestRefusal.EmptyModel(typeof(Model))).Count);
    }

    [Fact]
    public void EmptyModel_SeveralConstructors_TheOneWithTheFewestParameters()
    {
        Assert.Equal("parameterless", Assert.IsType<TwoConstructors>(RequestRefusal.EmptyModel(typeof(TwoConstructors))).SetBy);
    }

    [Fact]
    public void CheckMembers_ListMembers_EachBadValueReported()
    {
        var http = Http("?Ids=1&Ids=x&Ids=&Colors=99&Limits=&Limits=y&Names=&Assigned=x&Children=x");
        http.Request.Headers["X-Codes"] = "1, z";
        var errors = new List<ModelError>();

        RequestRefusal.CheckMembers(http, Parameter(nameof(Handlers.Lists), "query"), errors);

        Assert.Equal(
            [
                new ModelError("Ids", "The value 'x' is not valid."),
                new ModelError("Ids", "The value '' is invalid."),
                new ModelError("Colors", "The value '99' is invalid."),
                new ModelError("Limits", "The value 'y' is not valid."),
                new ModelError("X-Codes", "The value 'z' is not valid."),
            ],
            errors);
    }

    [Fact]
    public void CheckMembers_ListMemberOfAFormModel_ReadFromTheForm()
    {
        var http = Form(new() { ["Ids"] = new StringValues(["1", "x"]) });
        var errors = new List<ModelError>();

        RequestRefusal.CheckMembers(http, Parameter(nameof(Handlers.Lists), "form"), errors);

        Assert.Equal([new ModelError("Ids", "The value 'x' is not valid.")], errors);
    }

    [Fact]
    public void FillFromForm_FieldsByTheirFormNames_Converted()
    {
        var model = new Model { Count = 1, Label = "old", Flag = true, Size = 3 };

        RequestRefusal.FillFromForm(
            Form(new() { ["n"] = "7", ["Label"] = "new", ["Flag"] = " ", ["Size"] = "", ["Level"] = "x" }),
            Parameter(nameof(Handlers.Members), "form"),
            model);

        Assert.Equal(7, model.Count);
        Assert.Equal("new", model.Label);
        Assert.Null(model.Flag);
        Assert.Equal(3, model.Size);
        Assert.Null(model.Level);
    }

    [Fact]
    public void FillFromForm_FieldNotAValue_LeftAsItWas()
    {
        var model = new Model { Count = 1 };

        RequestRefusal.FillFromForm(Form(new() { ["n"] = "many" }), Parameter(nameof(Handlers.Members), "form"), model);

        Assert.Equal(1, model.Count);
    }

    [Fact]
    public void FillFromForm_BlankString_None()
    {
        var model = new Model { Label = "old" };

        RequestRefusal.FillFromForm(Form(new() { ["Label"] = "" }), Parameter(nameof(Handlers.Members), "form"), model);

        Assert.Null(model.Label);
    }

    [Fact]
    public void FillFromForm_ListsByTheirFormNames_ConvertedWithBlanksAsNone()
    {
        var model = new RenamedMembers();

        RequestRefusal.FillFromForm(
            Form(new()
            {
                ["item-ids"] = new StringValues(["1", "2"]),
                ["item-limits"] = new StringValues(["3", ""]),
                ["item-names"] = new StringValues(["a", " "]),
            }),
            Parameter(nameof(Handlers.Renamed), "form"),
            model);

        Assert.Equal([1, 2], model.Ids!);
        Assert.Equal([3, null], model.Limits!);
        Assert.Equal<IEnumerable<string?>>(["a", null], model.Names);
    }

    [Fact]
    public void FillFromForm_ListTypesByTheirFormNames_ConvertedWithBlanksAsNone()
    {
        var model = new RenamedMembers();

        RequestRefusal.FillFromForm(
            Form(new()
            {
                ["item-codes"] = new StringValues(["1", "2"]),
                ["item-notes"] = new StringValues(["a", " "]),
            }),
            Parameter(nameof(Handlers.Renamed), "form"),
            model);

        Assert.Equal([1, 2], model.Codes!);
        Assert.Equal<IEnumerable<string?>>(["a", null], model.Notes);
    }

    [Fact]
    public void CheckMembers_ListHoldingAValueThatDoesNotConvert_RefusedByItsFormName()
    {
        var errors = new List<ModelError>();

        RequestRefusal.CheckMembers(
            Form(new() { ["item-codes"] = new StringValues(["1", "x"]) }), Parameter(nameof(Handlers.Renamed), "form"), errors);

        Assert.Equal([new ModelError("item-codes", "The value 'x' is not valid.")], errors);
    }

    [Theory]
    [InlineData("x")]
    [InlineData("")]
    public void FillFromForm_ListWithAValueItCannotHold_FilledWithTheOthers(string value)
    {
        var model = new RenamedMembers { Ids = [7] };

        RequestRefusal.FillFromForm(
            Form(new() { ["item-ids"] = new StringValues(["1", value, "2"]) }), Parameter(nameof(Handlers.Renamed), "form"), model);

        Assert.Equal([1, 2], model.Ids!);
    }

    [Fact]
    public void FillFromForm_ListWithAnUndefinedEnumValue_FilledWithTheOthers()
    {
        var model = new RenamedMembers();

        RequestRefusal.FillFromForm(
            Form(new() { ["item-days"] = new StringValues(["1", "99"]) }), Parameter(nameof(Handlers.Renamed), "form"), model);

        Assert.Equal([DayOfWeek.Monday], model.Days!);
    }

    [Fact]
    public void FillFromForm_UndefinedEnumValue_LeftAsItWas()
    {
        var model = new RenamedMembers { Day = DayOfWeek.Friday };

        RequestRefusal.FillFromForm(
            Form(new() { ["item-day"] = "99" }), Parameter(nameof(Handlers.Renamed), "form"), model);

        Assert.Equal(DayOfWeek.Friday, model.Day);
    }

    [Fact]
    public void FillFromForm_ListNotSent_LeftAsItWas()
    {
        var model = new RenamedMembers { Ids = [7] };

        RequestRefusal.FillFromForm(Form([]), Parameter(nameof(Handlers.Renamed), "form"), model);

        Assert.Equal([7], model.Ids!);
    }

    [Fact]
    public void FillFromForm_NotAFormModel_Untouched()
    {
        var model = new Model { Count = 1 };

        RequestRefusal.FillFromForm(Form(new() { ["n"] = "7" }), Parameter(nameof(Handlers.Members), "query"), model);

        Assert.Equal(1, model.Count);
    }

    [Fact]
    public void FillFromForm_NoForm_Untouched()
    {
        var model = new Model { Count = 1 };

        RequestRefusal.FillFromForm(Http("?n=7"), Parameter(nameof(Handlers.Members), "form"), model);

        Assert.Equal(1, model.Count);
    }

    [Fact]
    public void FillFromForm_MembersWithoutAPublicSetter_LeftAsTheyWere()
    {
        var model = new Guarded();

        RequestRefusal.FillFromForm(
            Form(new() { ["Name"] = "sent", ["IsVerified"] = "true", ["Owner"] = "sent" }),
            Parameter(nameof(Handlers.Guards), "form"),
            model);

        Assert.Equal("sent", model.Name);
        Assert.False(model.IsVerified);
        Assert.Null(model.Owner);
    }

    [Fact]
    public void CheckMembers_MemberWithoutAPublicSetter_NotChecked()
    {
        var errors = new List<ModelError>();

        RequestRefusal.CheckMembers(Form(new() { ["IsVerified"] = "x" }), Parameter(nameof(Handlers.Guards), "form"), errors);

        Assert.Empty(errors);
    }

    private static (List<ModelError> Errors, Dictionary<string, ErrorSource> Sources) CheckSimple(
        string name, ValuePlace place, bool required, HttpContext http, string? modelName = null)
    {
        var info = Info(nameof(Handlers.Simple), name);
        var errors = new List<ModelError>();
        var sources = new Dictionary<string, ErrorSource>();

        RequestRefusal.CheckSimple(
            http, new RequestParameter(info.Position, info, ParameterKind.Simple, modelName ?? name, place, required), errors, sources);

        return (errors, sources);
    }

    private static ParameterInfo Info(string method, string name) =>
        typeof(Handlers).GetMethod(method)!.GetParameters().Single(parameter => parameter.Name == name);

    private static RequestParameter Parameter(string method, string name)
    {
        var info = Info(method, name);

        return new RequestParameter(info.Position, info, ParameterKind.Model, name, ValuePlace.RouteOrQuery, Required: true);
    }

    private static DefaultHttpContext Http(string query = "")
    {
        var http = new DefaultHttpContext
        {
            RequestServices = new ServiceCollection().AddOptions().BuildServiceProvider(),
        };
        http.Request.QueryString = new QueryString(query);
        http.Response.Body = new MemoryStream();

        return http;
    }

    private static DefaultHttpContext Form(Dictionary<string, StringValues> fields)
    {
        var http = Http();
        http.Request.ContentType = "application/x-www-form-urlencoded";
        http.Request.Form = new FormCollection(fields);

        return http;
    }

    private static List<(string? Status, string? Detail, string? Pointer, string? Parameter)> Errors(HttpContext http)
    {
        http.Response.Body.Position = 0;
        using var document = JsonDocument.Parse(http.Response.Body);

        return
        [
            .. document.RootElement.GetProperty("errors").EnumerateArray().Select(error => (
                error.TryGetProperty("status", out var status) ? status.GetString() : null,
                error.TryGetProperty("detail", out var detail) ? detail.GetString() : null,
                error.TryGetProperty("source", out var source) && source.ValueKind == JsonValueKind.Object && source.TryGetProperty("pointer", out var pointer) ? pointer.GetString() : null,
                error.TryGetProperty("source", out var named) && named.ValueKind == JsonValueKind.Object && named.TryGetProperty("parameter", out var parameter) ? parameter.GetString() : null)),
        ];
    }

    public sealed class Model
    {
        [FromForm(Name = "n")]
        [FromQuery(Name = "n")]
        public int Count { get; set; }

        public string? Label { get; set; }

        public bool? Flag { get; set; }

        public int Size { get; set; }

        [FromHeader(Name = "X-Level")]
        public int? Level { get; set; }

        public ConsoleColor? Color { get; set; }

        public Model? Child { get; set; }

        public int Computed => Count * 2;
    }

    public sealed record Upload(string Name, int Count, int Pages = 5, DayOfWeek? Day = DayOfWeek.Monday, DayOfWeek? Other = null);

    public sealed class TwoConstructors
    {
        public TwoConstructors() => SetBy = "parameterless";

        public TwoConstructors(string name) => SetBy = name;

        public string SetBy { get; }
    }

    public sealed class Listed
    {
        public int[]? Ids { get; set; }

        public ConsoleColor[]? Colors { get; set; }

        public int?[]? Limits { get; set; }

        public string[]? Names { get; set; }

        [FromHeader(Name = "X-Codes")]
        public int[]? Codes { get; set; }

        public int[]? Assigned { get; private set; }

        public Model[]? Children { get; set; }
    }

    public sealed class RenamedMembers
    {
        [FromForm(Name = "item-ids")]
        public int[]? Ids { get; set; }

        [FromForm(Name = "item-limits")]
        public int?[]? Limits { get; set; }

        [FromForm(Name = "item-names")]
        public string?[]? Names { get; set; }

        [FromForm(Name = "item-codes")]
        public List<int>? Codes { get; set; }

        [FromForm(Name = "item-notes")]
        public IReadOnlyList<string?>? Notes { get; set; }

        [FromForm(Name = "item-days")]
        public List<DayOfWeek>? Days { get; set; }

        [FromForm(Name = "item-day")]
        public DayOfWeek Day { get; set; }
    }

    public sealed class Guarded
    {
        public string? Name { get; set; }

        public bool IsVerified { get; private set; }

        public string? Owner { get; internal set; }
    }

    public sealed record Counted([FromHeader(Name = "X-Count")] int Count);

    public static class Handlers
    {
#pragma warning disable IDE0060
        public static void Simple(
            int count,
            int? limit,
            string? name,
            int[] ids,
            string title,
            ConsoleColor color,
            [MinLength(2)] string[] names,
            [FromHeader(Name = "X-Codes")][MinLength(3)] string[] codes)
        {
        }

        public static void Members([AsParameters] Model query, [FromForm] Model form)
        {
        }

        public static void Lists([AsParameters] Listed query, [FromForm] Listed form)
        {
        }

        public static void Renamed([FromForm] RenamedMembers form)
        {
        }

        public static void Guards([FromForm] Guarded form)
        {
        }

        public static void Positional([AsParameters] Counted query)
        {
        }
#pragma warning restore IDE0060
    }
}
