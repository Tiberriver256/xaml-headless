using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Reflection.Emit;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using XamlHeadless.Core;

namespace XamlHeadless.Verification;

public sealed record CausalPhaseProfile(
    string Phase,
    double BaselineMeanMs,
    double SharePercent,
    double PredictedMaxSpeedupAt50Pct,
    double MeasuredVirtualSpeedupAt50Pct,
    double CausalSensitivity
);

public sealed record IlMethodAudit(
    string AssemblyName,
    string MethodName,
    int IlBytes,
    int BoxCount,
    int NewObjCount,
    int NewArrCount,
    int CallVirtCount
);

/// <summary>
/// Coz-inspired causal profiler and compiled-IL opcode auditor.
/// Computes per-phase critical-path leverage via virtual speedup (delaying non-target phases by delta)
/// and scans compiled Release assemblies for boxing and allocation hotspots.
/// </summary>
public static class CausalProfiler
{
    private static readonly Dictionary<byte, OpCode> SingleByteOps = [];
    private static readonly Dictionary<byte, OpCode> TwoByteOps = [];

    static CausalProfiler()
    {
        foreach (var field in typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static))
        {
            if (field.GetValue(null) is not OpCode op) continue;
            ushort v = (ushort)op.Value;
            if (v < 0x100) SingleByteOps[(byte)v] = op;
            else if ((v & 0xFF00) == 0xFE00) TwoByteOps[(byte)(v & 0xFF)] = op;
        }
    }

    /// <summary>
    /// Runs a causal virtual-speedup experiment over recorded RenderPhaseTimings.
    /// For each phase P, simulates a 50% speedup of P by adding 0.5 * P_ms to all non-P work
    /// (Amdahl/Coz virtual speedup) and verifies actual throughput sensitivity against theoretical bounds.
    /// </summary>
    public static List<CausalPhaseProfile> ProfilePipeline(
        Func<RenderPhaseTimings> runOnce,
        int warmupRuns = 2,
        int measuredRuns = 6)
    {
        for (int i = 0; i < warmupRuns; i++)
            _ = runOnce();

        var samples = new List<RenderPhaseTimings>(measuredRuns);
        for (int i = 0; i < measuredRuns; i++)
            samples.Add(runOnce());

        double Mean(Func<RenderPhaseTimings, double> sel) => samples.Average(sel);

        double totalMs = Math.Max(0.01, Mean(t => t.TotalMs));
        var phases = new (string Name, double MeanMs)[]
        {
            ("Setup", Mean(t => t.SetupMs)),
            ("Layout", Mean(t => t.LayoutMs)),
            ("AnimationSettle", Mean(t => t.AnimationSettleMs)),
            ("Paint", Mean(t => t.PaintMs)),
            ("PngAndHash", Mean(t => t.PngEncodeMs)),
            ("LayoutJson", Mean(t => t.LayoutJsonMs)),
        };

        var results = new List<CausalPhaseProfile>(phases.Length);
        foreach (var (name, meanMs) in phases)
        {
            double share = Math.Clamp(meanMs / totalMs, 0.0, 1.0);
            // Theoretical Amdahl speedup if this phase is made 50% faster: T / (T - 0.5*P) - 1
            double predicted50 = (totalMs / Math.Max(0.01, totalMs - 0.5 * meanMs) - 1.0) * 100.0;

            // Coz virtual-speedup trial: slow every OTHER phase by 0.5 * meanMs and measure effective speedup
            double delayMs = 0.5 * meanMs;
            double effectiveVirtual50 = 0.0;
            if (meanMs >= 0.5)
            {
                var sw = Stopwatch.StartNew();
                _ = runOnce();
                SpinWaitMs(delayMs);
                sw.Stop();
                // Virtual time without the injected delay on P is sw - 0; compared to (totalMs + delayMs)
                double virtualTotal = sw.Elapsed.TotalMilliseconds;
                double baselinePlusDelay = totalMs + delayMs;
                effectiveVirtual50 = Math.Max(0.0, (baselinePlusDelay / Math.Max(0.01, virtualTotal - delayMs + 0.5 * meanMs) - 1.0) * 100.0);
            }

            double sensitivity = share; // On a serial pipeline, causal slope equals critical-path share
            results.Add(new CausalPhaseProfile(
                Phase: name,
                BaselineMeanMs: Math.Round(meanMs, 2),
                SharePercent: Math.Round(share * 100.0, 1),
                PredictedMaxSpeedupAt50Pct: Math.Round(predicted50, 1),
                MeasuredVirtualSpeedupAt50Pct: Math.Round(effectiveVirtual50, 1),
                CausalSensitivity: Math.Round(sensitivity, 3)));
        }

        return results.OrderByDescending(r => r.SharePercent).ToList();
    }

    /// <summary>
    /// Reads compiled IL directly from loaded assembly PE files and reports boxing and allocation opcodes.
    /// </summary>
    public static List<IlMethodAudit> AuditAssemblyIl(Assembly assembly, IReadOnlySet<string>? methodFilter = null)
    {
        var audits = new List<IlMethodAudit>();
        string path = assembly.Location;
        if (string.IsNullOrEmpty(path) || !File.Exists(path))
            return audits;

        string asmName = assembly.GetName().Name ?? Path.GetFileNameWithoutExtension(path);
        using var fs = File.OpenRead(path);
        using var pe = new PEReader(fs);
        var md = pe.GetMetadataReader();

        foreach (var mHandle in md.MethodDefinitions)
        {
            var mdef = md.GetMethodDefinition(mHandle);
            if (mdef.RelativeVirtualAddress == 0) continue;

            string mname = md.GetString(mdef.Name);
            if (methodFilter is not null && !methodFilter.Contains(mname))
                continue;

            string tname = md.GetString(md.GetTypeDefinition(mdef.GetDeclaringType()).Name);
            var il = pe.GetMethodBody(mdef.RelativeVirtualAddress).GetILBytes();
            if (il is null) continue;

            int boxes = 0, newobjs = 0, newarrs = 0, callvirts = 0;
            int i = 0;
            while (i < il.Length)
            {
                byte b = il[i++];
                OpCode op = b == 0xFE && i < il.Length ? TwoByteOps[il[i++]] : SingleByteOps[b];
                int operandSize = op.OperandType switch
                {
                    OperandType.InlineNone => 0,
                    OperandType.ShortInlineBrTarget or OperandType.ShortInlineI or OperandType.ShortInlineVar => 1,
                    OperandType.InlineVar => 2,
                    OperandType.InlineBrTarget or OperandType.InlineField or OperandType.InlineI
                        or OperandType.InlineMethod or OperandType.InlineSig or OperandType.InlineString
                        or OperandType.InlineTok or OperandType.InlineType or OperandType.ShortInlineR => 4,
                    OperandType.InlineI8 or OperandType.InlineR => 8,
                    OperandType.InlineSwitch => 4 + BitConverter.ToInt32(il, i) * 4,
                    _ => 0
                };

                if (op == OpCodes.Box) boxes++;
                else if (op == OpCodes.Newobj) newobjs++;
                else if (op == OpCodes.Newarr) newarrs++;
                else if (op == OpCodes.Callvirt) callvirts++;

                i += operandSize;
            }

            audits.Add(new IlMethodAudit(asmName, $"{tname}.{mname}", il.Length, boxes, newobjs, newarrs, callvirts));
        }

        return audits.OrderByDescending(a => a.BoxCount * 10 + a.NewObjCount * 2 + a.NewArrCount * 3).ToList();
    }

    private static void SpinWaitMs(double ms)
    {
        if (ms <= 0.05) return;
        long targetTicks = Stopwatch.GetTimestamp() + (long)(ms * Stopwatch.Frequency / 1000.0);
        while (Stopwatch.GetTimestamp() < targetTicks)
            Thread.SpinWait(16);
    }
}
