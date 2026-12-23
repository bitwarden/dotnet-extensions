using System.Reflection;
using Microsoft.AspNetCore.Http;

namespace Bitwarden.Server.Sdk.Resources.Querying;

/// <summary>
/// The <c>page[number]</c> query parameter.
/// </summary>
/// <remarks>
/// <para>
/// An operation that pages declares it by type:
/// </para>
/// <code>
/// public async Task&lt;PagedResourceListDocument&lt;User&gt;&gt; ListUsers(
///     PageNumber pageNumber = default,
///     PageSize pageSize = default,
///     CancellationToken cancellationToken = default)
/// {
///     var page = new Page { Number = pageNumber, Size = pageSize };
/// </code>
/// <para>
/// <c>default</c> is the first page. <see cref="Page"/> applies the rules on what a number may be.
/// </para>
/// </remarks>
public readonly record struct PageNumber
{
    /// <summary>
    /// The query parameter it is read from.
    /// </summary>
    public const string Parameter = "page[number]";

    /// <summary>
    /// The page a caller gets when they do not say.
    /// </summary>
    public const int Default = 1;

    private readonly int? _value;

    /// <summary>
    /// A page number, as the caller sent it.
    /// </summary>
    /// <param name="value">The number; checked when a <see cref="Page"/> is built from it.</param>
    public PageNumber(int value) => _value = value;

    /// <summary>
    /// The number, or <see cref="Default"/> when the caller sent none.
    /// </summary>
    public int Value => _value ?? Default;

    /// <summary>
    /// The number, for building a <see cref="Page"/>.
    /// </summary>
    public static implicit operator int(PageNumber number) => number.Value;

    /// <inheritdoc />
    public override string ToString() => Value.ToString();

    /// <summary>
    /// Binds a handler's parameter.
    /// </summary>
    /// <param name="context">The request.</param>
    /// <param name="parameter">The handler's parameter.</param>
    /// <returns>The parameter.</returns>
    /// <remarks>
    /// The farthest page is the one the <see cref="MaximumPageSizeAttribute"/> on the operation's
    /// <see cref="PageSize"/> allows, or <see cref="Page.MaximumSize"/>'s.
    /// </remarks>
    public static ValueTask<PageNumber> BindAsync(HttpContext context, ParameterInfo parameter) =>
        ValueTask.FromResult((PageNumber)PageBinding.Bind(typeof(PageNumber), context.Request.Query, parameter));
}
