using BenchmarkDotNet.Attributes;
using Csf.Domain;
using Csf.Render;

namespace Csf.Benchmarks;

[MemoryDiagnoser]
public class RendererBenchmarks
{
    private DocRenderer _docRenderer
        = null!;

    private Doc _mediumDoc
        = null!;

    private Doc _smallDoc
        = null!;

    [Benchmark]
    public string RenderMedium()
        => _docRenderer
            .Render(
                _mediumDoc);

    [Benchmark]
    public string RenderSmall()
        => _docRenderer
            .Render(
                _smallDoc);

    [GlobalSetup]
    public void Setup()
    {
        _docRenderer
            = new DocRenderer();

        _smallDoc
            = new DocConcat(
                [
                    new DocText(
                        "namespace Foo;"),
                    new DocLine(
                        LineMode.Hard),
                    new DocLine(
                        LineMode.Hard),
                    new DocText(
                        "public class Bar { }"),
                    new DocLine(
                        LineMode.Hard),
                ]);

        _mediumDoc
            = BuildMediumDoc();
    }

    private static DocConcat BuildMediumDoc()
    {
        List<Doc> items
            = new(
                200);

        for (
            int i
                = 0;
            i < 50;
            i++)
        {
            AppendMethodDeclaration(
                items,
                i);
        }

        return new DocConcat(
            items);
    }

    private static void AppendMethodDeclaration(
        List<Doc> items,
        int methodIndex)
    {
        items
            .Add(
                new DocText(
                    $"public void Method{methodIndex}()"));

        items
            .Add(
                new DocLine(
                    LineMode.Hard));

        items
            .Add(
                new DocText(
                    "{"));

        items
            .Add(
                new DocIndent(
                    1,
                    new DocConcat(
                        [
                            new DocLine(
                                LineMode.Hard),
                            new DocText(
                                "DoIt();"),
                        ])));

        items
            .Add(
                new DocLine(
                    LineMode.Hard));

        items
            .Add(
                new DocText(
                    "}"));

        items
            .Add(
                new DocLine(
                    LineMode.Hard));

        items
            .Add(
                new DocLine(
                    LineMode.Hard));
    }
}
