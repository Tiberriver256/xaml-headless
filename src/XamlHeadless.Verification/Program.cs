using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using XamlHeadless.Core;
using XamlHeadless.Verification;

bool timeToTestOnly = args.Contains("--time-to-test", StringComparer.OrdinalIgnoreCase);
var positionalArgs = args.Where(a => !a.StartsWith("--", StringComparison.Ordinal)).ToArray();
var outputDir = positionalArgs.Length > 0
    ? Path.GetFullPath(positionalArgs[0])
    : Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../../output/verification"));
var tempDir = Path.Combine(outputDir, "scratch");
Directory.CreateDirectory(outputDir);
Directory.CreateDirectory(tempDir);

if (timeToTestOnly)
{
    int maxStates = args.Contains("--exhaustive", StringComparer.OrdinalIgnoreCase) ? int.MaxValue : 12;
    Console.WriteLine($"Running Stateful Model-Based Testing (Time to Test across 9 Libraries, cap={(maxStates == int.MaxValue ? "exhaustive" : maxStates.ToString())})...");
    Console.WriteLine($"  {"Library",-24} {"Fw",-10} {"Rend/Disc",9} {"Exh/Built",9} {"States",7} {"LiveTr",7} {"Oracles",11} {"Viol",5} {"Time to Test",13}");
    Console.WriteLine("  " + new string('-', 103));
    var reports = TimeToTestRunner.RunAllLibraries(tempDir, maxStatesPerComponent: maxStates, onLibraryCompleted: r =>
    {
        string elapsed = r.TotalElapsedMs >= 1000 ? $"{r.TotalElapsedMs / 1000.0:F2}s" : $"{r.TotalElapsedMs:F0}ms";
        string rendDisc = $"{r.RenderedComponents}/{r.DiscoveredComponents}";
        string exhBuilt = $"{r.ExhaustiveComponents}/{r.ConstructibleComponents}";
        string oracles = $"{r.OracleChecksPassed}/{r.OracleChecksTotal}";
        Console.WriteLine($"  {r.LibraryName,-24} {r.Framework,-10} {rendDisc,9} {exhBuilt,9} {r.TotalStatesRendered,7} {r.LiveInstanceTransitions,7} {oracles,11} {r.OracleViolationCount,5} {elapsed,13}");
        Console.Out.Flush();
    });
    double totalSec = reports.Sum(r => r.TotalElapsedMs) / 1000.0;
    Console.WriteLine($"  => Total: {reports.Sum(r => r.RenderedComponents)}/{reports.Sum(r => r.DiscoveredComponents)} components ({reports.Sum(r => r.ExhaustiveComponents)} exhaustive, {reports.Sum(r => r.BoundedComponents)} bounded), {reports.Sum(r => r.TotalStatesRendered)} states, {reports.Sum(r => r.LiveInstanceTransitions)} live transitions, {reports.Sum(r => r.OracleChecksPassed)}/{reports.Sum(r => r.OracleChecksTotal)} oracle checks passed ({reports.Sum(r => r.OracleViolationCount)} violations) in {totalSec:F2}s");
    return reports.All(r => r.RenderedComponents > 0) ? 0 : 1;
}

Console.WriteLine("========================================================================");
Console.WriteLine("  XAML Headless Verification, Fault-Attribution & Performance Suite");
Console.WriteLine($"  Machine: {Environment.OSVersion} | .NET {Environment.Version} | {Environment.ProcessorCount} vCPUs");
Console.WriteLine("========================================================================\n");

// -------------------------------------------------------------------------
// PILLAR 1: Independent Renderer Conformance Suite (MAUI + WPF Primitives)
// -------------------------------------------------------------------------
Console.WriteLine("[1/5] Running Independent Renderer Conformance Suite (30 primitive & Win32 shim tests)...");
var conformance = new List<ConformanceResult>();
conformance.AddRange(MauiConformanceAndBenchmarks.RunConformanceSuite(tempDir));
conformance.AddRange(WpfConformanceAndBenchmarks.RunConformanceSuite(tempDir));

int confPassed = conformance.Count(r => r.Passed);
foreach (var r in conformance)
{
    string badge = r.Passed ? "PASS" : "FAIL";
    Console.WriteLine($"  [{badge}] {r.Id,-8} {r.Name,-54} | {r.Evidence}");
}
Console.WriteLine($"  => Conformance Summary: {confPassed}/{conformance.Count} passed ({100.0 * confPassed / conformance.Count:F1}%)\n");

// -------------------------------------------------------------------------
// PILLAR 2: Automated Pixel-vs-Layout Fault Attribution (Real Scenes + Injection)
// -------------------------------------------------------------------------
Console.WriteLine("[2/5] Running Visual Diagnostics & Fault-Attribution Verification (9 Design Systems)...");
var (mauiReports, injectionProofs) = MauiConformanceAndBenchmarks.RunDiagnosticsAndFaultInjection(outputDir, tempDir);
var wpfReports = WpfConformanceAndBenchmarks.RunSceneDiagnostics(outputDir, tempDir);
var allReports = mauiReports.Concat(wpfReports).ToList();

Console.WriteLine("  Real GitHub Design-System Scenes:");
Console.WriteLine($"  {"Scene",-44} {"Nodes",6} {"Leaves",7} {"Coverage",9} {"Err",4} {"Warn",5} {"Status",6}");
Console.WriteLine("  " + new string('-', 88));
foreach (var rep in allReports)
{
    Console.WriteLine($"  {rep.SceneName,-44} {rep.TotalNodes,6} {rep.LeafNodes,7} {rep.EngineCoveragePercent,8:F1}% {rep.ErrorCount,4} {rep.WarningCount,5} {(rep.Passed ? "PASS" : "FAIL"),6}");
    foreach (var f in rep.Findings)
        Console.WriteLine($"      -> [{f.Severity}] {f.Code} ({f.Attribution}) {f.NodePath}: {f.Message}");
}

Console.WriteLine("\n  Controlled Fault-Injection Attribution Proofs (Renderer vs. XAML vs. Async):");
foreach (var p in injectionProofs)
    Console.WriteLine($"  [{(p.Passed ? "PASS" : "FAIL")}] {p.Id,-8} {p.Name,-58} | {p.Evidence}");

var win32Telemetry = XamlHeadless.Wpf.Win32HeadlessShim.GetTelemetry();
Console.WriteLine($"\n  Win32 P/Invoke Shim Telemetry ({win32Telemetry.Values.Sum()} intercepted calls across {win32Telemetry.Count} unique Win32 APIs):");
foreach (var kv in win32Telemetry.OrderByDescending(x => x.Value))
    Console.WriteLine($"      {kv.Key,-44} x{kv.Value}");
Console.WriteLine();

// -------------------------------------------------------------------------
// PILLAR 3: Performance Profiling & Benchmarks (Phase Breakdown + Allocations)
// -------------------------------------------------------------------------
Console.WriteLine("[3/5] Running Performance Profiler & Throughput Benchmarks...");
var benchmarks = new List<BenchmarkResult>();
benchmarks.AddRange(MauiConformanceAndBenchmarks.RunBenchmarks(tempDir));
benchmarks.AddRange(WpfConformanceAndBenchmarks.RunBenchmarks(tempDir));

Console.WriteLine($"  {"Benchmark",-50} {"Cold",7} {"Mean",7} {"P50",7} {"P95",7} {"RPS",7} {"Alloc",9}");
Console.WriteLine("  " + new string('-', 100));
foreach (var b in benchmarks)
{
    Console.WriteLine($"  {b.Name,-50} {b.ColdMs,6:F1}m {b.MeanMs,6:F1}m {b.P50Ms,6:F1}m {b.P95Ms,6:F1}m {b.RendersPerSec,7:F1} {b.AvgAllocKb,7:F1}KB");
    if (b.AvgPaintMs > 0 || b.AvgLayoutMs > 0)
    {
        Console.WriteLine($"      Phases (ms): Setup={b.AvgSetupMs:F2} | Layout={b.AvgLayoutMs:F2} | Anim={b.AvgAnimMs:F2} | Paint={b.AvgPaintMs:F2} | Png+Hash={b.AvgPngMs:F2} | Json={b.AvgJsonMs:F2}");
    }
    if (!string.IsNullOrEmpty(b.Notes))
        Console.WriteLine($"      Note: {b.Notes}");
}

// -------------------------------------------------------------------------
// PILLAR 4: Causal Profiler & Compiled IL Opcode Hygiene Audit
// -------------------------------------------------------------------------
Console.WriteLine("\n[4/5] Running Causal Profiler (Virtual Speedup) & Compiled IL Hygiene Audit...");
var mauiHotMethods = new HashSet<string>(StringComparer.Ordinal)
{
    "PaintView", "DrawTextInRect", "DrawFormattedSpans", "ResolveUncached",
    "RenderViewWithTree", "GetDesiredSize", "ComputeNonUniformPixelRatio"
};
var wpfHotMethods = new HashSet<string>(StringComparer.Ordinal)
{
    "RenderElementWithTree", "RenderWindowWithTree", "ExtractLayoutTree"
};
var ilAudits = new List<IlMethodAudit>();
ilAudits.AddRange(CausalProfiler.AuditAssemblyIl(typeof(XamlHeadless.Maui.HeadlessMauiEngine).Assembly, mauiHotMethods));
ilAudits.AddRange(CausalProfiler.AuditAssemblyIl(typeof(XamlHeadless.Wpf.HeadlessWpfEngine).Assembly, wpfHotMethods));
ilAudits.AddRange(CausalProfiler.AuditAssemblyIl(typeof(VisualDiagnosticsAnalyzer).Assembly, mauiHotMethods));

int hotBoxCount = ilAudits.Sum(a => a.BoxCount);
Console.WriteLine($"  Compiled IL Hot-Path Audit ({ilAudits.Count} methods, total box opcodes = {hotBoxCount}):");
foreach (var a in ilAudits)
    Console.WriteLine($"      {a.MethodName,-44} IL={a.IlBytes,4}B  box={a.BoxCount,2}  newobj={a.NewObjCount,2}  callvirt={a.CallVirtCount,3}");

// -------------------------------------------------------------------------
// PILLAR 5: Reflection-Based Model-Based Testing ("Time to Test" across all 9 Libraries)
// -------------------------------------------------------------------------
Console.WriteLine("\n[5/5] Running Stateful Model-Based Testing (Time to Test across 9 Libraries)...");
var timeToTestReports = TimeToTestRunner.RunAllLibraries(tempDir, maxStatesPerComponent: 12);
Console.WriteLine($"  {"Library",-24} {"Fw",-10} {"Rend/Disc",9} {"Exh/Built",9} {"States",7} {"LiveTr",7} {"Oracles",11} {"Viol",5} {"Time to Test",13}");
Console.WriteLine("  " + new string('-', 103));
foreach (var r in timeToTestReports)
{
    string elapsed = r.TotalElapsedMs >= 1000 ? $"{r.TotalElapsedMs / 1000.0:F2}s" : $"{r.TotalElapsedMs:F0}ms";
    string rendDisc = $"{r.RenderedComponents}/{r.DiscoveredComponents}";
    string exhBuilt = $"{r.ExhaustiveComponents}/{r.ConstructibleComponents}";
    string oracles = $"{r.OracleChecksPassed}/{r.OracleChecksTotal}";
    Console.WriteLine($"  {r.LibraryName,-24} {r.Framework,-10} {rendDisc,9} {exhBuilt,9} {r.TotalStatesRendered,7} {r.LiveInstanceTransitions,7} {oracles,11} {r.OracleViolationCount,5} {elapsed,13}");
}
double totalMbtSec = timeToTestReports.Sum(r => r.TotalElapsedMs) / 1000.0;
Console.WriteLine($"  => Total: {timeToTestReports.Sum(r => r.RenderedComponents)}/{timeToTestReports.Sum(r => r.DiscoveredComponents)} components ({timeToTestReports.Sum(r => r.ExhaustiveComponents)} exhaustive, {timeToTestReports.Sum(r => r.BoundedComponents)} bounded), {timeToTestReports.Sum(r => r.TotalStatesRendered)} states, {timeToTestReports.Sum(r => r.LiveInstanceTransitions)} live transitions, {timeToTestReports.Sum(r => r.OracleChecksPassed)}/{timeToTestReports.Sum(r => r.OracleChecksTotal)} oracle checks passed ({timeToTestReports.Sum(r => r.OracleViolationCount)} violations) in {totalMbtSec:F2}s");

// Save structured JSON report
var reportPayload = new
{
    GeneratedUtc = DateTime.UtcNow,
    Machine = new { Os = Environment.OSVersion.ToString(), DotNet = Environment.Version.ToString(), Processors = Environment.ProcessorCount },
    Conformance = new { Passed = confPassed, Total = conformance.Count, Results = conformance },
    FaultAttribution = new { RealScenes = allReports, FaultInjectionProofs = injectionProofs },
    Win32ShimTelemetry = new { TotalCalls = win32Telemetry.Values.Sum(), UniqueApis = win32Telemetry.Count, ByApi = win32Telemetry },
    Benchmarks = benchmarks,
    IlAudit = new { HotMethods = ilAudits, TotalHotBoxes = hotBoxCount },
    TimeToTest = timeToTestReports
};
var jsonOpts = new JsonSerializerOptions
{
    WriteIndented = true,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    Converters = { new JsonStringEnumConverter() }
};
string reportPath = Path.Combine(outputDir, "verification_report.json");
File.WriteAllText(reportPath, JsonSerializer.Serialize(reportPayload, jsonOpts));
Console.WriteLine($"\n[Verification] Full report written to {reportPath}");

bool allOk = confPassed == conformance.Count
             && injectionProofs.All(p => p.Passed)
             && allReports.All(r => r.Passed)
             && hotBoxCount == 0
             && timeToTestReports.All(r => r.RenderedComponents > 0);
Console.WriteLine($"[Verification] Overall Verdict: {(allOk ? "ALL PASSED" : "FAILED — SEE FINDINGS ABOVE")}");
return allOk ? 0 : 1;
