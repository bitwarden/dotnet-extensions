using System.Collections;
using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using System.Reflection.Emit;
using System.Text.Json;
using System.Text.Json.Nodes;
using Bitwarden.Server.Sdk.Resources.Endpoints;
using Bitwarden.Server.Sdk.Resources.Querying;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using ModelStateDictionary = Microsoft.AspNetCore.Mvc.ModelBinding.ModelStateDictionary;

namespace Bitwarden.Server.Sdk.Resources.Tests.Endpoints;

public sealed class ModelValidationTests
{
    private static readonly IServiceProvider Services = new ServiceCollection().BuildServiceProvider();

    [Fact]
    public void Validate_DictionaryOfValidValues_Passes()
    {
        var errors = Validate(new Order { Lines = { ["Home"] = new Line { Number = "1" } } });

        Assert.Empty(errors);
    }

    [Fact]
    public void Validate_DictionaryValueMissingARequiredMember_RefusedUnderItsKey()
    {
        var errors = Validate(new Order
        {
            Lines = { ["Work"] = new Line { Number = "1" }, ["Home"] = new Line() },
        });

        var error = Assert.Single(errors);
        Assert.Equal("Lines[Home].Number", error.Key);
        Assert.Equal("The Number field is required.", error.Message);
    }

    [Fact]
    public void Validate_DictionaryOfPlainValues_Passes()
    {
        var errors = Validate(new Order { Tags = { ["color"] = "red" } });

        Assert.Empty(errors);
    }

    public static TheoryData<object> ValuesNotLookedInside() =>
    [
        new TheoryDataRow<object>(new Opaque { Address = new Uri("relative", UriKind.Relative) }) { TestDisplayName = "A relative Uri" },
        new TheoryDataRow<object>(new Opaque { Kind = typeof(Line) }) { TestDisplayName = "A Type" },
        new TheoryDataRow<object>(new Opaque { Content = Stream.Null }) { TestDisplayName = "A Stream" },
        new TheoryDataRow<object>(new Opaque { Callback = () => { } }) { TestDisplayName = "A Delegate" },
        new TheoryDataRow<object>(new Opaque { Json = NestedJson(40) }) { TestDisplayName = "A JsonNode deeper than a model may be" },
    ];

    [Theory]
    [MemberData(nameof(ValuesNotLookedInside))]
    public void Validate_MemberOfATypeWithNothingToValidate_NotLookedInside(object model)
    {
        Assert.Empty(Validate(model));
    }

    [Fact]
    public void Validate_ReadOnlyDictionaryValueMissingARequiredMember_RefusedUnderItsKey()
    {
        var error = Assert.Single(Validate(new ReadOnlyLines(new() { ["Home"] = new Line() })));

        Assert.Equal("[Home].Number", error.Key);
        Assert.Equal("The Number field is required.", error.Message);
    }

    [Fact]
    public void Validate_ResourceStringAtTheDefaultBound_Passes()
    {
        Assert.Empty(Validate(new Widget { Name = new string('a', 255) }));
    }

    [Fact]
    public void Validate_ResourceStringPastTheDefaultBound_Refused()
    {
        var error = Assert.Single(Validate(new Widget { Name = new string('a', 256) }));

        Assert.Equal("Name", error.Key);
        Assert.Equal("The field Name must be a string with a maximum length of 255.", error.Message);
    }

    [Fact]
    public void Validate_EncryptedPastItsDeclaredBound_Refused()
    {
        var error = Assert.Single(Validate(new Vault { Short = new string('a', 51) }));

        Assert.Equal("Short", error.Key);
        Assert.Equal("The field Short must be an encrypted string of at most 50 characters.", error.Message);
    }

    [Fact]
    public void Validate_EncryptedNotShapedLikeAnEncryptedString_RefusedThroughTheRegisteredFormat()
    {
        var services = new ServiceCollection().AddEncryptedStringFormat().BuildServiceProvider();
        var errors = new List<ModelError>();

        ModelValidation.Validate(new Shaped { Key = "not encrypted" }, string.Empty, services, errors);

        var error = Assert.Single(errors);
        Assert.Equal("Key", error.Key);
        Assert.Equal("Key is not a valid encrypted string.", error.Message);
    }

    [Fact]
    public void Validate_EncryptedShapedLikeAnEncryptedString_Passes()
    {
        var services = new ServiceCollection().AddEncryptedStringFormat().BuildServiceProvider();
        var errors = new List<ModelError>();

        ModelValidation.Validate(
            new Shaped { Key = "2.AAAAAAAAAAAAAAAAAAAAAA==|AAAA|AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA=" },
            string.Empty,
            services,
            errors);

        Assert.Empty(errors);
    }

    [Fact]
    public void Validate_EncryptedShapeWithNoFormatRegistered_Throws()
    {
        var errors = new List<ModelError>();

        Assert.Throws<InvalidOperationException>(
            () => ModelValidation.Validate(new Shaped { Key = "not encrypted" }, string.Empty, Services, errors));
    }

    [Fact]
    public void Validate_EncryptedLongerThanTheDefaultUnderItsDeclaredBound_Passes()
    {
        Assert.Empty(Validate(new Vault { Long = new string('a', 300) }));
    }

    [Fact]
    public void Validate_MoreFailingMembersThanTheCap_200Recorded()
    {
        var model = Activator.CreateInstance(ManyRequiredMembers(250))!;

        var errors = Validate(model);

        Assert.Equal(200, errors.Count);
        Assert.Equal("Member0", errors[0].Key);
        Assert.Equal("Member199", errors[^1].Key);
    }

    [Fact]
    public void Validate_ListOfMoreFailingItemsThanTheCap_200Recorded()
    {
        var errors = Validate(new Batch { Items = [.. Enumerable.Range(0, 300).Select(_ => new Refusing())] });

        Assert.Equal(200, errors.Count);
        Assert.Equal("Items[0]", errors[0].Key);
        Assert.Equal("Items[199]", errors[^1].Key);
    }

    [Fact]
    public void Validate_FailureAtTheDepthLimit_Refused()
    {
        var error = Assert.Single(Validate(Chain(30)));

        Assert.Equal(string.Join('.', Enumerable.Repeat("Next", 30)) + ".Number", error.Key);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("1")]
    public void Validate_MemberPastTheDepthLimit_ThrowsWhetherOrNotItIsValid(string? number)
    {
        var chain = Chain(31);
        Last(chain).Number = number;

        var actual = Assert.Throws<InvalidOperationException>(() => Validate(chain));

        Assert.Equal(
            $"Validation exceeded the maximum depth of 32 at '{string.Join('.', Enumerable.Repeat("Next", 31))}.Number'. "
            + "The model is nested too deeply.",
            actual.Message);
    }

    [Fact]
    public void Validate_ListOfObjectsPastTheDepthLimit_Throws()
    {
        var chain = Chain(30);
        var last = Last(chain);
        last.Number = "1";
        last.Links = [new Link { Number = "1" }];

        var actual = Assert.Throws<InvalidOperationException>(() => Validate(chain));

        Assert.Equal(
            $"Validation exceeded the maximum depth of 32 at '{string.Join('.', Enumerable.Repeat("Next", 30))}.Links[0]'. "
            + "The model is nested too deeply.",
            actual.Message);
    }

    [Fact]
    public void Validate_ListsOfListsPastTheDepthLimit_Throws()
    {
        var actual = Assert.Throws<InvalidOperationException>(() => Validate(new Nest { Lists = Nested<Lists>(40) }));

        Assert.Equal(
            $"Validation exceeded the maximum depth of 32 at 'Lists{string.Concat(Enumerable.Repeat("[0]", 31))}'. "
            + "The model is nested too deeply.",
            actual.Message);
    }

    [Fact]
    public void Validate_DictionariesAndListsPastTheDepthLimit_Throws()
    {
        var actual = Assert.Throws<InvalidOperationException>(() => Validate(new Nest { Maps = NestedMaps(40) }));

        var key = "Maps" + string.Concat(Enumerable.Repeat("[k][0]", 15)) + "[k]";
        Assert.Equal($"Validation exceeded the maximum depth of 32 at '{key}'. The model is nested too deeply.", actual.Message);
    }

    [Fact]
    public void Validate_ListOfTextAtTheDepthLimit_Passes()
    {
        var chain = Chain(30);
        var last = Last(chain);
        last.Number = "1";
        last.Tags = ["a"];

        Assert.Empty(Validate(chain));
    }

    [Fact]
    public void Validate_RootFailingItsClassAttribute_RefusedUnderItsKey()
    {
        var error = Assert.Single(Validate(new Checked { Number = "1" }));

        Assert.Equal(string.Empty, error.Key);
        Assert.Equal("Checked not checked, in Checked.", error.Message);
    }

    [Fact]
    public void Validate_RootPassingItsClassAttribute_Passes()
    {
        Assert.Empty(Validate(new Checked { Number = "1", Ok = true }));
    }

    [Fact]
    public void Validate_RootWithAFailingMember_ClassAttributeNotRun()
    {
        var error = Assert.Single(Validate(new Checked()));

        Assert.Equal("Number", error.Key);
    }

    [Fact]
    public void Validate_ListItemFailingItsClassAttribute_RefusedUnderItsIndex()
    {
        var error = Assert.Single(Validate(new CheckedList { Items = [new Checked { Number = "1", Ok = true }, new Checked { Number = "1" }] }));

        Assert.Equal("Items[1]", error.Key);
        Assert.Equal("Checked not checked, in List`1.", error.Message);
    }

    [Fact]
    public void Validate_DictionaryValueFailingItsClassAttribute_RefusedUnderItsKey()
    {
        var error = Assert.Single(Validate(new CheckedMap { Entries = { ["home"] = new Checked { Number = "1" } } }));

        Assert.Equal("Entries[home]", error.Key);
        Assert.Equal("Checked not checked, in Dictionary`2.", error.Message);
    }

    [Fact]
    public void Validate_MemberFailingItsTypesClassAttribute_RefusedOnce()
    {
        var error = Assert.Single(Validate(new CheckedHolder { Item = new Checked { Number = "1" } }));

        Assert.Equal("Item", error.Key);
        Assert.Equal("Item not checked, in CheckedHolder.", error.Message);
    }

    [Fact]
    public void Validate_BodyParameterWithARule_RunBeforeTheTypesOwn()
    {
        var errors = new List<ModelError>();

        ModelValidation.Validate(new Checked { Number = "1" }, string.Empty, Services, errors, Parameter("body"));

        Assert.Equal(
            [new ModelError(string.Empty, "body refused, given Checked."), new ModelError(string.Empty, "body not checked, in Checked.")],
            errors);
    }

    [Fact]
    public void Validate_BodyParameterValidatingItself_CalledByTheParametersName()
    {
        var errors = new List<ModelError>();

        ModelValidation.Validate(new Introspective(), string.Empty, Services, errors, Parameter("self"));

        Assert.Equal([new ModelError(string.Empty, "self/self")], errors);
    }

    [Fact]
    public void ValidateParameter_Null_ValidatedAsNull()
    {
        var errors = new List<ModelError>();

        ModelValidation.ValidateParameter(Parameter("body"), null, string.Empty, Services, errors);

        Assert.Equal([new ModelError(string.Empty, "body refused, given Object.")], errors);
    }

    [Theory]
    [InlineData("code", "q")]
    [InlineData("Other", "q.Other")]
    public void ValidateParameter_FailureNamingAMember_KeyedByItUnlessItIsTheParameter(string member, string key)
    {
        var errors = new List<ModelError>();

        ModelValidation.ValidateParameter(Parameter("code"), member, "q", Services, errors);

        Assert.Equal([new ModelError(key, "Names a member.")], errors);
    }

    [Fact]
    public void Validate_MemberDeclaredNotNullAbsent_Required()
    {
        Assert.Equal(
            [new ModelError("Title", "The Title field is required.")],
            Validate(new Titled { Title = null! }));
    }

    [Fact]
    public void Validate_MemberDeclaredNotNullEmpty_Passes()
    {
        Assert.Empty(Validate(new Titled { Title = string.Empty }));
    }

    [Fact]
    public void Validate_RequiredDeclaredAfterAnotherRule_ReportedFirst()
    {
        var errors = Validate(new RequiredLast { Code = string.Empty });

        Assert.Equal(
            [
                new ModelError("Code", "The Code field is required."),
                new ModelError("Code", "The field Code must be a string or array type with a minimum length of '3'."),
            ],
            errors);
    }

    [Fact]
    public void Validate_MemberWithADisplayName_CalledByIt()
    {
        var errors = Validate(new Named());

        Assert.Equal(
            [new ModelError("First", "The First name field is required."), new ModelError("Last", "The Last name field is required.")],
            errors);
    }

    [Fact]
    public void Validate_PositionalRecord_HeldToItsParametersAttributes()
    {
        var errors = Validate(new Positional("abc", new string('a', 300)));

        Assert.Equal(
            [
                new ModelError("Code", "The field Short code must be a string with a maximum length of 2."),
                new ModelError("Secret", "The field Secret must be an encrypted string of at most 256 characters."),
            ],
            errors);
    }

    [Fact]
    public void Validate_DeeplyNestedFilter_NotValidatedAgain()
    {
        var filter = string.Concat(Enumerable.Repeat("{\"!\":", 20)) + "{\"==\":[{\"var\":\"name\"},\"a\"]}" + new string('}', 20);

        Assert.Empty(Validate(new Search<Widget> { Filter = JsonSerializer.Deserialize<Query>(filter)! }));
    }

    [Fact]
    public void Validate_DerivedPositionalRecord_HeldToItsOwnParametersAttributes()
    {
        Assert.Equal(
            [new ModelError("Code", "The field Code must be a string with a maximum length of 1.")],
            Validate(new Narrower("ab")));
    }

    [Fact]
    public void Validate_RecordWhoseParentSetsTheMember_HeldToTheParentsParameterAttributes()
    {
        Assert.Equal(
            [new ModelError("Code", "The field Code must be a string with a maximum length of 2.")],
            Validate(new Fixed()));
    }

    [Fact]
    public void Validate_OverridingProperty_HeldToTheBasePropertysAttributes()
    {
        Assert.Equal(
            [new ModelError("Code", "The field Code must be a string with a maximum length of 2.")],
            Validate(new Derived { Code = "abc" }));
    }

    [Fact]
    public void Validate_ModelThatHoldsItself_ValidatedOnce()
    {
        var link = new Link();
        link.Next = link;

        Assert.Equal([new ModelError("Number", "The Number field is required.")], Validate(link));
    }

    [Fact]
    public void ValidateBound_MembersWithBindingNames_KeyedByTheNameSent()
    {
        var errors = new List<ModelError>();

        ModelValidation.ValidateBound(new Bound(), Services, errors);

        Assert.Equal(["f", "q", "Plain"], errors.Select(error => error.Key));
    }

    [Fact]
    public void InModelStateOrder_Keys_EachLevelBeforeTheNextShorterNamesFirst()
    {
        var actual = ModelValidation.InModelStateOrder(
            [
                new("B.Deep.Er", "1"), new("Along", "2"), new("b.x", "3"), new("A.Y", "4"), new("a", "5"), new("B", "6"),
                new("A", "7"), new("", "8"),
            ]);

        Assert.Equal(["8", "5", "7", "6", "2", "4", "3", "1"], actual.Select(error => error.Message));
    }

    [Theory]
    [InlineData("Items[0]", "Description")]
    [InlineData("Owner.Address.City", "Shipping.City")]
    [InlineData("Items[0].Name", "Shipping.City")]
    [InlineData("[0]", "limit")]
    [InlineData("Map[a.b]", "Map[0].A")]
    [InlineData("a.[0]", "a..b")]
    public void InModelStateOrder_Keys_AsMvcsModelStateListsThem(string first, string second)
    {
        var modelState = new ModelStateDictionary();
        modelState.AddModelError(first, "Bad.");
        modelState.AddModelError(second, "Bad.");

        var actual = ModelValidation.InModelStateOrder([new(first, "Bad."), new(second, "Bad.")]);

        Assert.Equal(
            modelState.Where(entry => entry.Value is { Errors.Count: > 0 }).Select(entry => entry.Key),
            actual.Select(error => error.Key));
    }

    private static T Nested<T>(int depth)
        where T : List<T>, new()
    {
        var outer = new T();

        for (var level = 0; level < depth; level++)
        {
            outer = new T { outer };
        }

        return outer;
    }

    private static Maps NestedMaps(int depth)
    {
        var outer = new Maps();

        for (var level = 0; level < depth; level++)
        {
            outer = new Maps { ["k"] = [outer] };
        }

        return outer;
    }

    private static JsonObject NestedJson(int depth)
    {
        var outer = new JsonObject();

        for (var level = 0; level < depth; level++)
        {
            outer = new JsonObject { ["k"] = outer };
        }

        return outer;
    }

    private static Link Last(Link chain)
    {
        while (chain.Next is not null)
        {
            chain = chain.Next;
        }

        return chain;
    }

    private static RequestParameter Parameter(string name)
    {
        var info = typeof(ModelValidationTests).GetMethod(nameof(Takes), BindingFlags.NonPublic | BindingFlags.Static)!
            .GetParameters().Single(parameter => parameter.Name == name);

        return new RequestParameter(info.Position, info, ParameterKind.Body, name, ValuePlace.Query, Required: false);
    }

    private static void Takes([Refused] Checked body, [NamesMember] string code, Introspective self)
    {
    }

    private static List<ModelError> Validate(object model)
    {
        var errors = new List<ModelError>();
        ModelValidation.Validate(model, string.Empty, Services, errors);

        return errors;
    }

    private static Link Chain(int depth)
    {
        var link = new Link();

        for (var level = 0; level < depth; level++)
        {
            link = new Link { Number = "1", Next = link };
        }

        return link;
    }

    private static Type ManyRequiredMembers(int count)
    {
        var module = AssemblyBuilder.DefineDynamicAssembly(new AssemblyName("ModelValidationTests.Dynamic"), AssemblyBuilderAccess.Run)
            .DefineDynamicModule("ModelValidationTests.Dynamic");
        var type = module.DefineType("ManyRequiredMembers", TypeAttributes.Public | TypeAttributes.Class | TypeAttributes.Sealed);
        var required = new CustomAttributeBuilder(typeof(RequiredAttribute).GetConstructor(Type.EmptyTypes)!, []);

        for (var memberIndex = 0; memberIndex < count; memberIndex++)
        {
            var field = type.DefineField($"_member{memberIndex}", typeof(string), FieldAttributes.Private);
            var property = type.DefineProperty($"Member{memberIndex}", PropertyAttributes.None, typeof(string), null);
            var getter = type.DefineMethod(
                $"get_Member{memberIndex}",
                MethodAttributes.Public | MethodAttributes.SpecialName | MethodAttributes.HideBySig,
                typeof(string),
                Type.EmptyTypes);
            var il = getter.GetILGenerator();
            il.Emit(OpCodes.Ldarg_0);
            il.Emit(OpCodes.Ldfld, field);
            il.Emit(OpCodes.Ret);
            property.SetGetMethod(getter);
            property.SetCustomAttribute(required);
        }

        return type.CreateType();
    }

    private sealed class Order
    {
        public Dictionary<string, Line> Lines { get; } = [];

        public Dictionary<string, string> Tags { get; } = [];
    }

    private sealed class Opaque
    {
        public Uri? Address { get; init; }

        public Type? Kind { get; init; }

        public Stream? Content { get; init; }

        public Action? Callback { get; init; }

        public JsonNode? Json { get; init; }
    }

    private sealed class ReadOnlyLines(Dictionary<string, Line> lines) : IReadOnlyDictionary<string, Line>
    {
        public int Count => lines.Count;

        public IEnumerable<string> Keys => lines.Keys;

        public IEnumerable<Line> Values => lines.Values;

        public Line this[string key] => lines[key];

        public bool ContainsKey(string key) => lines.ContainsKey(key);

        public bool TryGetValue(string key, [MaybeNullWhen(false)] out Line value) => lines.TryGetValue(key, out value);

        public IEnumerator<KeyValuePair<string, Line>> GetEnumerator() => lines.GetEnumerator();

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }

    private sealed class Titled
    {
        public required string Title { get; init; }
    }

    private sealed class Named
    {
        [Required]
        [Display(Name = "First name")]
        public string? First { get; init; }

        [Required]
        [DisplayName("Last name")]
        public string? Last { get; init; }
    }

    private class Base
    {
        [StringLength(2)]
        public virtual string? Code { get; init; }
    }

    private sealed class Derived : Base
    {
        public override string? Code { get; init; }
    }

    private record Coded([StringLength(2)] string Code);

    private sealed record Narrower([StringLength(1)] string Code) : Coded(Code);

    private sealed record Fixed() : Coded("abc");

    private sealed record Positional(
        [StringLength(2)][Display(Name = "Short code")] string Code,
        [Encrypted(256)] string Secret) : Resource;

    private sealed class Bound
    {
        [Required]
        [FromForm(Name = "f")]
        public string? Form { get; init; }

        [Required]
        [FromQuery(Name = "q")]
        public string? Query { get; init; }

        [Required]
        public string? Plain { get; init; }
    }

    private sealed class Line
    {
        [Required]
        public string? Number { get; set; }
    }

    private sealed record Widget : Resource
    {
        public string? Name { get; init; }
    }

    private sealed record Vault : Resource
    {
        [Encrypted(50)]
        public string? Short { get; init; }

        [Encrypted(1000)]
        public string? Long { get; init; }
    }

    private sealed record Shaped : Resource
    {
        [Encrypted(1000, WellFormed = true)]
        public string? Key { get; init; }
    }

    private sealed class Batch
    {
        public List<Refusing> Items { get; init; } = [];
    }

    private sealed class Refusing : IValidatableObject
    {
        public IEnumerable<ValidationResult> Validate(ValidationContext validationContext) =>
            [new ValidationResult("Refused.")];
    }

    private sealed class Link
    {
        [Required]
        public string? Number { get; set; }

        public Link? Next { get; set; }

        public List<string>? Tags { get; set; }

        public List<Link>? Links { get; set; }
    }

    private sealed class Nest
    {
        public Lists? Lists { get; set; }

        public Maps? Maps { get; set; }
    }

    private sealed class Lists : List<Lists>;

    private sealed class Maps : Dictionary<string, List<Maps>>;

    [MustBeChecked]
    private sealed class Checked
    {
        [Required]
        public string? Number { get; set; }

        public bool Ok { get; set; }
    }

    [AttributeUsage(AttributeTargets.Class)]
    private sealed class MustBeCheckedAttribute : ValidationAttribute
    {
        protected override ValidationResult? IsValid(object? value, ValidationContext validationContext) =>
            value is Checked { Ok: true }
                ? ValidationResult.Success
                : new ValidationResult(
                    $"{validationContext.DisplayName} not checked, in {validationContext.ObjectInstance.GetType().Name}.");
    }

    private sealed class Introspective : IValidatableObject
    {
        public IEnumerable<ValidationResult> Validate(ValidationContext validationContext) =>
            [new($"{validationContext.DisplayName}/{validationContext.MemberName}")];
    }

    [AttributeUsage(AttributeTargets.Parameter)]
    private sealed class RefusedAttribute : ValidationAttribute
    {
        protected override ValidationResult? IsValid(object? value, ValidationContext validationContext) =>
            new($"{validationContext.DisplayName} refused, given {validationContext.ObjectInstance.GetType().Name}.");
    }

    [AttributeUsage(AttributeTargets.Parameter)]
    private sealed class NamesMemberAttribute : ValidationAttribute
    {
        protected override ValidationResult? IsValid(object? value, ValidationContext validationContext) =>
            new("Names a member.", [(string)value!]);
    }

    private sealed class CheckedList
    {
        public List<Checked> Items { get; init; } = [];
    }

    private sealed class CheckedMap
    {
        public Dictionary<string, Checked> Entries { get; } = [];
    }

    private sealed class RequiredLast
    {
        [MinLength(3)]
        [Required]
        public string? Code { get; set; }
    }

    private sealed class CheckedHolder
    {
        public Checked? Item { get; set; }
    }
}
