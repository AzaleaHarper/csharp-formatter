namespace Csf.ProjectFiles;

/// <summary>
/// What an element of a project file is, as far as its layout goes. In every kind but
/// <see cref="Value"/> the white space between the tags means nothing to MSBuild.
/// </summary>
internal enum ElementKind
{
    /// <summary>
    /// What stands between the tags is a value or is not csf's to judge: a property, an item's
    /// metadata, an inline task's code, <c>ProjectExtensions</c>, an element csf does not know.
    /// </summary>
    Value,
    Choose,
    Import,
    ImportGroup,
    Item,
    ItemGroup,
    ParameterGroup,
    Project,
    PropertyGroup,
    /// <summary>Any element of a <c>.slnx</c>, whose values are all in attributes.</summary>
    Solution,
    Target,
    Task,
    UsingTask,
    /// <summary>A <c>When</c> or an <c>Otherwise</c>.</summary>
    When,
}

/// <summary>
/// The structure of a project file, by the names MSBuild gives its elements: an element is what
/// its place and its name make it. Shared by the layout and by the check of its result.
/// </summary>
internal static class ProjectSchema
{
    /// <summary>Whether a blank line stands between two neighbours that are both of such a kind.</summary>
    public static bool IsGroup(
        ElementKind kind)
        => kind is ElementKind.Choose
        or ElementKind.ImportGroup
        or ElementKind.ItemGroup
        or ElementKind.PropertyGroup
        or ElementKind.Target;

    /// <summary>The kind of an element called <paramref name="name"/> in one of kind <paramref name="parent"/>.</summary>
    public static ElementKind KindOf(
        string name,
        ElementKind parent)
        => parent switch
        {
            ElementKind.Choose => name is "When" or "Otherwise"
                ? ElementKind.When
                : ElementKind.Value,
            ElementKind.ImportGroup => name == "Import"
                ? ElementKind.Import
                : ElementKind.Value,
            ElementKind.ItemGroup => ElementKind.Item,
            ElementKind.Project => name switch
            {
                "Choose" => ElementKind.Choose,
                "Import" or "Sdk" => ElementKind.Import,
                "ImportGroup" => ElementKind.ImportGroup,
                "ItemDefinitionGroup" or "ItemGroup" => ElementKind.ItemGroup,
                "PropertyGroup" => ElementKind.PropertyGroup,
                "Target" => ElementKind.Target,
                "UsingTask" => ElementKind.UsingTask,
                _ => ElementKind.Value,
            },
            ElementKind.Solution => ElementKind.Solution,
            ElementKind.Target => name switch
            {
                "ItemGroup" => ElementKind.ItemGroup,
                "PropertyGroup" => ElementKind.PropertyGroup,
                _ => ElementKind.Task,
            },
            ElementKind.UsingTask => name == "ParameterGroup"
                ? ElementKind.ParameterGroup
                : ElementKind.Value,
            ElementKind.When => name switch
            {
                "Choose" => ElementKind.Choose,
                "ItemDefinitionGroup" or "ItemGroup" => ElementKind.ItemGroup,
                "PropertyGroup" => ElementKind.PropertyGroup,
                _ => ElementKind.Value,
            },
            _ => ElementKind.Value,
        };

    /// <summary>The kind of a root element, or null when the file is no project and no solution.</summary>
    public static ElementKind? KindOfRoot(
        string name)
        => name switch
        {
            "Project" => ElementKind.Project,
            "Solution" => ElementKind.Solution,
            _ => null,
        };
}
