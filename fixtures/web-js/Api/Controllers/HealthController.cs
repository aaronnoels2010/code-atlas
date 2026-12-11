// The Web SDK also references the real ASP.NET types, which clash with the fixture stubs in Stubs.cs (CS0436). The stubs must win so the source also compiles alone.
#pragma warning disable CS0436
using Microsoft.AspNetCore.Mvc;

namespace Api.Controllers;

[Route("health")]
public class HealthController : ControllerBase
{
    [HttpGet]
    public string Check() => "ok";
}
