// The Web SDK also references the real ASP.NET types, which clash with the fixture stubs in Stubs.cs (CS0436). The stubs must win so the source also compiles alone.
#pragma warning disable CS0436
using Microsoft.AspNetCore.Mvc;

namespace Api.Controllers;

[ApiController]
[Route("api/[controller]")]
public class OrdersController : ControllerBase
{
    [HttpGet]
    public string[] List() => [];

    [HttpGet("{id:int}")]
    public string Get(int id) => id.ToString();

    [HttpPost]
    public int Create(string body) => body.Length;

    [HttpDelete("{id}")]
    public void Delete(string id) { }

    [HttpGet("new")]
    public string New() => "new";
}
