# Csf.Benchmarks

Full-pipeline [BenchmarkDotNet](https://benchmarkdotnet.org/) suite for the C#
formatter: parse → syntactic rewriters → semantic rewriters → build Doc → render,
measured end to end and per stage, with allocations.

## Running

```bash
# Fuller local run — adaptive warmup + iteration count. Tight StdDev/StdErr and
# meaningful percentiles and density plots. Takes several minutes.
dotnet run -c Release --project benchmarks/Csf.Benchmarks

# Fast CI run — ShortRun job (3 warmup + 3 iterations). Finishes in ~2 min.
# Same statistical columns and exporters, just wider variance.
dotnet run -c Release --project benchmarks/Csf.Benchmarks -- --ci

# Filter to a subset (BenchmarkDotNet's normal --filter, after --ci if present)
dotnet run -c Release --project benchmarks/Csf.Benchmarks -- --ci --filter '*Renderer*'
```

`--ci` selects `CiConfig` (ShortRun); without it `LocalConfig` (default adaptive
job) is used. Both share `BenchmarkConfigBase` — identical columns and exporters.

## Inputs

Benchmark inputs are **original synthetic C# source** (`Inputs/*.cs.txt`, embedded
as resources). They are deliberately *not* the kitchen-sink golden case — that file
crams every language construct together and is not representative of real code.
Each sample reads like ordinary production C#:

| Size   | ~Lines | Represents                                                            |
|--------|--------|-----------------------------------------------------------------------|
| Small  | 35     | A typical billing DTO — guard-clause ctor, properties, `ToString`.    |
| Medium | 210    | A realistic application service — DI ctor, ~8 methods, async, LINQ.   |
| Large  | 670    | A larger file of related types — repository, validator, handler, etc. |

## Statistics

Every report carries proper distribution statistics, not just Mean/Error:

- **Mean**, **StdDev**, **StdErr** — central tendency and dispersion.
- **Median**, **Min**, **Max** — distribution shape, robust to outliers.
- **P80**, **P95** — tail percentiles.
- **Allocated** / **Gen0–2** — managed memory per operation (`MemoryDiagnoser`).

The ShortRun (`--ci`) job still reports all of these — its StdDev/StdErr are simply
wider than a full local run's because it uses fewer iterations.

## Visualization

`RPlotExporter` is registered. It does two things:

1. Always writes the **raw per-iteration measurements** as
   `BenchmarkDotNet.Artifacts/results/*-measurements.csv`. This is *tidy* data — one
   row per measured iteration — which is exactly what a violin or kernel-density
   plot needs. Feed it to any plotting tool, e.g. with Python/seaborn:

   ```python
   import pandas as pd, seaborn as sns
   df = pd.read_csv("BenchmarkDotNet.Artifacts/results/<name>-measurements.csv")
   work = df[df["Measurement_IterationStage"] == "Result"]
   sns.violinplot(data=work, x="Target_Method", y="Measurement_Value")
   ```

2. **Auto-renders** box plots and a kernel-density (violin-style) plot to PNG —
   `*-boxplot.png`, `*-density.png` — **but only if [R](https://www.r-project.org/)
   is installed and `Rscript` is on `PATH`.** Install R, then re-run; the plots
   appear next to the CSVs. Without R, step 1 still produces the CSV and the plot
   step is a harmless no-op.

A violin plot is the recommended view: it shows the full measurement distribution
(multi-modality, skew, outliers) that a Mean ± StdDev summary hides.

### Why this approach

BenchmarkDotNet's built-in `RPlotExporter` is the lowest-friction option — it
already understands the measurement schema and produces the box + density plots
the project wants, with zero extra code. Its only cost is the R dependency, which
is why the raw CSV is also surfaced: it keeps a violin plot reproducible from any
toolchain (Python, Julia, a notebook) without R. No third-party plotting library
is added to the build.

## Artifacts

All outputs land in `BenchmarkDotNet.Artifacts/` (gitignored): the GitHub-markdown
tables (`*-report-github.md`), an HTML report, the measurements CSVs and, when R is
present, the plot PNGs. Generated plot files are **not** committed.

In CI the markdown tables are appended to `$GITHUB_STEP_SUMMARY`; the job summary
also notes where the CSV/plot artifacts land on the runner.
