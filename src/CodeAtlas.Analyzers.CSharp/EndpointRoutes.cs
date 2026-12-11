using CodeAtlas.Core;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace CodeAtlas.Analyzers.CSharp;

/// <summary>One route an action exposes: HTTP method, composed template (tokens replaced, not normalized) and the attribute that gave it.</summary>
internal sealed record ActionRoute(string Method, string? Template, AttributeSyntax Attribute);

/// <summary>
/// Route composition for ASP.NET attribute routing (CONTRACT section 3). Attributes match by class name
/// (with or without the Attribute suffix), no ASP.NET types are bound; a non-literal template is resolved by a caller-supplied constant resolver. Work is linear in the attributes read; at most
/// <see cref="MaxAttributesPerList"/> route attributes of each kind are used.
/// </summary>
internal static class EndpointRoutes
{
    internal const int MaxAttributesPerList = 16;
    private const string ControllerSuffix = "Controller";

    private static readonly Dictionary<string, string> Verbs = new(StringComparer.Ordinal)
    {
        ["HttpGet"] = "GET", ["HttpPost"] = "POST", ["HttpPut"] = "PUT", ["HttpDelete"] = "DELETE", ["HttpPatch"] = "PATCH",
    };

    /// <summary>True when the class name ends in <c>Controller</c> or the class carries <c>[ApiController]</c> on any part, and no part carries <c>[NonController]</c>.</summary>
    public static bool IsController(string name, IEnumerable<AttributeSyntax> classAttributes)
    {
        var attributes = classAttributes.ToList();
        if (attributes.Any(a => AttributeName(a) == "NonController")) return false;
        return name.EndsWith(ControllerSuffix, StringComparison.Ordinal) || attributes.Any(a => AttributeName(a) == "ApiController");
    }

    /// <summary>Templates of the <c>[Route]</c> attributes on the class; <c>null</c> stands for "no class route". <see cref="Unresolved"/> is the first class route that is not a string constant.</summary>
    public sealed record ClassRoutes(IReadOnlyList<string?> Templates, AttributeSyntax? Unresolved);

    /// <summary>Class route templates. A non-literal template is read through <paramref name="resolve"/> (a string constant or null); without it only literals count.</summary>
    public static ClassRoutes ClassTemplates(IEnumerable<AttributeSyntax> classAttributes, Func<ExpressionSyntax, string?>? resolve = null)
    {
        var routes = new List<string?>();
        foreach (var attribute in classAttributes.Where(a => AttributeName(a) == "Route").Take(MaxAttributesPerList))
        {
            var t = Template(attribute, resolve);
            if (t.Unresolved) return new ClassRoutes([], attribute);
            routes.Add(t.Value);
        }
        return new ClassRoutes(routes.Count == 0 ? [null] : routes, null);
    }

    /// <summary>The routes of one action, for each class template, in attribute order. A route whose template is not a string constant has a null <see cref="ActionRoute.Template"/>.</summary>
    public static IEnumerable<ActionRoute> ActionRoutes(string controllerName, string actionName, IReadOnlyList<string?> classTemplates, IEnumerable<AttributeSyntax> actionAttributes, Func<ExpressionSyntax, string?>? resolve = null)
    {
        var attributes = actionAttributes.ToList();
        AttributeSyntax? routeAttribute = null;
        var routeTemplate = default(Tpl);
        foreach (var a in attributes.Where(a => AttributeName(a) == "Route"))
        {
            var t = Template(a, resolve);
            if (t.Value is null && !t.Unresolved) continue;
            routeAttribute = a;
            routeTemplate = t;
            break;
        }
        var seen = new HashSet<(string, string, int)>();
        foreach (var attribute in attributes.Where(a => Verbs.ContainsKey(AttributeName(a) ?? "")).Take(MaxAttributesPerList))
        {
            var verb = Verbs[AttributeName(attribute)!];
            var own = Template(attribute, resolve);
            var source = attribute;
            if (own.Value is null && !own.Unresolved) { own = routeTemplate; source = routeAttribute ?? attribute; }
            if (own.Unresolved)
            {
                yield return new ActionRoute(verb, null, source);
                continue;
            }
            foreach (var classTemplate in classTemplates)
            {
                var composed = Compose(classTemplate, own.Value).Replace("[controller]", ControllerToken(controllerName), StringComparison.OrdinalIgnoreCase)
                    .Replace("[action]", actionName, StringComparison.OrdinalIgnoreCase);
                if (seen.Add((verb, composed, attribute.SpanStart))) yield return new ActionRoute(verb, composed, attribute);
            }
        }
    }

    private static string Compose(string? classTemplate, string? actionTemplate)
    {
        if (actionTemplate is not null && (actionTemplate.StartsWith('/') || actionTemplate.StartsWith("~/", StringComparison.Ordinal))) return actionTemplate;
        if (string.IsNullOrEmpty(classTemplate)) return actionTemplate ?? "";
        if (string.IsNullOrEmpty(actionTemplate)) return classTemplate;
        return classTemplate.TrimEnd('/') + "/" + actionTemplate;
    }

    private static string ControllerToken(string name) =>
        name.Length > ControllerSuffix.Length && name.EndsWith(ControllerSuffix, StringComparison.Ordinal) ? name[..^ControllerSuffix.Length] : name;

    /// <summary>Attribute class name without a namespace qualifier and without the <c>Attribute</c> suffix.</summary>
    internal static string? AttributeName(AttributeSyntax attribute)
    {
        var name = attribute.Name;
        while (true)
        {
            switch (name)
            {
                case QualifiedNameSyntax q: name = q.Right; continue;
                case AliasQualifiedNameSyntax a: name = a.Name; continue;
            }
            break;
        }
        var text = name switch
        {
            SimpleNameSyntax s => s.Identifier.ValueText,
            _ => null,
        };
        if (text is null) return null;
        return text.Length > "Attribute".Length && text.EndsWith("Attribute", StringComparison.Ordinal) ? text[..^"Attribute".Length] : text;
    }

    /// <summary>A template argument: absent (no value, not unresolved), a string value, or present but not a string constant.</summary>
    private readonly record struct Tpl(string? Value, bool Unresolved);

    /// <summary>The template: first positional argument, or one named <c>template</c>. A string literal is used as is; anything else goes to <paramref name="resolve"/>. Other arguments are ignored.</summary>
    private static Tpl Template(AttributeSyntax attribute, Func<ExpressionSyntax, string?>? resolve)
    {
        foreach (var argument in attribute.ArgumentList?.Arguments ?? [])
        {
            if (argument.NameEquals is not null) continue;
            if (argument.NameColon is { } colon && colon.Name.Identifier.ValueText != "template") continue;
            if (argument.Expression is LiteralExpressionSyntax { RawKind: (int)SyntaxKind.StringLiteralExpression } literal)
                return new Tpl(literal.Token.ValueText, false);
            var value = resolve?.Invoke(argument.Expression);
            return value is null ? new Tpl(null, true) : new Tpl(value, false);
        }
        return default;
    }

    public static string FacetMethod(string verb) => HttpPaths.NormalizeMethod(verb);
}
