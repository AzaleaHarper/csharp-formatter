using System.Collections.Immutable;
using Microsoft.AspNetCore.Razor.Language;

namespace Csf.Razor;

/// <summary>
/// The directives a <c>.cshtml</c> file may hold besides the four the parser knows by itself
/// (<c>@using</c>, <c>@addTagHelper</c>, <c>@removeTagHelper</c>, <c>@tagHelperPrefix</c>):
/// what ASP.NET Core registers for views and pages. The parser takes them from its caller, and
/// reads <c>@section</c> as an expression when it is not told of it.
/// </summary>
internal static class ViewDirectives
{
    public static ImmutableArray<DirectiveDescriptor> All { get; }
        =
        [
            Line(
                tokens => tokens.AddAttributeToken(),
                "attribute"),
            Line(
                tokens => tokens.AddTypeToken(),
                "implements"),
            Line(
                tokens => tokens.AddTypeToken(),
                "inherits"),
            Line(
                tokens => tokens
                    .AddTypeToken()
                    .AddMemberToken(),
                "inject"),
            Line(
                tokens => tokens.AddTypeToken(),
                "model"),
            Line(
                tokens => tokens.AddNamespaceToken(),
                "namespace"),
            Line(
                tokens => tokens.AddOptionalStringToken(),
                "page"),
            DirectiveDescriptor.CreateCodeBlockDirective("functions"),
            DirectiveDescriptor.CreateRazorBlockDirective(
                "section",
                tokens => tokens.AddMemberToken()),
        ];

    private static DirectiveDescriptor Line(
        Action<IDirectiveDescriptorBuilder> addTokens,
        string name)
        => DirectiveDescriptor.CreateSingleLineDirective(
            name,
            addTokens);
}
