// Stubs for the fixture only. They let this project compile as plain source without ASP.NET packages.
// The analyzer matches attributes by class name only, so these stand in for the real ASP.NET types.
namespace Microsoft.AspNetCore.Mvc;

[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method)]
public sealed class RouteAttribute(string template) : Attribute
{
    public string Template { get; } = template;
}

[AttributeUsage(AttributeTargets.Method)]
public sealed class HttpGetAttribute(string template = "") : Attribute
{
    public string Template { get; } = template;
}

[AttributeUsage(AttributeTargets.Method)]
public sealed class HttpPostAttribute(string template = "") : Attribute
{
    public string Template { get; } = template;
}

[AttributeUsage(AttributeTargets.Method)]
public sealed class HttpDeleteAttribute(string template = "") : Attribute
{
    public string Template { get; } = template;
}

[AttributeUsage(AttributeTargets.Method)]
public sealed class HttpPutAttribute(string template = "") : Attribute
{
    public string Template { get; } = template;
}

[AttributeUsage(AttributeTargets.Method)]
public sealed class HttpPatchAttribute(string template = "") : Attribute
{
    public string Template { get; } = template;
}

[AttributeUsage(AttributeTargets.Class)]
public sealed class ApiControllerAttribute : Attribute;

public abstract class ControllerBase;
