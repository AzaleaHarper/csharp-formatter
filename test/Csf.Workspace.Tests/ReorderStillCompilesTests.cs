using Csf.Workspace.Loading;
using Csf.Workspace.Tests.Loading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;

namespace Csf.Workspace.Tests;

/// <summary>
/// The reorder never writes code that does not compile, nor code in which a call reaches
/// another method than before. Each parameter list is sorted by its own names, so two that
/// differ as written can become one signature, and a method can part from the interface member
/// a derived type implements with it: there the members stay as written. Every case is built
/// before and after csf, and where it has calls, what they answer is compared.
/// </summary>
public sealed class ReorderStillCompilesTests
{
    public static TheoryData<string, string, string?> Members
        => new()
        {
            {
                "Two Overloads",
                """
                public class Post
                {
                    public string Send(int c, string a, bool b) => "first" + c + a + b;
                    public string Send(bool b, int c, string a) => "second" + c + a + b;
                }
                """,
                """
                new Post().Send(1, "x", true) + new Post().Send(true, 1, "x")
                """
            },
            {
                "Two Constructors",
                """
                public class Post
                {
                    private readonly string _text;
                    public Post(int c, string a, bool b) { _text = "first" + c + a + b; }
                    public Post(bool b, int c, string a) { _text = "second" + c + a + b; }
                    public override string ToString() => _text;
                }
                """,
                """
                new Post(1, "x", true).ToString() + new Post(true, 1, "x")
                """
            },
            {
                "An Indexer Onto One As Written",
                """
                public class Grid
                {
                    public string this[int row, string column] => "first" + row + column;
                    public string this[string line, int mark] => "second" + line + mark;
                }
                """,
                """
                new Grid()[1, "x"] + new Grid()["x", 1]
                """
            },
            {
                "Two Indexers",
                """
                public class Grid
                {
                    public string this[int c, string a, bool b] => "first" + c + a + b;
                    public string this[bool b, int c, string a] => "second" + c + a + b;
                }
                """,
                """
                new Grid()[1, "x", true] + new Grid()[true, 1, "x"]
                """
            },
            {
                "An Implementation Onto An Overload Of Its Class",
                """
                public interface IPost
                {
                    string Send(int size, string name);
                }
                public class Post : IPost
                {
                    public string Send(int size, string name) => "first" + size + name;
                    public string Send(string head, int tail) => "second" + head + tail;
                }
                """,
                """
                ((IPost)new Post()).Send(1, "x") + new Post().Send("x", 1)
                """
            },
            {
                "An Override Onto An Overload Of Its Class",
                """
                public abstract class Post
                {
                    public abstract string Send(int size, string name);
                }
                public class Letter : Post
                {
                    public override string Send(int size, string name) => "first" + size + name;
                    public string Send(string head, int tail) => "second" + head + tail;
                }
                """,
                """
                ((Post)new Letter()).Send(1, "x") + new Letter().Send("x", 1)
                """
            },
            {
                "Two Abstract Methods And Their Overrides",
                """
                public abstract class Post
                {
                    public abstract string Send(int c, string a, bool b);
                    public abstract string Send(bool b, int c, string a);
                }
                public class Letter : Post
                {
                    public override string Send(int c, string a, bool b) => "first" + c + a + b;
                    public override string Send(bool b, int c, string a) => "second" + c + a + b;
                }
                """,
                """
                new Letter().Send(1, "x", true) + new Letter().Send(true, 1, "x")
                """
            },
            {
                "Two Generic Methods",
                """
                public class Post
                {
                    public string Send<T>(T c, string a, bool b) => "first" + c + a + b;
                    public string Send<U>(bool b, U c, string a) => "second" + c + a + b;
                }
                """,
                """
                new Post().Send(1, "x", true) + new Post().Send(true, 1, "x")
                """
            },
            {
                "Overloads Apart Only By The Kind Of Reference",
                """
                public class Post
                {
                    public string Send(ref int c, string a, bool b) => "first" + c + a + b;
                    public string Send(bool b, out int c, string a) { c = 2; return "second" + c + a + b; }
                }
                """,
                null
            },
            {
                "Dynamic And Object",
                """
                public class Post
                {
                    public string Send(object c, string a, bool b) => "first" + c + a + b;
                    public string Send(bool b, dynamic c, string a) => "second" + c + a + b;
                }
                """,
                null
            },
            {
                "Tuples With Other Names",
                """
                public class Post
                {
                    public string Send((int One, int Two) c, string a, bool b) => "first" + c + a + b;
                    public string Send(bool b, (int Up, int Down) c, string a) => "second" + c + a + b;
                }
                """,
                """
                new Post().Send((1, 2), "x", true) + new Post().Send(true, (1, 2), "x")
                """
            },
            {
                "Overloads With Optional Parameters",
                """
                public class Post
                {
                    public string Send(int c, string a, bool b = true) => "first" + c + a + b;
                    public string Send(string a, bool d, int c = 3) => "second" + c + a + d;
                }
                """,
                """
                new Post().Send(1, "x") + new Post().Send("x", true)
                """
            },
            {
                "Extension Methods",
                """
                public static class Post
                {
                    public static string Send(this Uri to, int c, string a, bool b) => "first" + c + a + b;
                    public static string Send(this Uri to, bool b, int c, string a) => "second" + c + a + b;
                }
                """,
                """
                new Uri("http://a").Send(1, "x", true) + new Uri("http://a").Send(true, 1, "x")
                """
            },
            {
                "An Extension Block",
                """
                public static class Post
                {
                    extension(Uri to)
                    {
                        public string Send(int c, string a, bool b) => "first" + c + a + b;
                        public string Send(bool b, int c, string a) => "second" + c + a + b;
                    }
                }
                """,
                """
                new Uri("http://a").Send(1, "x", true) + new Uri("http://a").Send(true, 1, "x")
                """
            },
            {
                "An Extension Block And A Classic Extension",
                """
                public static class Post
                {
                    extension(Uri to)
                    {
                        public string Send(int c, string a, bool b) => "first" + c + a + b;
                    }
                    public static string Send(this Uri to, bool b, int c, string a) => "second" + c + a + b;
                }
                """,
                """
                new Uri("http://a").Send(1, "x", true) + new Uri("http://a").Send(true, 1, "x")
                """
            },
            {
                "Explicit Implementations",
                """
                public interface IPost
                {
                    string Send(int c, string a, bool b);
                    string Send(bool b, int c, string a);
                }
                public class Post : IPost
                {
                    string IPost.Send(int c, string a, bool b) => "first" + c + a + b;
                    string IPost.Send(bool b, int c, string a) => "second" + c + a + b;
                }
                """,
                """
                ((IPost)new Post()).Send(1, "x", true) + ((IPost)new Post()).Send(true, 1, "x")
                """
            },
            {
                "A Partial Method And An Overload In The Other Part",
                """
                public partial class Post
                {
                    public partial string Send(int c, string a, bool b);
                }
                public partial class Post
                {
                    public partial string Send(int c, string a, bool b) => "first" + c + a + b;
                    public string Send(bool b, int c, string a) => "second" + c + a + b;
                }
                """,
                """
                new Post().Send(1, "x", true) + new Post().Send(true, 1, "x")
                """
            },
            {
                "A Static And An Instance Method",
                """
                public class Post
                {
                    public static string Send(int c, string a, bool b) => "first" + c + a + b;
                    public string Send(bool b, int c, string a) => "second" + c + a + b;
                }
                """,
                """
                Post.Send(1, "x", true) + new Post().Send(true, 1, "x")
                """
            },
            {
                "Params Arrays",
                """
                public class Post
                {
                    public string Send(int c, string a, params bool[] rest) => "first" + c + a + rest.Length;
                    public string Send(string a, int c, params bool[] rest) => "second" + c + a + rest.Length;
                }
                """,
                """
                new Post().Send(1, "x", true) + new Post().Send("x", 1, true)
                """
            },
            {
                "A Call That Would Fit Both Sorted Overloads",
                """
                public class Post
                {
                    public string Send(object c, string a, int b) => "first" + c + a + b;
                    public string Send(int n, object m, string z) => "second" + n + m + z;
                }
                """,
                """
                new Post().Send("s", "x", 1) + new Post().Send(1, "y", "z")
                """
            },
            {
                "A Base Class And The Class Derived From It",
                """
                public class Post
                {
                    public string Send(int c, string a, bool b) => "first" + c + a + b;
                }
                public class Letter : Post
                {
                    public string Send(bool b, int c, string a) => "second" + c + a + b;
                }
                """,
                """
                new Letter().Send(1, "x", true) + new Letter().Send(true, 1, "x")
                """
            },
            {
                "A Generic Base Class With Its Argument Filled In",
                """
                public class Post<T>
                {
                    public string Send(T c, string a, bool b) => "first" + c + a + b;
                }
                public class Letter : Post<int>
                {
                    public string Send(bool b, int c, string a) => "second" + c + a + b;
                }
                """,
                """
                new Letter().Send(1, "x", true) + new Letter().Send(true, 1, "x")
                """
            },
            {
                "An Inherited Method That Moves",
                """
                public interface IShape
                {
                    string Area(int a, string b);
                }
                public class Base
                {
                    public string Area(int width, string height) => width + height;
                }
                public class Derived : Base, IShape
                {
                }
                """,
                """
                ((IShape)new Derived()).Area(1, "x") + new Derived().Area(2, "y")
                """
            },
            {
                "An Interface Member That Moves",
                """
                public interface IShape
                {
                    string Area(int width, string height);
                }
                public class Base
                {
                    public string Area(int a, string b) => a + b;
                }
                public class Derived : Base, IShape
                {
                }
                """,
                """
                ((IShape)new Derived()).Area(1, "x") + new Derived().Area(2, "y")
                """
            },
            {
                "An Interface Member And An Inherited Method That Move Differently",
                """
                public interface IShape
                {
                    string Area(int b, string c, bool a);
                }
                public class Base
                {
                    public string Area(int c, string a, bool b) => "" + c + a + b;
                }
                public class Derived : Base, IShape
                {
                }
                """,
                """
                ((IShape)new Derived()).Area(1, "x", true) + new Derived().Area(2, "y", false)
                """
            },
            {
                "An Inherited Method For An Interface Of The Framework",
                """
                public class Base
                {
                    public string ToString(string text, IFormatProvider culture) => "base" + text;
                }
                public class Derived : Base, IFormattable
                {
                }
                """,
                """
                ((IFormattable)new Derived()).ToString("x", null) + new Derived().ToString("y", null)
                """
            },
            {
                "An Inherited Generic Method",
                """
                public interface IShape
                {
                    string Area<T>(T a, string b);
                }
                public class Base
                {
                    public string Area<T>(T width, string height) => width + height;
                }
                public class Derived : Base, IShape
                {
                }
                """,
                """
                ((IShape)new Derived()).Area(1, "x") + new Derived().Area(2, "y")
                """
            },
            {
                "An Inherited Indexer",
                """
                public interface IShape
                {
                    string this[int a, string b] { get; }
                }
                public class Base
                {
                    public string this[int width, string height] => width + height;
                }
                public class Derived : Base, IShape
                {
                }
                """,
                """
                ((IShape)new Derived())[1, "x"] + new Derived()[2, "y"]
                """
            },
            {
                "An Inherited Virtual Method And Its Override",
                """
                public interface IShape
                {
                    string Area(int a, string b);
                }
                public class Base
                {
                    public virtual string Area(int width, string height) => width + height;
                }
                public class Middle : Base
                {
                    public override string Area(int width, string height) => "m" + width + height;
                }
                public class Derived : Middle, IShape
                {
                }
                """,
                """
                ((IShape)new Derived()).Area(1, "x") + new Derived().Area(2, "y")
                """
            },
            {
                "An Inherited Method With Optional Parameters",
                """
                public interface IShape
                {
                    string Area(int width, string height);
                }
                public class Base
                {
                    public string Area(int width = 1, string height = "h") => width + height;
                }
                public class Derived : Base, IShape
                {
                }
                public class Other : IShape
                {
                    public string Area(int width, string height) => "o" + width + height;
                }
                """,
                """
                ((IShape)new Derived()).Area(1, "x") + new Derived().Area(2, "y") + new Derived().Area()
                """
            },
            {
                "An Inherited Method For Two Interfaces",
                """
                public interface IShape
                {
                    string Area(int a, string b);
                }
                public interface IField
                {
                    string Area(int width, string height);
                }
                public class Base
                {
                    public string Area(int width, string height) => width + height;
                }
                public class Derived : Base, IShape
                {
                }
                public class Meadow : Base, IField
                {
                }
                """,
                """
                ((IShape)new Derived()).Area(1, "x") + ((IField)new Meadow()).Area(2, "y")
                """
            },
            {
                "An Inherited Method Onto A Derived One As Written",
                """
                public class Post
                {
                    public string Send(int size, string name) => "first" + size + name;
                }
                public class Letter : Post
                {
                    public string Send(string head, int tail) => "second" + head + tail;
                }
                """,
                """
                new Letter().Send(1, "x") + new Letter().Send("x", 1)
                """
            },
        };

    [Fact]
    public void A_Clash_Between_Two_Projects_Keeps_Both()
    {
        var plan
            = PlanAcrossProjects(
                app: "public class Letter : Post { public string Send(bool b, int c, string a) => a; }",
                appSoundness: ProjectSoundness.Sound,
                lib: "public class Post { public string Send(int c, string a, bool b) => a; public string Pack(int z, string a) => a; }");

        Assert.Contains(
            "Pack",
            Assert.Single(plan.FamilyKeys));
    }

    [Fact]
    public void A_Member_Kept_For_Another_Reason_Keeps_The_One_It_Would_Clash_With()
    {
        // Send(string, int) cannot move, its method group is used, and Post.Send of the base
        // moves onto it; the member tied to Post.Send through Reply stays with it.
        var files
            = new[]
            {
                """
            public interface IReply
            {
                string Send(int size, string name);
            }
            public class Post
            {
                public string Send(int size, string name) => "first" + size + name;
            }
            public class Reply : Post, IReply
            {
            }
            public class Letter : Post
            {
                public string Send(string head, int tail) => "second" + head + tail;
                public Func<string, int, string> Sender => Send;
            }
            """,
            };

        Assert.Equal(
            files,
            Sorted(files));
    }

    [Theory]
    [InlineData(
        ProjectSoundness.Sound,
        3)]
    [InlineData(
        ProjectSoundness.Degraded,
        0)]
    public void A_Method_Tied_To_One_In_A_Project_That_Did_Not_Load_Whole_Stays_With_It(
        ProjectSoundness appSoundness,
        int planned)
    {
        // Other is a project beside App: its own families are safe to sort. Its Square
        // implements Lib's interface with an inherited method, and Lib, which App depends on,
        // keeps its order while App did not load whole.
        var plan
            = PlanAcrossProjects(
                app: "public class App { public int Run(int z, string a) => z; }",
                appSoundness: appSoundness,
                lib: "public interface IShape { int Area(int width, string height); }",
                other: "public class Base { public int Area(int width, string height) => width; } public class Square : Base, IShape { }");

        Assert.Equal(
            planned,
            plan.Count);
    }

    private static WholeSetReorderPlan PlanAcrossProjects(
        string app,
        ProjectSoundness appSoundness,
        string lib,
        string other = "")
    {
        var libCompilation
            = Compile(
                "Lib",
                lib);

        var libReference
            = libCompilation.ToMetadataReference();

        ProjectCompilation[] projects
            =
            [
                ProjectOf(
                    libCompilation,
                    "Lib"),
                ProjectOf(
                    Compile(
                        "App",
                        app)
                        .AddReferences(libReference),
                    "App"),
                ProjectOf(
                    Compile(
                        "Other",
                        other)
                        .AddReferences(libReference),
                    "Other"),
            ];

        return WholeSetReorderPlanBuilder.Build(
            projects,
            [
                Outcome(
                    "Lib",
                    ProjectSoundness.Sound),
                Outcome(
                    "App",
                    appSoundness,
                    "Lib"),
                Outcome(
                    "Other",
                    ProjectSoundness.Sound),
            ]);
    }

    private static CSharpCompilation Compile(
        string name,
        string source)
        => CSharpCompilation.Create(
            name,
            [
                CSharpSyntaxTree.ParseText(
                    source,
                    path: $"/repo/{name}/{name}.cs"),
            ],
            FileSetCompilation.Create([])
                .References,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));

    private static ProjectCompilation ProjectOf(
        CSharpCompilation compilation,
        string name)
        => ProjectCompilationFactory.Of(
            compilation,
            name,
            new TargetFramework("net11.0"));

    private static ProjectLoadOutcome Outcome(
        string name,
        ProjectSoundness soundness,
        params string[] references)
        => new(
            new ProjectFile(
                CompileFiles: [],
                ConditionalDefineConstants: [],
                DefineConstants: [],
                ImplicitUsingsEnabled: false,
                InternalsVisibleToAssemblies: [],
                LangVersions: new Dictionary<TargetFramework, string>(),
                NullableContextOptions: NullableContextOptions.Disable,
                ProjectFilePath: name,
                ProjectReferences: [
                    ..references.Select(
                        reference => new ProjectReferenceEntry(
                            Path: reference,
                            PrivateAssetsAll: false)),
                ],
                TargetFrameworks: []),
            soundness,
            soundness == ProjectSoundness.Sound
                ? null
                : "test")
        {
            ConsumersSeen = true,
        };

    [Fact]
    public void Overloads_That_Stay_Apart_Are_Sorted()
    {
        // Beside the clash of Send, everything that has no part in it: overloads of other
        // types, of another length or number of type parameters, a method of that name on an
        // unrelated type, and a private one of the base type.
        var sorted
            = Sorted(
                [
                    """
                public class Post
                {
                    public string Send(int c, string a, bool b) => "" + c + a + b;
                    public string Send(bool b, int c, string a) => "" + c + a + b;
                    public string Send(string z, long y) => z + y;
                    public string Pack(int size, string name) => name + size;
                    public string Pack(int size, char mark) => "" + size + mark;
                    public string Pack<T>(T thing, int size, string name) => name + size + thing;
                    public string Wrap(bool b, int c, string a) => "" + c + a + b;
                    public string Wrap<T>(int c, string a, bool b) => "" + c + a + b;
                }
                public class Parcel
                {
                    public string Send(int c, string a, bool b) => "" + c + a + b;
                    private string Load(bool b, int c, string a) => "" + c + a + b;
                }
                public class Crate : Parcel
                {
                    public string Load(int c, string a, bool b) => "" + c + a + b;
                }
                """,
                ])[0];

        Assert.Contains(
            "public string Send(int c, string a, bool b) => \"\" + c + a + b;\n    public string Send(bool b, int c, string a)",
            sorted);

        Assert.Contains(
            "Send(long y, string z)",
            sorted);

        Assert.Contains(
            "Pack(string name, int size)",
            sorted);

        Assert.Contains(
            "Pack(char mark, int size)",
            sorted);

        Assert.Contains(
            "Pack<T>(string name, int size, T thing)",
            sorted);

        Assert.Contains(
            "Wrap(string a, bool b, int c)",
            sorted);

        Assert.Contains(
            "Wrap<T>(string a, bool b, int c)",
            sorted);

        Assert.Contains(
            "public string Load(string a, bool b, int c)",
            sorted);

        Assert.Contains(
            "Send(string a, bool b, int c)",
            sorted);

        AssertCompiles(
            [
                sorted,
            ],
            "sorted");
    }

    [Theory]
    [MemberData(nameof(Members))]
    public void What_Compiled_Before_Compiles_After_And_Answers_The_Same(
        string name,
        string source,
        string? calls)
    {
        string[] files
            = calls is null
            ? [
                source,
            ]
            : [
                source,
                $"public static class Probe {{ public static string Run() => {calls}; }}",
            ];

        AssertCompiles(
            files,
            $"{name}, before csf");

        var answerBefore
            = calls is null
            ? null
            : Executed.Run(files);

        var sorted
            = Sorted(files);

        AssertCompiles(
            sorted,
            $"{name}, after csf");

        if (calls is not null)
        {
            Assert.Equal(
                answerBefore,
                Executed.Run(sorted));
        }

        Assert.Equal(
            sorted,
            Sorted(sorted));
    }

    private static void AssertCompiles(
        string[] files,
        string when)
    {
        var errors
            = FileSetCompilation.Create(
                files.Select(
                    file => CSharpSyntaxTree.ParseText(file)))
                .GetDiagnostics()
                .Where(
                    diagnostic => diagnostic.Severity
                        == DiagnosticSeverity.Error)
                .ToList();

        Assert.True(
            errors.Count == 0,
            $"{when}: {string.Join("; ", errors)}\n{string.Join("\n", files)}");
    }

    private static string[] Sorted(
        string[] files)
        => WholeSetParameterReorder.Run(
            files
                .Select(
                    (text,
                     index) => new WholeSetParameterReorder.FileText(
                         $"{index}.cs",
                         text))
                .ToArray())
            .Select(file => file.Source)
            .ToArray();
}
