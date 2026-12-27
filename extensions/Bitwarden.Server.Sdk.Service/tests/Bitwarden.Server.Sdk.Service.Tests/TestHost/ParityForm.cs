using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Mvc;

namespace Bitwarden.Server.Sdk.Service.Tests.TestHost;

public sealed class ParityForm
{
    [FromForm(Name = "grant_type")]
    public string GrantType { get; set; } = null!;

    [FromForm(Name = "scope")]
    [StringLength(10)]
    public string? Scope { get; set; }
}
