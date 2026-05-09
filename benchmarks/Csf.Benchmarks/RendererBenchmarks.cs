using BenchmarkDotNet.Attributes;
using Csf.Domain;
using Csf.Render;

namespace Csf.Benchmarks;

[MemoryDiagnoser]
public class RendererBenchmarks
{
    private DocRenderer _renderer = null!;
    private Doc _smallDoc = null!;
    private Doc _mediumDoc = null!;

    [GlobalSetup]
    public void Setup()
    {
        _renderer = new DocRenderer();
        _smallDoc = new DocConcat(
            [
                new DocText("namespace Foo;"),
                new DocLine(LineMode.Hard),
                new DocLine(LineMode.Hard),
                new DocText("public class Bar { }"),
                new DocLine(LineMode.Hard),
            ]);
        _mediumDoc = BuildMediumDoc();
    }

    [Benchmark]
    public string RenderSmall() => _renderer.Render(_smallDoc);

    [Benchmark]
    public string RenderMedium() => _renderer.Render(_mediumDoc);

    private static DocConcat BuildMediumDoc()
    {
        List<Doc> items = new(200);
        for (int i = 0; i < 50; i++)
        {
            items.Add(new DocText($"public void Method{i}()"));
            items.Add(new DocLine(LineMode.Hard));
            items.Add(new DocText("{"));
            items.Add(new DocIndent(1, new DocConcat(
                [
                    new DocLine(LineMode.Hard),
                    new DocText("DoIt();"),
                ])));
            items.Add(new DocLine(LineMode.Hard));
            items.Add(new DocText("}"));
            items.Add(new DocLine(LineMode.Hard));
            items.Add(new DocLine(LineMode.Hard));
        }
        return new DocConcat(items);
    }
}
