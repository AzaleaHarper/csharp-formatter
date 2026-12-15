using Csf.Workspace.Loading;
using Csf.Workspace.Tests.Loading;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;

namespace Csf.Workspace.Tests;

/// <summary>
/// <see cref="SerializedTypeOrder"/> finds the types a serializer reads from the loaded
/// compilations, closes over their serialized members, bases and derived types, and leaves
/// out the ones whose serialized members all have an explicit order. The whole-set member
/// reorder given that set writes the same JSON as the original.
/// </summary>
public sealed class SerializedTypeOrderTests
{
    private const string Dto
        = """
          public class Dto
          {
              public int Z { get; set; }
              public int A { get; set; }
          }
          """;

    [Fact]
    public void A_Controller_Action_Keeps_Its_Parameter_And_Result_Types()
    {
        var kept
            = Kept(
                (
                    "Mvc.cs",
                    "namespace Microsoft.AspNetCore.Mvc { public abstract class ControllerBase { protected object Ok(object value) => value; } public class ActionResult<T> { } }"),
                (
                    "Things.cs",
                    """
                              public class ThingsController : Microsoft.AspNetCore.Mvc.ControllerBase
                              {
                                  public Microsoft.AspNetCore.Mvc.ActionResult<Thing> Get() => new();
                                  public System.Threading.Tasks.Task Put(Update update) => System.Threading.Tasks.Task.CompletedTask;
                                  public object Patch() => Ok(new Patched());
                                  private Hidden Helper() => new();
                              }
                              public class Thing { public int Z { get; set; } public int A { get; set; } }
                              public class Update { public int Z { get; set; } public int A { get; set; } }
                              public class Patched { public int Z { get; set; } public int A { get; set; } }
                              public class Hidden { public int Z { get; set; } public int A { get; set; } }
                              """));

        Assert
            .Equal(
                "ThingsController.Get takes or returns it",
                kept["Thing"]);

        Assert
            .Equal(
                "ThingsController.Put takes or returns it",
                kept["Update"]);

        Assert
            .Equal(
                "Microsoft.AspNetCore.Mvc.ControllerBase.Ok reads it (Things.cs:5)",
                kept["Patched"]);

        Assert
            .DoesNotContain(
                "Hidden",
                kept.Keys);
    }

    [Fact]
    public void A_Field_Handed_To_Newtonsoft_Keeps_Its_Declared_Type()
    {
        var kept
            = Kept(
                (
                    "Newtonsoft.cs",
                    """namespace Newtonsoft.Json { public static class JsonConvert { public static string SerializeObject(object value, object settings) => ""; } }"""),
                (
                    "Audit.cs",
                    "public class AuditChange { public int Z { get; set; } public int A { get; set; } }"),
                (
                    "Test.cs",
                    "class Test { private readonly AuditChange _change = new(); string M() => Newtonsoft.Json.JsonConvert.SerializeObject(_change, null); }"));

        Assert
            .Equal(
                "Newtonsoft.Json.JsonConvert.SerializeObject reads it (Test.cs:1)",
                kept["AuditChange"]);
    }

    [Fact]
    public void A_Minimal_Api_Handler_Keeps_Its_Result_Type()
    {
        var kept
            = Kept(
                (
                    "Builder.cs",
                    "namespace Microsoft.AspNetCore.Builder { public static class Routes { public static object MapGet(this object app, string pattern, System.Delegate handler) => app; } }"),
                (
                    "App.cs",
                    """
                           using Microsoft.AspNetCore.Builder;
                           class App { static void M(object app) => app.MapGet("/reply", (Query query) => new Reply()); }
                           public class Reply { public int Z { get; set; } public int A { get; set; } }
                           public class Query { public int Z { get; set; } public int A { get; set; } }
                           """));

        Assert
            .Equal(
                "a MapGet handler takes or returns it (App.cs:2)",
                kept["Reply"]);

        Assert
            .Equal(
                "a MapGet handler takes or returns it (App.cs:2)",
                kept["Query"]);
    }

    [Fact]
    public void A_Serializer_Attribute_Naming_A_Type_And_A_Marked_Type_Are_Kept()
    {
        var kept
            = Kept(
                (
                    "Model.cs",
                    """
                             [System.Text.Json.Serialization.JsonSerializable(typeof(Target))]
                             public partial class Context { }
                             public class Target { public int Z { get; set; } public int A { get; set; } }
                             [System.Runtime.Serialization.DataContract]
                             public class Contract { [System.Runtime.Serialization.DataMember] public Part Z { get; set; } }
                             public class Part { public int Z { get; set; } public int A { get; set; } }
                             """));

        Assert
            .Equal(
                "[JsonSerializableAttribute] names it (Model.cs:1)",
                kept["Target"]);

        Assert
            .Equal(
                "it carries [DataContract]",
                kept["Contract"]);

        Assert
            .Equal(
                "it is the type of Contract.Z, which is serialized",
                kept["Part"]);
    }

    [Fact]
    public void A_Type_Handed_To_System_Text_Json_Is_Kept_With_The_Call_As_Its_Reason()
    {
        var kept
            = Kept(
                (
                    "Dto.cs",
                    Dto),
                (
                    "Use.cs",
                    "class Use { static string M() => System.Text.Json.JsonSerializer.Serialize(new Dto()); }"),
                (
                    "Plain.cs",
                    "class Plain { public int Z { get; set; } public int A { get; set; } }"));

        Assert
            .Equal(
                "System.Text.Json.JsonSerializer.Serialize reads it (Use.cs:1)",
                kept["Dto"]);

        Assert
            .DoesNotContain(
                "Plain",
                kept.Keys);
    }

    [Fact]
    public void A_Type_With_An_Explicit_Order_Is_Traversed_But_Not_Kept()
    {
        var kept
            = Kept(
                (
                    "Model.cs",
                    """
                             using System.Text.Json.Serialization;
                             public class Ordered { [JsonPropertyOrder(2)] public Inner Z { get; set; } [JsonPropertyOrder(1)] public int A { get; set; } }
                             public class Inner { public int Z { get; set; } public int A { get; set; } }
                             """),
                (
                    "Use.cs",
                    "class Use { static string M() => System.Text.Json.JsonSerializer.Serialize(new Ordered()); }"));

        Assert
            .Equal(
                [
                    "Inner"
                ],
                kept.Keys);
    }

    [Fact]
    public void The_Closure_Covers_Member_Types_Bases_And_Derived_Types()
    {
        var kept
            = Kept(
                (
                    "Model.cs",
                    """
                             public class Order { public Line[] Lines { get; set; } public System.Collections.Generic.Dictionary<string, Note> Notes { get; set; } private Secret _secret; }
                             public class Line : Base { public int Z { get; set; } public int A { get; set; } }
                             public class Base { public int Id { get; set; } }
                             public class Special : Line { }
                             public class Note { }
                             public class Secret { }
                             public class Unrelated { public int Z { get; set; } public int A { get; set; } }
                             """),
                (
                    "Use.cs",
                    "class Use { static string M() => System.Text.Json.JsonSerializer.Serialize(new Order()); }"));

        Assert
            .Equal(
                [
                    "Base",
                    "Line",
                    "Note",
                    "Order",
                    "Special"
                ],
                kept
                    .Keys
                    .Order(
                        StringComparer.Ordinal));

        Assert
            .Equal(
                "it is the type of Order.Lines, which is serialized",
                kept["Line"]);

        Assert
            .Equal(
                "Line, which is serialized, derives from it",
                kept["Base"]);

        Assert
            .Equal(
                "it derives from Line, which is serialized",
                kept["Special"]);
    }

    [Fact]
    public void The_Digest_Follows_The_Keys()
    {
        Dictionary<string, string> one
            = new()
            {
                ["A"] = "x",
                ["B"] = "y",
            };

        Dictionary<string, string> same
            = new()
            {
                ["B"] = "other reason",
                ["A"] = "z",
            };

        Dictionary<string, string> other
            = new()
            {
                ["A"] = "x",
            };

        Assert
            .Equal(
                SerializedTypeOrder
                    .Digest(
                        one),
                SerializedTypeOrder
                    .Digest(
                        same));

        Assert
            .NotEqual(
                SerializedTypeOrder
                    .Digest(
                        one),
                SerializedTypeOrder
                    .Digest(
                        other));

        Assert
            .Equal(
                string.Empty,
                SerializedTypeOrder
                    .Digest(
                        null));

        Assert
            .Equal(
                string.Empty,
                SerializedTypeOrder
                    .Digest(
                        new Dictionary<string, string>()));
    }

    [Fact]
    public void The_Whole_Set_Reorder_Given_The_Kept_Types_Writes_The_Same_Json()
    {
        const string source
            = """
              using System.Text.Json;
              public class Dto
              {
                  public int Z { get; set; }
                  public int A { get; set; }
                  public Inner Inner { get; set; } = new();
              }
              public class Inner
              {
                  public int Y { get; set; } = 2;
                  public int B { get; set; } = 1;
              }
              public static class Probe
              {
                  public static string Run() => JsonSerializer.Serialize(new Dto { Z = 1, A = 2 });
              }
              """;

        var kept
            = Kept(
                (
                    "Dto.cs",
                    source));

        var withKept
            = WholeSetMemberReorder
                .Run(
                    [
                        new WholeSetMemberReorder.FileText(
                            "/w/Dto.cs",
                            source)
                    ],
                    keptMemberOrderTypes: kept)[0]
                .Source;

        var without
            = WholeSetMemberReorder
                .Run(
                    [
                        new WholeSetMemberReorder.FileText(
                            "/w/Dto.cs",
                            source)
                    ])[0]
                .Source;

        Assert
            .Equal(
                """{"Z":1,"A":2,"Inner":{"Y":2,"B":1}}""",
                Executed
                    .Run(
                        [
                            source
                        ]));

        Assert
            .Equal(
                Executed
                    .Run(
                        [
                            source
                        ]),
                Executed
                    .Run(
                        [
                            withKept
                        ]));

        // The control: the sort alone changes the JSON, so the test sees the difference.
        Assert
            .Equal(
                """{"A":2,"Inner":{"B":1,"Y":2},"Z":1}""",
                Executed
                    .Run(
                        [
                            without
                        ]));
    }

    private static IReadOnlyDictionary<string, string> Kept(
        params (string Path, string Source)[] files)
    {
        var trees
            = files
                .Select(
                    file =>
                        CSharpSyntaxTree
                            .ParseText(
                                file.Source,
                                path: $"/w/{file.Path}"))
                .ToList();

        var compilation
            = FileSetCompilation
                .Create(
                    trees);

        var paths
            = files
                .Select(file => $"/w/{file.Path}")
                .ToList();

        WorkspaceModel model
            = new(
                Compilations: [
                    ProjectCompilationFactory
                        .Of(
                            compilation,
                            "/w/P.csproj",
                            new TargetFramework(
                                "net10.0"))
                ],
                FormattingScope: paths,
                Universe: paths);

        return SerializedTypeOrder
            .Compute(
                model);
    }
}
