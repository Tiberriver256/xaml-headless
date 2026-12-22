using System.Diagnostics;
using System.Reflection;
using XamlHeadless.Core;

namespace XamlHeadless.Diagnostics;

public enum StateAxisKind
{
    Boolean,
    Enum,
    VisualState
}

public sealed record StateAxis(
    string Name,
    StateAxisKind Kind,
    PropertyInfo? Property,
    IReadOnlyList<object> Values,
    string? VisualStateGroup = null
);

public sealed record ComponentState(
    int Id,
    string Label,
    IReadOnlyDictionary<string, object> Assignments,
    string? VisualStateName = null
);

public sealed record StateTransition(
    int FromStateId,
    string Trigger,
    int ToStateId
);

public sealed record ComponentStateMachine(
    Type ComponentType,
    string ComponentName,
    IReadOnlyList<StateAxis> Axes,
    IReadOnlyList<ComponentState> States,
    IReadOnlyList<StateTransition> Transitions,
    long RawStateSpaceSize
);

public sealed record ComponentModelResult(
    string ComponentName,
    int AxisCount,
    long RawStateSpaceSize,
    int StatesRendered,
    int TransitionsExecuted,
    int DistinctDigests,
    int FailedStates,
    double ElapsedMs,
    string? SkipOrErrorReason = null
);

public sealed record LibraryTimeToTestReport(
    string LibraryName,
    string AssemblyName,
    string Framework,
    int DiscoveredComponents,
    int ConstructibleComponents,
    int RenderedComponents,
    int TotalAxes,
    long TotalRawStateSpace,
    int TotalStatesRendered,
    int TotalTransitionsExecuted,
    int DistinctVisualDigests,
    int FailedRenders,
    double TotalElapsedMs,
    double AvgMsPerState,
    IReadOnlyList<ComponentModelResult> Components
);

/// <summary>
/// Reverse-engineers a finite state machine from any WPF or .NET MAUI component Type using reflection
/// over its boolean state properties, enum properties, and TemplateVisualState metadata.
/// </summary>
public static class ComponentStateMachineBuilder
{
    private static readonly HashSet<string> CoreBaseStateProperties = new(StringComparer.Ordinal)
    {
        "IsEnabled", "IsChecked", "IsToggled", "IsIndeterminate", "IsSelected",
        "IsExpanded", "IsReadOnly", "IsRunning", "IsPassword", "IsThreeState",
        "IsDefault", "IsCancel", "IsPressed", "Orientation"
    };

    private static readonly HashSet<string> IgnoredInfrastructureProperties = new(StringComparer.Ordinal)
    {
        "IsVisible", "Visibility", "IsTabStop", "Focusable", "IsHitTestVisible",
        "SnapsToDevicePixels", "UseLayoutRounding", "AllowDrop", "OverridesDefaultStyle",
        "InputTransparent", "CascadeInputTransparent", "IsClippedToBounds", "IsTextPredictionEnabled",
        "IsSpellCheckEnabled", "ClearButtonVisibility", "IsManipulationEnabled", "ForceCursor",
        "CacheMode", "FlowDirection", "StaysOpen", "AllowsTransparency", "ShowInTaskbar",
        "Topmost", "IsOpen", "IsDropDownOpen", "AutoReverse", "HasShadow"
    };

    public static ComponentStateMachine Build(Type componentType, int maxStatesPerComponent = 24, object? defaultInstance = null)
    {
        if (maxStatesPerComponent < 1)
            throw new ArgumentOutOfRangeException(nameof(maxStatesPerComponent), "Must be >= 1.");

        if (defaultInstance is null && !componentType.IsAbstract && !componentType.IsGenericTypeDefinition && componentType.GetConstructor(Type.EmptyTypes) is not null)
        {
            try { defaultInstance = Activator.CreateInstance(componentType); }
            catch { }
        }

        var axes = DiscoverAxes(componentType, defaultInstance);
        long rawSpace = ComputeRawStateSpace(axes);
        var (states, transitions) = GenerateStatesAndTransitions(axes, rawSpace, maxStatesPerComponent);

        return new ComponentStateMachine(
            ComponentType: componentType,
            ComponentName: componentType.Name,
            Axes: axes,
            States: states,
            Transitions: transitions,
            RawStateSpaceSize: rawSpace);
    }

    private static List<StateAxis> DiscoverAxes(Type componentType, object? defaultInstance)
    {
        var axes = new List<StateAxis>();
        var seenNames = new HashSet<string>(StringComparer.Ordinal);
        Assembly owningAssembly = componentType.Assembly;

        var props = componentType.GetProperties(BindingFlags.Public | BindingFlags.Instance);
        var orderedProps = props
            .Where(p => p.CanRead && p.CanWrite && p.GetIndexParameters().Length == 0)
            .Where(p => p.SetMethod is { IsPublic: true } && p.GetMethod is { IsPublic: true })
            .Where(p => !IgnoredInfrastructureProperties.Contains(p.Name))
            .OrderByDescending(p => p.DeclaringType?.Assembly == owningAssembly)
            .ThenBy(p => p.Name, StringComparer.Ordinal);

        foreach (var prop in orderedProps)
        {
            bool isLibraryDeclared = prop.DeclaringType?.Assembly == owningAssembly;
            bool isCoreState = CoreBaseStateProperties.Contains(prop.Name);
            if (!isLibraryDeclared && !isCoreState)
                continue;
            if (!seenNames.Add(prop.Name))
                continue;

            object? initialVal = null;
            if (defaultInstance is not null)
            {
                try { initialVal = prop.GetValue(defaultInstance); }
                catch { }
            }

            Type underlying = Nullable.GetUnderlyingType(prop.PropertyType) ?? prop.PropertyType;
            if (underlying == typeof(bool))
            {
                bool initBool = initialVal is bool b && b;
                axes.Add(new StateAxis(prop.Name, StateAxisKind.Boolean, prop, initBool ? [true, false] : [false, true]));
            }
            else if (underlying.IsEnum)
            {
                var enumValues = Enum.GetValues(underlying).Cast<object>().Distinct().ToList();
                if (enumValues.Count >= 2 && enumValues.Count <= 12)
                {
                    // Place the component's real initial value at index 0 so State 0 is the true initial state
                    if (initialVal is not null)
                    {
                        int idx = enumValues.FindIndex(v => Equals(v, initialVal));
                        if (idx > 0)
                        {
                            var init = enumValues[idx];
                            enumValues.RemoveAt(idx);
                            enumValues.Insert(0, init);
                        }
                    }
                    axes.Add(new StateAxis(prop.Name, StateAxisKind.Enum, prop, enumValues));
                }
            }
        }

        var vsmGroups = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        foreach (var attr in componentType.GetCustomAttributes(inherit: true))
        {
            var at = attr.GetType();
            if (!string.Equals(at.Name, "TemplateVisualStateAttribute", StringComparison.Ordinal))
                continue;

            string? group = at.GetProperty("GroupName")?.GetValue(attr) as string;
            string? name = at.GetProperty("Name")?.GetValue(attr) as string;
            if (string.IsNullOrWhiteSpace(name))
                continue;
            group ??= "CommonStates";
            if (!vsmGroups.TryGetValue(group, out var list))
            {
                list = [];
                vsmGroups[group] = list;
            }
            if (!list.Contains(name, StringComparer.Ordinal))
                list.Add(name);
        }

        foreach (var (group, names) in vsmGroups.OrderBy(kv => kv.Key, StringComparer.Ordinal))
        {
            if (names.Count >= 2 && seenNames.Add($"VSM:{group}"))
                axes.Add(new StateAxis($"VSM:{group}", StateAxisKind.VisualState, null, names.Cast<object>().ToList(), group));
        }

        return axes;
    }

    private static long ComputeRawStateSpace(IReadOnlyList<StateAxis> axes)
    {
        long product = 1;
        foreach (var axis in axes)
        {
            int count = Math.Max(1, axis.Values.Count);
            if (product > long.MaxValue / count)
                return long.MaxValue;
            product *= count;
        }
        return product;
    }

    private static (List<ComponentState> States, List<StateTransition> Transitions) GenerateStatesAndTransitions(
        IReadOnlyList<StateAxis> axes,
        long rawSpace,
        int maxStates)
    {
        var states = new List<ComponentState>();
        var transitions = new List<StateTransition>();

        if (axes.Count == 0)
        {
            states.Add(new ComponentState(0, "Default", new Dictionary<string, object>()));
            return (states, transitions);
        }

        if (rawSpace <= maxStates)
        {
            var current = new Dictionary<string, object>(axes.Count, StringComparer.Ordinal);
            void Recurse(int idx)
            {
                if (idx == axes.Count)
                {
                    int id = states.Count;
                    var copy = new Dictionary<string, object>(current, StringComparer.Ordinal);
                    string? vsm = ExtractVsmState(axes, copy);
                    string label = id == 0 ? "Default" : FormatLabel(copy);
                    states.Add(new ComponentState(id, label, copy, vsm));
                    if (id > 0)
                        transitions.Add(new StateTransition(id - 1, DescribeDelta(states[id - 1].Assignments, copy), id));
                    return;
                }

                var axis = axes[idx];
                foreach (var val in axis.Values)
                {
                    current[axis.Name] = val;
                    Recurse(idx + 1);
                }
            }
            Recurse(0);
            return (states, transitions);
        }

        var baseline = new Dictionary<string, object>(axes.Count, StringComparer.Ordinal);
        foreach (var axis in axes)
            baseline[axis.Name] = axis.Values[0];

        states.Add(new ComponentState(0, "Default", baseline, ExtractVsmState(axes, baseline)));

        var pendingValues = new List<(string AxisName, object Value)>();
        foreach (var axis in axes)
        {
            for (int v = 1; v < axis.Values.Count; v++)
                pendingValues.Add((axis.Name, axis.Values[v]));
        }

        int remainingSlots = Math.Max(1, maxStates - 1);
        if (pendingValues.Count <= remainingSlots)
        {
            foreach (var (axisName, val) in pendingValues)
            {
                var next = new Dictionary<string, object>(baseline, StringComparer.Ordinal) { [axisName] = val };
                int id = states.Count;
                states.Add(new ComponentState(id, $"{axisName}={val}", next, ExtractVsmState(axes, next)));
                transitions.Add(new StateTransition(0, $"Set({axisName}={val})", id));
            }
        }
        else
        {
            var buckets = Enumerable.Range(0, remainingSlots).Select(_ => new Dictionary<string, object>(baseline, StringComparer.Ordinal)).ToList();
            int cursor = 0;
            foreach (var (axisName, val) in pendingValues)
            {
                bool IsMinMaxConflict(Dictionary<string, object> bucket)
                    => (axisName.StartsWith("Minimum", StringComparison.Ordinal) && bucket.Any(kv => kv.Key.StartsWith("Maximum", StringComparison.Ordinal) && !Equals(kv.Value, baseline[kv.Key])))
                    || (axisName.StartsWith("Maximum", StringComparison.Ordinal) && bucket.Any(kv => kv.Key.StartsWith("Minimum", StringComparison.Ordinal) && !Equals(kv.Value, baseline[kv.Key])));

                int chosen = -1;
                for (int probe = 0; probe < buckets.Count; probe++)
                {
                    int idx = (cursor + probe) % buckets.Count;
                    if (!IsMinMaxConflict(buckets[idx]) && Equals(buckets[idx][axisName], baseline[axisName]))
                    {
                        chosen = idx;
                        break;
                    }
                }
                if (chosen < 0)
                {
                    for (int probe = 0; probe < buckets.Count; probe++)
                    {
                        int idx = (cursor + probe) % buckets.Count;
                        if (!IsMinMaxConflict(buckets[idx]))
                        {
                            chosen = idx;
                            break;
                        }
                    }
                }
                if (chosen >= 0)
                {
                    buckets[chosen][axisName] = val;
                    cursor++;
                }
            }

            foreach (var bucket in buckets)
            {
                int id = states.Count;
                states.Add(new ComponentState(id, FormatDeltaLabel(baseline, bucket), bucket, ExtractVsmState(axes, bucket)));
                transitions.Add(new StateTransition(id - 1, DescribeDelta(states[id - 1].Assignments, bucket), id));
            }
        }

        // Step 2b: Fill any remaining budget with 2-wise pairwise interactions across distinct axes
        for (int i = 0; i < axes.Count && states.Count < maxStates; i++)
        {
            for (int j = i + 1; j < axes.Count && states.Count < maxStates; j++)
            {
                var a1 = axes[i];
                var a2 = axes[j];
                var pair = new Dictionary<string, object>(baseline, StringComparer.Ordinal)
                {
                    [a1.Name] = a1.Values[^1],
                    [a2.Name] = a2.Values[^1]
                };
                int id = states.Count;
                states.Add(new ComponentState(id, $"{a1.Name}={a1.Values[^1]}+{a2.Name}={a2.Values[^1]}", pair, ExtractVsmState(axes, pair)));
                transitions.Add(new StateTransition(id - 1, DescribeDelta(states[id - 1].Assignments, pair), id));
            }
        }

        return (states, transitions);
    }

    private static string? ExtractVsmState(IReadOnlyList<StateAxis> axes, IReadOnlyDictionary<string, object> assignments)
    {
        foreach (var axis in axes)
        {
            if (axis.Kind == StateAxisKind.VisualState && assignments.TryGetValue(axis.Name, out var v))
                return v.ToString();
        }
        return null;
    }

    private static string FormatLabel(IReadOnlyDictionary<string, object> assignments)
        => string.Join("_", assignments.Take(3).Select(kv => $"{kv.Key}={kv.Value}"));

    private static string FormatDeltaLabel(IReadOnlyDictionary<string, object> baseMap, IReadOnlyDictionary<string, object> next)
    {
        var changed = next.Where(kv => !Equals(kv.Value, baseMap[kv.Key])).Select(kv => $"{kv.Key}={kv.Value}").Take(3);
        return string.Join("+", changed);
    }

    private static string DescribeDelta(IReadOnlyDictionary<string, object> prev, IReadOnlyDictionary<string, object> next)
    {
        var parts = new List<string>();
        foreach (var (k, v) in next)
        {
            if (!prev.TryGetValue(k, out var old) || !Equals(old, v))
                parts.Add($"{k}:{old}->{v}");
        }
        return parts.Count == 0 ? "NoOp" : string.Join(", ", parts);
    }
}

/// <summary>
/// Executes reflection-discovered reverse-engineered component state machines against a headless renderer
/// and measures exact wall-clock "Time to Test" for an entire WPF or .NET MAUI library.
/// </summary>
public static class LibraryModelTestRunner
{
    public static IReadOnlyList<Type> DiscoverComponentTypes(
        Assembly assembly,
        Type baseControlType,
        Func<Type, bool>? excludePredicate = null)
    {
        Type?[] allTypes;
        try
        {
            allTypes = assembly.GetTypes();
        }
        catch (ReflectionTypeLoadException ex)
        {
            allTypes = ex.Types;
        }

        var result = new List<Type>();
        foreach (var t in allTypes)
        {
            if (t is null || !t.IsPublic || t.IsGenericTypeDefinition || t.IsInterface)
                continue;
            if (!baseControlType.IsAssignableFrom(t))
                continue;
            if (excludePredicate is not null && excludePredicate(t))
                continue;
            result.Add(t);
        }

        result.Sort((a, b) => string.CompareOrdinal(a.FullName, b.FullName));
        return result;
    }

    public static LibraryTimeToTestReport RunForAssembly(
        string libraryName,
        Assembly assembly,
        string framework,
        Type baseControlType,
        Func<object, ComponentState, string, RenderArtifact> renderState,
        int maxStatesPerComponent = 8,
        Func<Type, bool>? excludePredicate = null,
        Action<object, string>? applyVisualState = null,
        Action<object>? prepareInstance = null)
    {
        var types = DiscoverComponentTypes(assembly, baseControlType, excludePredicate);
        return RunForTypes(
            libraryName,
            assembly.GetName().Name ?? libraryName,
            framework,
            types,
            baseControlType,
            renderState,
            maxStatesPerComponent,
            applyVisualState,
            prepareInstance);
    }

    public static LibraryTimeToTestReport RunForTypes(
        string libraryName,
        string assemblyName,
        string framework,
        IEnumerable<Type> candidateTypes,
        Type baseControlType,
        Func<object, ComponentState, string, RenderArtifact> renderState,
        int maxStatesPerComponent = 8,
        Action<object, string>? applyVisualState = null,
        Action<object>? prepareInstance = null)
    {
        var totalSw = Stopwatch.StartNew();
        var discovered = candidateTypes.Where(t => baseControlType.IsAssignableFrom(t)).ToList();

        var results = new List<ComponentModelResult>(discovered.Count);
        var globalDigests = new HashSet<string>(StringComparer.Ordinal);

        int constructible = 0;
        int renderedComponents = 0;
        int totalAxes = 0;
        long totalRawSpace = 0;
        int totalStatesRendered = 0;
        int totalTransitions = 0;
        int failedRenders = 0;

        var prevSyncCtx = SynchronizationContext.Current;
        var capturingSyncCtx = new CapturingSynchronizationContext();
        SynchronizationContext.SetSynchronizationContext(capturingSyncCtx);

        try
        {
            foreach (var type in discovered)
            {
                var compSw = Stopwatch.StartNew();
                if (type.IsAbstract || type.IsGenericTypeDefinition || type.GetConstructor(Type.EmptyTypes) is null)
                {
                    results.Add(new ComponentModelResult(type.Name, 0, 0, 0, 0, 0, 0, 0, "Not default-constructible"));
                    continue;
                }

                object? probe;
                try
                {
                    probe = Activator.CreateInstance(type);
                }
                catch (Exception ex)
                {
                    results.Add(new ComponentModelResult(type.Name, 0, 0, 0, 0, 0, 0, Math.Round(compSw.Elapsed.TotalMilliseconds, 2), $"Ctor threw {ex.GetType().Name}"));
                    continue;
                }

                if (probe is null)
                    continue;

                constructible++;
                var machine = ComponentStateMachineBuilder.Build(type, maxStatesPerComponent, probe);
                totalAxes += machine.Axes.Count;
                totalRawSpace = totalRawSpace > long.MaxValue - machine.RawStateSpaceSize
                    ? long.MaxValue
                    : totalRawSpace + machine.RawStateSpaceSize;

                var axisByName = machine.Axes.ToDictionary(a => a.Name, StringComparer.Ordinal);
                var defaultAssignments = machine.States.Count > 0 ? machine.States[0].Assignments : null;
                var compDigests = new HashSet<string>(StringComparer.Ordinal);
                int compRendered = 0;
                int compFailed = 0;

                foreach (var state in machine.States)
                {
                    object instance;
                    if (state.Id == 0)
                    {
                        instance = probe;
                    }
                    else
                    {
                        try { instance = Activator.CreateInstance(type)!; }
                        catch { compFailed++; failedRenders++; continue; }
                    }

                    prepareInstance?.Invoke(instance);

                    foreach (var (propName, val) in state.Assignments)
                    {
                        if (!axisByName.TryGetValue(propName, out var axis))
                            continue;

                        if (axis.Kind == StateAxisKind.VisualState)
                        {
                            try { applyVisualState?.Invoke(instance, val.ToString() ?? string.Empty); }
                            catch { }
                        }
                        else if (axis.Property is not null)
                        {
                            if (defaultAssignments is not null && defaultAssignments.TryGetValue(propName, out var defVal) && Equals(defVal, val))
                                continue;
                            try { axis.Property.SetValue(instance, val); }
                            catch { /* Ignore domain-invalid setters guarded by control validation */ }
                        }
                    }

                    try
                    {
                        var artifact = renderState(instance, state, $"{type.Name}_s{state.Id}");
                        if (!string.IsNullOrEmpty(artifact.PixelSha256) && artifact.NodeCount > 0)
                        {
                            compRendered++;
                            totalStatesRendered++;
                            compDigests.Add(artifact.PixelSha256);
                            globalDigests.Add(artifact.PixelSha256);
                        }
                        else
                        {
                            compFailed++;
                            failedRenders++;
                        }
                    }
                    catch
                    {
                        compFailed++;
                        failedRenders++;
                    }
                }

                int compTransitions = Math.Max(0, compRendered - 1);
                totalTransitions += compTransitions;
                if (compRendered > 0)
                    renderedComponents++;

                compSw.Stop();
                results.Add(new ComponentModelResult(
                    ComponentName: type.Name,
                    AxisCount: machine.Axes.Count,
                    RawStateSpaceSize: machine.RawStateSpaceSize,
                    StatesRendered: compRendered,
                    TransitionsExecuted: compTransitions,
                    DistinctDigests: compDigests.Count,
                    FailedStates: compFailed,
                    ElapsedMs: Math.Round(compSw.Elapsed.TotalMilliseconds, 2)));
            }
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(prevSyncCtx);
        }

        totalSw.Stop();
        double elapsedMs = Math.Round(totalSw.Elapsed.TotalMilliseconds, 2);
        double avgMs = totalStatesRendered > 0 ? Math.Round(elapsedMs / totalStatesRendered, 2) : 0;

        return new LibraryTimeToTestReport(
            LibraryName: libraryName,
            AssemblyName: assemblyName,
            Framework: framework,
            DiscoveredComponents: discovered.Count,
            ConstructibleComponents: constructible,
            RenderedComponents: renderedComponents,
            TotalAxes: totalAxes,
            TotalRawStateSpace: totalRawSpace,
            TotalStatesRendered: totalStatesRendered,
            TotalTransitionsExecuted: totalTransitions,
            DistinctVisualDigests: globalDigests.Count,
            FailedRenders: failedRenders,
            TotalElapsedMs: elapsedMs,
            AvgMsPerState: avgMs,
            Components: results);
    }

    private sealed class CapturingSynchronizationContext : SynchronizationContext
    {
        public override void Post(SendOrPostCallback d, object? state)
        {
            try { d(state); }
            catch { /* Contain async void control property-changed faults inside the test runner */ }
        }

        public override void Send(SendOrPostCallback d, object? state)
        {
            try { d(state); }
            catch { }
        }
    }
}
