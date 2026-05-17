using System.Reflection;

namespace Csf.Benchmarks;

/// <summary>
/// Representative C# source samples used as benchmark inputs across the pipeline
/// benchmarks. Three sizes — small (~20 lines), medium (~200 lines) and large (the
/// full-language kitchen-sink golden case, ~345 lines) — so a regression can be
/// attributed to a particular input scale.
/// </summary>
internal static class BenchmarkInputs
{
    /// <summary>
    /// Small input: a single tiny class. Deliberately unformatted so the rewriters
    /// and renderer all have real work to do.
    /// </summary>
    public const string Small = """
        using System;
        namespace Demo {
        public class Greeter {
        private readonly string _name;
        public Greeter(string name){_name=name;}
        public string Greet()=>"hello, "+_name;
        public int Count(int x,int y){return x+y;}
        }
        }
        """;

    /// <summary>
    /// Medium input: a handful of types with members, loops, branches and LINQ —
    /// roughly 200 lines of unformatted code, the size of a typical project file.
    /// Built once at static-init time by repeating a representative unit.
    /// </summary>
    public static string Medium { get; } = BuildMedium();

    /// <summary>
    /// Large input: the full-language kitchen-sink golden case, embedded as a
    /// resource at build time (see <c>Csf.Benchmarks.csproj</c>). It exercises every
    /// construct group the formatter supports, so it is the most realistic stress
    /// input available.
    /// </summary>
    public static string Large { get; } = LoadEmbeddedKitchenSink();

    private static string BuildMedium()
    {
        var lines = new List<string>
        {
            "using System;",
            "using System.Linq;",
            "using System.Collections.Generic;",
            "namespace Demo.Medium {",
        };
        for (int typeIndex = 0; typeIndex < 8; typeIndex++)
        {
            AppendType(lines, typeIndex);
        }
        lines.Add("}");
        return string.Join('\n', lines);
    }

    private static void AppendType(List<string> lines, int typeIndex)
    {
        lines.Add($"public class Widget{typeIndex} {{");
        lines.Add($"private int _state;");
        lines.Add($"public int Value {{ get; set; }}");
        lines.Add($"public Widget{typeIndex}(int seed){{_state=seed;}}");
        lines.Add("public int Sum(int a,int b,int c){return a+b+c;}");
        lines.Add("public IEnumerable<int> Positives(IEnumerable<int> source){");
        lines.Add("return from item in source where item>0 select item*2;}");
        lines.Add("public void Loop(){");
        lines.Add("for(int i=0;i<_state;i++){if(i%2==0){Value+=i;}else{Value-=i;}}}");
        lines.Add("public string Describe(int n){return n switch{0=>\"zero\",_=>\"other\"};}");
        lines.Add("}");
    }

    private static string LoadEmbeddedKitchenSink()
    {
        var assembly = Assembly.GetExecutingAssembly();
        using var stream = assembly.GetManifestResourceStream("Csf.Benchmarks.KitchenSink.cs")
            ?? throw new InvalidOperationException(
                "Embedded resource 'Csf.Benchmarks.KitchenSink.cs' not found.");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }
}
