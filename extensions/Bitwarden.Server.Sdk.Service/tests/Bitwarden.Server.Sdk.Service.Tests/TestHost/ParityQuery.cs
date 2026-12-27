using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Mvc;

namespace Bitwarden.Server.Sdk.Service.Tests.TestHost;

public sealed class ParityQuery
{
    [FromQuery(Name = "code")]
    [StringLength(5)]
    public string? Code { get; set; }

    [FromQuery(Name = "count")]
    [Range(1, 3)]
    public int? Count { get; set; }
}
