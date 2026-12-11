using CodeAtlas.Core;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace CodeAtlas.Analyzers.CSharp;

/// <summary>
/// The one place that builds node IDs, shared by <see cref="CSharpAnalyzer"/> (from symbols) and
/// <see cref="WebFormsAnalyzer"/> (from syntax only). Both paths must give identical IDs.
/// </summary>
internal static class SymbolIds
{
    public const string Scheme = "cs";
    public const string EntryMethodName = "<Main>$";
    public const string EntryTypeName = "Program";

    // ADR-002: namespace and containing types are part of the name; no "global::" prefix. Nullable annotations are removed so
    // the ID does not depend on the nullable context.
    private static readonly SymbolDisplayFormat ParameterFormat = new(
        globalNamespaceStyle: SymbolDisplayGlobalNamespaceStyle.Omitted,
        typeQualificationStyle: SymbolDisplayTypeQualificationStyle.NameAndContainingTypesAndNamespaces,
        genericsOptions: SymbolDisplayFormat.MinimallyQualifiedFormat.GenericsOptions,
        miscellaneousOptions: SymbolDisplayFormat.MinimallyQualifiedFormat.MiscellaneousOptions
            & ~SymbolDisplayMiscellaneousOptions.IncludeNullableReferenceTypeModifier);

    public static string Project(string repoRelativePath) => SymbolId.Create("proj", "", repoRelativePath);
    public static string File(string repoRelativePath) => SymbolId.Create("file", "", repoRelativePath);
    public static string External(string displayName) => SymbolId.Create("ext", "", displayName);

    // ---- from symbols ----

    public static string Namespace(string project, INamespaceSymbol ns) => SymbolId.Create(Scheme, project, NamespaceParts(ns).ToArray());

    public static string Type(string project, INamedTypeSymbol type) => SymbolId.Create(Scheme, project, TypeParts(type).ToArray());

    public static string Member(string project, ISymbol member)
    {
        // A member of an extension block (C# 14) belongs to the static class that holds the block.
        var owner = member.ContainingType.IsExtension ? member.ContainingType.ContainingType : member.ContainingType;
        var parts = TypeParts(owner);
        parts.Add(MemberName(member));
        return SymbolId.Create(Scheme, project, parts.ToArray());
    }

    public static string EntryType(string project) => SymbolId.Create(Scheme, project, EntryTypeName);

    public static string EntryMethod(string project) => SymbolId.Create(Scheme, project, EntryTypeName, EntryMethodName + "(string[])");

    private static List<string> NamespaceParts(INamespaceSymbol ns)
    {
        var parts = new List<string>();
        for (var n = ns; n is { IsGlobalNamespace: false }; n = n.ContainingNamespace) parts.Insert(0, n.Name);
        return parts;
    }

    private static List<string> TypeParts(INamedTypeSymbol type)
    {
        var chain = new List<INamedTypeSymbol>();
        for (var t = type; t is not null; t = t.ContainingType) chain.Insert(0, t);
        var parts = NamespaceParts(chain[0].ContainingNamespace);
        parts.AddRange(chain.Select(t => TypeName(t.Name, t.Arity)));
        return parts;
    }

    private static string TypeName(string name, int arity) => arity == 0 ? name : $"{name}`{arity}";

    private static string MemberName(ISymbol member) => member switch
    {
        IMethodSymbol m => MethodName(m),
        IPropertySymbol { IsIndexer: true } p => p.Name + ParameterList(p.Parameters.Select(ParameterText)),
        _ => member.Name,
    };

    /// <summary>Method name with generic arity and parameter list: <c>M`1(int)</c>, <c>R(ref int)</c>.</summary>
    internal static string MethodName(IMethodSymbol m) => Arity(m.Name, m.Arity) + ParameterList(m.Parameters.Select(ParameterText));

    private static string Arity(string name, int arity) => arity == 0 ? name : $"{name}`{arity}";

    private static string ParameterText(IParameterSymbol p) => RefPrefix(p.RefKind) + p.Type.ToDisplayString(ParameterFormat);

    private static string RefPrefix(RefKind kind) => kind switch
    {
        RefKind.Ref => "ref ",
        RefKind.Out => "out ",
        RefKind.In => "in ",
        RefKind.RefReadOnlyParameter => "ref readonly ",
        _ => "",
    };

    /// <summary>ID of a local function: the ID of its container, then <c>/name(params)</c>. Null if the container is not a declared member.</summary>
    public static string? LocalFunction(string project, IMethodSymbol local)
    {
        var parent = LocalParentId(project, local.ContainingSymbol);
        return parent is null ? null : parent + "/" + MethodName(local);
    }

    /// <summary>ID of the member or local function that contains a local function.</summary>
    public static string? LocalParentId(string project, ISymbol container)
    {
        while (container is IMethodSymbol { MethodKind: MethodKind.AnonymousFunction } anonymous) container = anonymous.ContainingSymbol;
        switch (container)
        {
            case IMethodSymbol { MethodKind: MethodKind.LocalFunction } outer:
                return LocalFunction(project, outer);
            case IMethodSymbol { Name: EntryMethodName }:
                return EntryMethod(project);
            case IMethodSymbol { AssociatedSymbol: { } associated }:
                return Member(project, associated);
            case IMethodSymbol or IPropertySymbol or IFieldSymbol:
                return Member(project, container);
            case INamedTypeSymbol type:
                return Type(project, type);
            default:
                return null;
        }
    }

    private static string ParameterList(IEnumerable<string> types) => "(" + string.Join(',', types) + ")";

    // ---- from syntax (no semantic model) ----

    public static string Type(string project, BaseTypeDeclarationSyntax declaration) =>
        SymbolId.Create(Scheme, project, SyntaxTypeParts(declaration).ToArray());

    /// <summary>
    /// Method ID from syntax. With a semantic model, a parameter type that binds is qualified exactly as the symbol path does;
    /// a type that does not bind (or any call without a model) keeps the written text.
    /// </summary>
    public static string Method(string project, MethodDeclarationSyntax method, SemanticModel? model = null)
    {
        var parts = method.Parent is BaseTypeDeclarationSyntax owner ? SyntaxTypeParts(owner) : [];
        parts.Add(Arity(method.Identifier.Text, method.TypeParameterList?.Parameters.Count ?? 0)
            + ParameterList(method.ParameterList.Parameters.Select(p => SyntaxParameterText(p, model))));
        return SymbolId.Create(Scheme, project, parts.ToArray());
    }

    private static string SyntaxParameterText(ParameterSyntax p, SemanticModel? model)
    {
        var prefix = p.Modifiers.Any(SyntaxKind.OutKeyword) ? "out "
            : p.Modifiers.Any(SyntaxKind.InKeyword) ? "in "
            : p.Modifiers.Any(SyntaxKind.RefKeyword) ? (p.Modifiers.Any(SyntaxKind.ReadOnlyKeyword) ? "ref readonly " : "ref ")
            : "";
        if (p.Type is null) return prefix + "?";
        if (model?.GetTypeInfo(p.Type is RefTypeSyntax r ? r.Type : p.Type).Type is { } bound && !ContainsError(bound))
            return prefix + bound.ToDisplayString(ParameterFormat);
        return prefix + TypeText(p.Type);
    }

    /// <summary>True when a type, or a type inside it, does not bind.</summary>
    internal static bool ContainsError(ITypeSymbol type) => type switch
    {
        IErrorTypeSymbol => true,
        IArrayTypeSymbol a => ContainsError(a.ElementType),
        IPointerTypeSymbol p => ContainsError(p.PointedAtType),
        INamedTypeSymbol n => n.TypeArguments.Any(ContainsError),
        _ => false,
    };

    private static List<string> SyntaxTypeParts(BaseTypeDeclarationSyntax declaration)
    {
        var parts = new List<string>();
        for (SyntaxNode? n = declaration; n is not null; n = n.Parent)
        {
            switch (n)
            {
                case BaseTypeDeclarationSyntax t:
                    parts.Insert(0, TypeName(t.Identifier.Text, (t as TypeDeclarationSyntax)?.TypeParameterList?.Parameters.Count ?? 0));
                    break;
                case BaseNamespaceDeclarationSyntax ns:
                    parts.InsertRange(0, ns.Name.ToString().Split('.', StringSplitOptions.RemoveEmptyEntries).Select(s => s.Trim()));
                    break;
            }
        }
        return parts;
    }

    private static readonly Dictionary<string, string> Keywords = new(StringComparer.Ordinal)
    {
        ["Boolean"] = "bool", ["Byte"] = "byte", ["SByte"] = "sbyte", ["Char"] = "char", ["Decimal"] = "decimal",
        ["Double"] = "double", ["Single"] = "float", ["Int32"] = "int", ["UInt32"] = "uint", ["Int64"] = "long",
        ["UInt64"] = "ulong", ["Int16"] = "short", ["UInt16"] = "ushort", ["Object"] = "object", ["String"] = "string",
    };

    /// <summary>
    /// Approximates the minimal display name of a written type: right-most name, C# keywords for CLR primitives.
    /// Limit: a nullable annotation on a type other than string/object is kept, because the syntax alone cannot tell
    /// a nullable reference type from a nullable value type.
    /// </summary>
    internal static string TypeText(TypeSyntax type) => type switch
    {
        PredefinedTypeSyntax p => p.Keyword.Text,
        QualifiedNameSyntax q => TypeText(q.Right),
        AliasQualifiedNameSyntax a => TypeText(a.Name),
        IdentifierNameSyntax i => Keywords.GetValueOrDefault(i.Identifier.Text, i.Identifier.Text),
        GenericNameSyntax g => g.Identifier.Text + "<" + string.Join(", ", g.TypeArgumentList.Arguments.Select(TypeText)) + ">",
        ArrayTypeSyntax a => TypeText(a.ElementType) + string.Concat(a.RankSpecifiers.Select(r => "[" + new string(',', r.Rank - 1) + "]")),
        NullableTypeSyntax n => IsReferenceKeyword(TypeText(n.ElementType)) ? TypeText(n.ElementType) : TypeText(n.ElementType) + "?",
        RefTypeSyntax r => TypeText(r.Type),
        PointerTypeSyntax p => TypeText(p.ElementType) + "*",
        _ => type.ToString().Replace(" ", ""),
    };

    private static bool IsReferenceKeyword(string text) => text is "string" or "object";
}
