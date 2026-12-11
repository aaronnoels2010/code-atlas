using Lib;
using Microsoft.AspNetCore.Mvc;

namespace CoreWeb.Controllers;

[ApiController]
[Route("api/calc")]
public class CalcController : ControllerBase
{
    private readonly ICalculator _calc = new Calculator();

    [HttpGet("add")]
    public int Add(int a, int b) => _calc.Add(a, b);
}
