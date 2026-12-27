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

public enum ModelOracleKind
{
    PropertyConformance,
    RoundTripVisualInvariance,
    Commutativity,
    SpecOracle,
    RuntimeFault
}

public sealed record ModelOracleViolation(
    ModelOracleKind Kind,
    string ComponentName,
    int StateId,
    string Transition,
    string Message
);

public sealed record ModelTestOptions(
    int MaxStatesPerComponent = 12,
    bool TryEveryInputInEveryState = false,
    bool CheckPropertyConformance = true,
    bool CheckRoundTripVisualInvariance = true,
    int MaxRoundTripChecksPerComponent = 3,
    bool CheckCommutativity = true,
    int MaxCommutativityPairsPerComponent = 2,
    Func<object, ComponentState, RenderArtifact, IReadOnlyList<string>>? SpecOracle = null,
    int MaxTransitionsPerComponent = int.MaxValue,
    bool IncludeSyntheticInteractions = false
)
{
    public static ModelTestOptions Exhaustive(
        Func<object, ComponentState, RenderArtifact, IReadOnlyList<string>>? specOracle = null)
        => new(
            MaxStatesPerComponent: int.MaxValue,
            TryEveryInputInEveryState: true,
            CheckPropertyConformance: true,
            CheckRoundTripVisualInvariance: true,
            MaxRoundTripChecksPerComponent: int.MaxValue,
            CheckCommutativity: true,
            MaxCommutativityPairsPerComponent: int.MaxValue,
            SpecOracle: specOracle,
            MaxTransitionsPerComponent: int.MaxValue,
            IncludeSyntheticInteractions: false);
}

public sealed record StateAxis(
    string Name,
    StateAxisKind Kind,
    PropertyInfo? Property,
    IReadOnlyList<object?> Values,
    string? VisualStateGroup = null
);

public sealed record ComponentState(
    int Id,
    string Label,
    IReadOnlyDictionary<string, object?> Assignments,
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
    long RawStateSpaceSize,
    bool IsExhaustive = false,
    int TotalPossibleEdges = 0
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
    string? SkipOrErrorReason = null,
    bool IsExhaustive = false,
    int LiveInstanceTransitions = 0,
    int PropertyChecksPassed = 0,
    int PropertyChecksTotal = 0,
    int RoundTripChecksPassed = 0,
    int RoundTripChecksTotal = 0,
    int CommutativityChecksPassed = 0,
    int CommutativityChecksTotal = 0,
    IReadOnlyList<ModelOracleViolation>? Violations = null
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
    IReadOnlyList<ComponentModelResult> Components,
    int ExhaustiveComponents = 0,
    int BoundedComponents = 0,
    int LiveInstanceTransitions = 0,
    int OracleChecksPassed = 0,
    int OracleChecksTotal = 0,
    int OracleViolationCount = 0,
    IReadOnlyList<ModelOracleViolation>? Violations = null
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

    public static ComponentStateMachine Build(
        Type componentType,
        int maxStatesPerComponent = 24,
        object? defaultInstance = null,
        bool tryEveryInputInEveryState = false)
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
        var (states, transitions) = GenerateStatesAndTransitions(axes, rawSpace, maxStatesPerComponent, tryEveryInputInEveryState);
        bool isExhaustive = states.Count == rawSpace;
        int totalEdges = ComputeTotalPossibleEdges(axes, states.Count);

        return new ComponentStateMachine(
            ComponentType: componentType,
            ComponentName: componentType.Name,
            Axes: axes,
            States: states,
            Transitions: transitions,
            RawStateSpaceSize: rawSpace,
            IsExhaustive: isExhaustive,
            TotalPossibleEdges: totalEdges);
    }

    internal static bool IsMinMaxPair(string axisA, string axisB)
        => (axisA.StartsWith("Minimum", StringComparison.Ordinal) && axisB.StartsWith("Maximum", StringComparison.Ordinal))
        || (axisA.StartsWith("Maximum", StringComparison.Ordinal) && axisB.StartsWith("Minimum", StringComparison.Ordinal));

    private static int ComputeTotalPossibleEdges(IReadOnlyList<StateAxis> axes, int stateCount)
    {
        if (axes.Count == 0 || stateCount <= 0)
            return 0;

        long inputsPerState = 0;
        foreach (var axis in axes)
            inputsPerState += Math.Max(0, axis.Values.Count - 1);

        long total = inputsPerState * stateCount;
        return total > int.MaxValue ? int.MaxValue : (int)total;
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
            if (IsReadOnlyDependencyProperty(componentType, prop))
                continue;
            if (!seenNames.Add(prop.Name))
                continue;

            object? initialVal = null;
            if (defaultInstance is not null)
            {
                try { initialVal = prop.GetValue(defaultInstance); }
                catch { }
            }

            Type? nullableUnderlying = Nullable.GetUnderlyingType(prop.PropertyType);
            bool isNullable = nullableUnderlying is not null;
            Type underlying = nullableUnderlying ?? prop.PropertyType;

            if (underlying == typeof(bool))
            {
                if (isNullable && initialVal is null)
                {
                    axes.Add(new StateAxis(prop.Name, StateAxisKind.Boolean, prop, [null, true, false]));
                }
                else
                {
                    bool initBool = initialVal is bool b && b;
                    axes.Add(new StateAxis(prop.Name, StateAxisKind.Boolean, prop, initBool ? [true, false] : [false, true]));
                }
            }
            else if (underlying.IsEnum)
            {
                var enumValues = Enum.GetValues(underlying).Cast<object?>().Distinct().ToList();
                if (enumValues.Count >= 2 && enumValues.Count <= 12)
                {
                    if (isNullable && initialVal is null)
                    {
                        enumValues.Insert(0, null);
                    }
                    else if (initialVal is not null)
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

        var activeVisualStates = CaptureActiveVisualStates(defaultInstance);
        foreach (var (group, names) in vsmGroups.OrderBy(kv => kv.Key, StringComparer.Ordinal))
        {
            if (names.Count >= 2 && seenNames.Add($"VSM:{group}"))
            {
                int initIdx = -1;
                if (activeVisualStates.TryGetValue(group, out var currentName))
                    initIdx = names.FindIndex(n => string.Equals(n, currentName, StringComparison.Ordinal));
                if (initIdx < 0)
                {
                    foreach (var canonical in CanonicalDefaultVisualStates)
                    {
                        initIdx = names.FindIndex(n => string.Equals(n, canonical, StringComparison.OrdinalIgnoreCase));
                        if (initIdx >= 0) break;
                    }
                }
                if (initIdx > 0)
                {
                    var initName = names[initIdx];
                    names.RemoveAt(initIdx);
                    names.Insert(0, initName);
                }
                axes.Add(new StateAxis($"VSM:{group}", StateAxisKind.VisualState, null, names.Cast<object?>().ToList(), group));
            }
        }

        return axes;
    }

    private static readonly string[] CanonicalDefaultVisualStates =
    [
        "Normal", "Default", "Inactive", "Closed", "Unchecked", "Collapsed", "Unfocused", "Valid"
    ];

    private static Dictionary<string, string> CaptureActiveVisualStates(object? instance)
    {
        var active = new Dictionary<string, string>(StringComparer.Ordinal);
        if (instance is null)
            return active;

        // Inspect WPF VisualStateManager.GetVisualStateGroups on the control and its template root child
        var vsmType = instance.GetType().Assembly.GetType("System.Windows.VisualStateManager")
            ?? Type.GetType("System.Windows.VisualStateManager, PresentationFramework");
        var getGroups = vsmType?.GetMethod("GetVisualStateGroups", BindingFlags.Public | BindingFlags.Static);
        if (getGroups is null)
            return active;

        void ScanElement(object? el)
        {
            if (el is null) return;
            try
            {
                if (getGroups.Invoke(null, [el]) is System.Collections.IEnumerable groups)
                {
                    foreach (var g in groups)
                    {
                        if (g is null) continue;
                        string? gName = g.GetType().GetProperty("Name")?.GetValue(g) as string;
                        object? curState = g.GetType().GetProperty("CurrentState")?.GetValue(g);
                        string? sName = curState?.GetType().GetProperty("Name")?.GetValue(curState) as string;
                        if (!string.IsNullOrEmpty(gName) && !string.IsNullOrEmpty(sName) && !active.ContainsKey(gName))
                            active[gName] = sName;
                    }
                }
            }
            catch { }
        }

        ScanElement(instance);

        // TemplateVisualState groups are normally attached to the first visual child (template root)
        var vthType = Type.GetType("System.Windows.Media.VisualTreeHelper, PresentationCore");
        var getCount = vthType?.GetMethod("GetChildrenCount", BindingFlags.Public | BindingFlags.Static);
        var getChild = vthType?.GetMethod("GetChild", BindingFlags.Public | BindingFlags.Static);
        if (getCount is not null && getChild is not null)
        {
            try
            {
                if (getCount.Invoke(null, [instance]) is int count && count > 0)
                    ScanElement(getChild.Invoke(null, [instance, 0]));
            }
            catch { }
        }

        return active;
    }

    private static bool IsReadOnlyDependencyProperty(Type componentType, PropertyInfo prop)
    {
        string dpFieldName = prop.Name + "Property";
        Type? cursor = prop.DeclaringType ?? componentType;
        while (cursor is not null)
        {
            var field = cursor.GetField(dpFieldName, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.DeclaredOnly);
            if (field is not null && string.Equals(field.FieldType.Name, "DependencyProperty", StringComparison.Ordinal))
            {
                try
                {
                    var dp = field.GetValue(null);
                    if (dp is not null && dp.GetType().GetProperty("ReadOnly")?.GetValue(dp) is true)
                        return true;
                }
                catch { }
                return false;
            }
            cursor = cursor.BaseType;
        }
        return false;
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
        int maxStates,
        bool tryEveryInputInEveryState)
    {
        var states = new List<ComponentState>();
        var transitions = new List<StateTransition>();

        if (axes.Count == 0)
        {
            states.Add(new ComponentState(0, "Default", new Dictionary<string, object?>()));
            return (states, transitions);
        }

        if (rawSpace <= maxStates)
        {
            var current = new Dictionary<string, object?>(axes.Count, StringComparer.Ordinal);
            void Recurse(int idx)
            {
                if (idx == axes.Count)
                {
                    int id = states.Count;
                    var copy = new Dictionary<string, object?>(current, StringComparer.Ordinal);
                    string? vsm = ExtractVsmState(axes, copy);
                    string label = id == 0 ? "Default" : FormatLabel(copy);
                    states.Add(new ComponentState(id, label, copy, vsm));
                    if (!tryEveryInputInEveryState && id > 0)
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

            if (tryEveryInputInEveryState)
            {
                AddAllSingleInputEdges(axes, states, transitions);
                transitions = OrderTransitionsForLiveWalk(states.Count, transitions);
            }

            return (states, transitions);
        }

        var baseline = new Dictionary<string, object?>(axes.Count, StringComparer.Ordinal);
        foreach (var axis in axes)
            baseline[axis.Name] = axis.Values[0];

        states.Add(new ComponentState(0, "Default", baseline, ExtractVsmState(axes, baseline)));

        var pendingValues = new List<(string AxisName, object? Value)>();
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
                var next = new Dictionary<string, object?>(baseline, StringComparer.Ordinal) { [axisName] = val };
                int id = states.Count;
                states.Add(new ComponentState(id, $"{axisName}={Fmt(val)}", next, ExtractVsmState(axes, next)));
                transitions.Add(new StateTransition(0, $"Set({axisName}={Fmt(val)})", id));
            }
        }
        else
        {
            var buckets = Enumerable.Range(0, remainingSlots).Select(_ => new Dictionary<string, object?>(baseline, StringComparer.Ordinal)).ToList();
            int cursor = 0;
            foreach (var (axisName, val) in pendingValues)
            {
                bool IsMinMaxConflict(Dictionary<string, object?> bucket)
                    => bucket.Any(kv => IsMinMaxPair(axisName, kv.Key) && !Equals(kv.Value, baseline[kv.Key]));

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

        // Fill remaining slots with 2-wise pairwise interactions across distinct non-conflicting axes
        for (int i = 0; i < axes.Count && states.Count < maxStates; i++)
        {
            for (int j = i + 1; j < axes.Count && states.Count < maxStates; j++)
            {
                var a1 = axes[i];
                var a2 = axes[j];
                if (IsMinMaxPair(a1.Name, a2.Name))
                    continue;
                var pair = new Dictionary<string, object?>(baseline, StringComparer.Ordinal)
                {
                    [a1.Name] = a1.Values[^1],
                    [a2.Name] = a2.Values[^1]
                };
                int id = states.Count;
                states.Add(new ComponentState(id, $"{a1.Name}={Fmt(a1.Values[^1])}+{a2.Name}={Fmt(a2.Values[^1])}", pair, ExtractVsmState(axes, pair)));
                transitions.Add(new StateTransition(id - 1, DescribeDelta(states[id - 1].Assignments, pair), id));
            }
        }

        if (tryEveryInputInEveryState)
        {
            AddAllSingleInputEdges(axes, states, transitions);
            transitions = OrderTransitionsForLiveWalk(states.Count, transitions);
        }

        return (states, transitions);
    }

    private static List<StateTransition> OrderTransitionsForLiveWalk(int stateCount, List<StateTransition> transitions)
    {
        if (transitions.Count <= 1)
            return transitions;

        var adj = new Queue<StateTransition>[stateCount];
        for (int i = 0; i < stateCount; i++)
            adj[i] = new Queue<StateTransition>();

        // Place spanning/new-state-visiting edges first so early prefixes cover all states
        var seenTargets = new HashSet<int> { 0 };
        var deferred = new List<StateTransition>();
        foreach (var tr in transitions)
        {
            if (seenTargets.Add(tr.ToStateId))
                adj[tr.FromStateId].Enqueue(tr);
            else
                deferred.Add(tr);
        }
        foreach (var tr in deferred)
            adj[tr.FromStateId].Enqueue(tr);

        var ordered = new List<StateTransition>(transitions.Count);
        var vertexStack = new Stack<int>();
        var edgeStack = new Stack<StateTransition>();

        void RunHierholzer(int start)
        {
            var local = new List<StateTransition>();
            vertexStack.Push(start);
            while (vertexStack.Count > 0)
            {
                int u = vertexStack.Peek();
                if (adj[u].Count > 0)
                {
                    var e = adj[u].Dequeue();
                    edgeStack.Push(e);
                    vertexStack.Push(e.ToStateId);
                }
                else
                {
                    vertexStack.Pop();
                    if (edgeStack.Count > 0)
                        local.Add(edgeStack.Pop());
                }
            }
            local.Reverse();
            ordered.AddRange(local);
        }

        RunHierholzer(0);
        for (int v = 0; v < stateCount; v++)
        {
            if (adj[v].Count > 0)
                RunHierholzer(v);
        }

        return ordered;
    }

    private static void AddAllSingleInputEdges(
        IReadOnlyList<StateAxis> axes,
        IReadOnlyList<ComponentState> states,
        List<StateTransition> transitions)
    {
        var keyToId = new Dictionary<string, int>(states.Count, StringComparer.Ordinal);
        foreach (var s in states)
            keyToId[BuildStateKey(axes, s.Assignments)] = s.Id;

        var existingEdges = new HashSet<(int, int)>();
        foreach (var t in transitions)
            existingEdges.Add((t.FromStateId, t.ToStateId));

        var scratch = new Dictionary<string, object?>(axes.Count, StringComparer.Ordinal);
        foreach (var from in states)
        {
            scratch.Clear();
            foreach (var kv in from.Assignments)
                scratch[kv.Key] = kv.Value;

            foreach (var axis in axes)
            {
                var oldVal = from.Assignments[axis.Name];
                foreach (var newVal in axis.Values)
                {
                    if (Equals(oldVal, newVal))
                        continue;

                    scratch[axis.Name] = newVal;
                    if (keyToId.TryGetValue(BuildStateKey(axes, scratch), out int targetId)
                        && existingEdges.Add((from.Id, targetId)))
                    {
                        transitions.Add(new StateTransition(from.Id, $"{axis.Name}:{Fmt(oldVal)}->{Fmt(newVal)}", targetId));
                    }
                }
                scratch[axis.Name] = oldVal;
            }
        }
    }

    private static string Fmt(object? value) => value?.ToString() ?? "null";

    private static string BuildStateKey(IReadOnlyList<StateAxis> axes, IReadOnlyDictionary<string, object?> assignments)
    {
        var parts = new string[axes.Count];
        for (int i = 0; i < axes.Count; i++)
            parts[i] = $"{axes[i].Name}={Fmt(assignments[axes[i].Name])}";
        return string.Join("|", parts);
    }

    private static string? ExtractVsmState(IReadOnlyList<StateAxis> axes, IReadOnlyDictionary<string, object?> assignments)
    {
        foreach (var axis in axes)
        {
            if (axis.Kind == StateAxisKind.VisualState && assignments.TryGetValue(axis.Name, out var v))
                return v?.ToString();
        }
        return null;
    }

    private static string FormatLabel(IReadOnlyDictionary<string, object?> assignments)
        => string.Join("_", assignments.Take(3).Select(kv => $"{kv.Key}={Fmt(kv.Value)}"));

    private static string FormatDeltaLabel(IReadOnlyDictionary<string, object?> baseMap, IReadOnlyDictionary<string, object?> next)
    {
        var changed = next.Where(kv => !Equals(kv.Value, baseMap[kv.Key])).Select(kv => $"{kv.Key}={Fmt(kv.Value)}").Take(3);
        return string.Join("+", changed);
    }

    private static string DescribeDelta(IReadOnlyDictionary<string, object?> prev, IReadOnlyDictionary<string, object?> next)
    {
        var parts = new List<string>();
        foreach (var (k, v) in next)
        {
            if (!prev.TryGetValue(k, out var old) || !Equals(old, v))
                parts.Add($"{k}:{Fmt(old)}->{Fmt(v)}");
        }
        return parts.Count == 0 ? "NoOp" : string.Join(", ", parts);
    }
}

/// <summary>
/// Executes reflection-discovered reverse-engineered component state machines against a headless renderer,
/// walking live stateful transitions and verifying PropertyConformance, RoundTripVisualInvariance,
/// Commutativity, and optional SpecOracle checks at every step.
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
        Action<object>? prepareInstance = null,
        ModelTestOptions? testOptions = null,
        Action<object, SyntheticInteractionKind>? applyInteraction = null)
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
            prepareInstance,
            testOptions,
            applyInteraction);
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
        Action<object>? prepareInstance = null,
        ModelTestOptions? testOptions = null,
        Action<object, SyntheticInteractionKind>? applyInteraction = null)
    {
        var opts = testOptions ?? new ModelTestOptions(MaxStatesPerComponent: maxStatesPerComponent);
        var totalSw = Stopwatch.StartNew();
        var discovered = candidateTypes.Where(t => baseControlType.IsAssignableFrom(t)).ToList();

        var results = new List<ComponentModelResult>(discovered.Count);
        var globalDigests = new HashSet<string>(StringComparer.Ordinal);
        var allViolations = new List<ModelOracleViolation>();

        int constructible = 0;
        int renderedComponents = 0;
        int exhaustiveComponents = 0;
        int boundedComponents = 0;
        int totalAxes = 0;
        long totalRawSpace = 0;
        int totalStatesRendered = 0;
        int totalTransitions = 0;
        int totalLiveTransitions = 0;
        int failedRenders = 0;
        int totalOraclePassed = 0;
        int totalOracleChecks = 0;

        var prevSyncCtx = SynchronizationContext.Current;
        var capturingSyncCtx = new CapturingSynchronizationContext();
        SynchronizationContext.SetSynchronizationContext(capturingSyncCtx);

        try
        {
            foreach (var type in discovered)
            {
                var compSw = Stopwatch.StartNew();
                if (!TryCreateInstance(type, out var probe, out var skipReason))
                {
                    results.Add(new ComponentModelResult(type.Name, 0, 0, 0, 0, 0, 0, Math.Round(compSw.Elapsed.TotalMilliseconds, 2), skipReason));
                    continue;
                }

                if (probe is null)
                    continue;

                if (HasInitialParent(probe))
                {
                    results.Add(new ComponentModelResult(type.Name, 0, 0, 0, 0, 0, 0, Math.Round(compSw.Elapsed.TotalMilliseconds, 2), "Self-hosted element (Parent already set by constructor)"));
                    continue;
                }

                constructible++;
                var compDigests = new HashSet<string>(StringComparer.Ordinal);
                var compViolations = new List<ModelOracleViolation>();
                var renderedStateIds = new HashSet<int>();
                int compFailed = 0;
                int compTransitions = 0;
                int compLiveTransitions = 0;
                int propPassed = 0, propTotal = 0;
                int rtPassed = 0, rtTotal = 0;
                int commPassed = 0, commTotal = 0;

                // Mount and render baseline s0 BEFORE reflecting initial property values so implicit WPF/MAUI
                // Style setters (e.g. WPF-UI Button.Appearance=Secondary) are reflected in State 0!
                var liveInstance = probe;
                prepareInstance?.Invoke(liveInstance);
                capturingSyncCtx.DrainFaults();

                string? baselineSha = null;
                RenderArtifact? art0 = null;
                var placeholder0 = new ComponentState(0, "Default", new Dictionary<string, object?>());
                if (TryRender(liveInstance, placeholder0, $"{type.Name}_s0", renderState, out var renderedArt0, out var initRenderErr))
                {
                    art0 = renderedArt0;
                    string sha0 = renderedArt0.PixelSha256!;
                    baselineSha = sha0;
                    renderedStateIds.Add(0);
                    compDigests.Add(sha0);
                    globalDigests.Add(sha0);
                }
                else
                {
                    compFailed++;
                    failedRenders++;
                    propTotal++;
                    compViolations.Add(new ModelOracleViolation(
                        ModelOracleKind.RuntimeFault,
                        type.Name,
                        0,
                        "Init(s0)",
                        initRenderErr ?? "Initial render failed"));
                }

                DrainAsyncFaults(capturingSyncCtx, type.Name, 0, "Init(s0)", compViolations, ref propTotal);

                var machine = ComponentStateMachineBuilder.Build(
                    type,
                    opts.MaxStatesPerComponent,
                    liveInstance,
                    opts.TryEveryInputInEveryState);

                if (machine.IsExhaustive) exhaustiveComponents++;
                else boundedComponents++;

                totalAxes += machine.Axes.Count;
                totalRawSpace = totalRawSpace > long.MaxValue - machine.RawStateSpaceSize
                    ? long.MaxValue
                    : totalRawSpace + machine.RawStateSpaceSize;

                var axisByName = machine.Axes.ToDictionary(a => a.Name, StringComparer.Ordinal);
                var state0 = machine.States[0];
                if (art0 is not null)
                    RunSpecOracle(opts.SpecOracle, liveInstance, state0, art0, type.Name, "Init(s0)", compViolations, ref propPassed, ref propTotal);

                int consecutiveRenderFaults = baselineSha is null ? 1 : 0;
                var liveAssignments = new Dictionary<string, object?>(state0.Assignments, StringComparer.Ordinal);
                var coveredEdges = new HashSet<(int, int)>();

                {
                    // Step 2: Round-trip visual invariance oracle (s0 -> sK -> s0) on the CLEAN baseline instance
                    // before the multi-transition walk can leave unrelated non-axis side effects on the instance.
                    // Record covered states and edges so Step 3 does not redundantly re-render the same transitions.
                    if (opts.CheckRoundTripVisualInvariance && baselineSha is not null && machine.States.Count > 1 && opts.MaxRoundTripChecksPerComponent > 0)
                    {
                        string currentBaselineSha = baselineSha;
                        var baselineDataProps = CaptureObservableDataProperties(liveInstance);
                        int checksRun = 0;
                        bool componentNonDeterministic = false;
                        for (int sIdx = 1; sIdx < machine.States.Count && checksRun < opts.MaxRoundTripChecksPerComponent && !componentNonDeterministic; sIdx++)
                        {
                            var target = machine.States[sIdx];
                            string toTrigger = $"RoundTripSeek(s{target.Id})";
                            var toApplied = ApplyStateDelta(liveInstance, axisByName, liveAssignments, target.Assignments, applyVisualState, type.Name, target.Id, toTrigger, compViolations, ref propTotal);
                            if (toApplied.Count > 0)
                            {
                                compLiveTransitions++;
                                totalLiveTransitions++;
                                if (TryRender(liveInstance, target, $"{type.Name}_rt_to_s{target.Id}", renderState, out var toArt, out _))
                                {
                                    renderedStateIds.Add(target.Id);
                                    compTransitions++;
                                    totalTransitions++;
                                    coveredEdges.Add((0, target.Id));
                                    string toSha = toArt.PixelSha256!;
                                    compDigests.Add(toSha);
                                    globalDigests.Add(toSha);
                                    if (opts.CheckPropertyConformance)
                                        VerifyPropertyConformance(liveInstance, type, type.Name, target, toTrigger, toApplied, compViolations, ref propPassed, ref propTotal);
                                    RunSpecOracle(opts.SpecOracle, liveInstance, target, toArt, type.Name, toTrigger, compViolations, ref propPassed, ref propTotal);
                                }
                            }

                            // Transition back to baseline s0 on the SAME live instance
                            string backTrigger = $"RoundTripReturn(s{target.Id}->s0)";
                            var backApplied = ApplyStateDelta(liveInstance, axisByName, liveAssignments, state0.Assignments, applyVisualState, type.Name, 0, backTrigger, compViolations, ref propTotal);
                            DrainAsyncFaults(capturingSyncCtx, type.Name, target.Id, $"RoundTrip(s0->{target.Label}->s0)", compViolations, ref propTotal);
                            compLiveTransitions++;
                            totalLiveTransitions++;

                            if (TryRender(liveInstance, state0, $"{type.Name}_rt_back_s{target.Id}", renderState, out var backArt, out _))
                            {
                                checksRun++;
                                compTransitions++;
                                totalTransitions++;
                                coveredEdges.Add((target.Id, 0));
                                if (opts.CheckPropertyConformance && backApplied.Count > 0)
                                    VerifyPropertyConformance(liveInstance, type, type.Name, state0, backTrigger, backApplied, compViolations, ref propPassed, ref propTotal);

                                if (string.Equals(backArt.PixelSha256, currentBaselineSha, StringComparison.Ordinal))
                                {
                                    rtTotal++;
                                    rtPassed++;
                                }
                                else
                                {
                                    // Guard A: if an axis property was coerced/stuck or a domain data property
                                    // (Value, Text, SelectedIndex, etc.) intentionally changed, logical state is not s0.
                                    bool stateRestored = AxesMatchAssignments(liveInstance, axisByName, state0.Assignments)
                                        && DataPropertiesMatch(liveInstance, baselineDataProps);
                                    if (!stateRestored)
                                    {
                                        currentBaselineSha = backArt.PixelSha256!;
                                        baselineDataProps = CaptureObservableDataProperties(liveInstance);
                                        continue;
                                    }

                                    // Guard B: verify visual determinism by re-rendering unchanged s0 once.
                                    // Random generators (Captcha), live clocks, and infinite repeating animations fail self-consistency.
                                    if (TryRender(liveInstance, state0, $"{type.Name}_rt_stab_s{target.Id}", renderState, out var stabArt, out _)
                                        && !string.Equals(stabArt.PixelSha256, backArt.PixelSha256, StringComparison.Ordinal))
                                    {
                                        currentBaselineSha = stabArt.PixelSha256!;
                                        componentNonDeterministic = true;
                                        continue;
                                    }

                                    rtTotal++;
                                    compViolations.Add(new ModelOracleViolation(
                                        ModelOracleKind.RoundTripVisualInvariance,
                                        type.Name,
                                        target.Id,
                                        $"RoundTrip(s0->{target.Label}->s0)",
                                        $"Pixel SHA-256 drifted after returning to baseline on live instance: expected {currentBaselineSha}, got {backArt.PixelSha256}"));
                                }
                            }
                        }
                    }

                    // Step 3: Walk planned transitions on the SAME live instance (respecting MaxTransitionsPerComponent).
                    // Skip exact duplicate edges already verified in Step 2 without shrinking the planned transition window.
                    int stepIdx = 0;
                    int plannedWalked = 0;
                    foreach (var tr in machine.Transitions)
                    {
                        if (plannedWalked >= opts.MaxTransitionsPerComponent)
                            break;
                        plannedWalked++;
                        if (coveredEdges.Contains((tr.FromStateId, tr.ToStateId)))
                            continue;
                        stepIdx++;
                        var fromState = machine.States[tr.FromStateId];
                        var toState = machine.States[tr.ToStateId];

                        // Move liveInstance to tr.FromStateId first if needed
                        ApplyStateDelta(liveInstance, axisByName, liveAssignments, fromState.Assignments, applyVisualState, type.Name, fromState.Id, $"Seek(s{fromState.Id})", compViolations, ref propTotal);
                        var appliedProps = ApplyStateDelta(liveInstance, axisByName, liveAssignments, toState.Assignments, applyVisualState, type.Name, toState.Id, tr.Trigger, compViolations, ref propTotal);
                        DrainAsyncFaults(capturingSyncCtx, type.Name, toState.Id, tr.Trigger, compViolations, ref propTotal);

                        compLiveTransitions++;
                        totalLiveTransitions++;

                        if (TryRender(liveInstance, toState, $"{type.Name}_t{stepIdx}_s{toState.Id}", renderState, out var art, out var renderErr))
                        {
                            consecutiveRenderFaults = 0;
                            string sha = art.PixelSha256!;
                            renderedStateIds.Add(toState.Id);
                            compTransitions++;
                            totalTransitions++;
                            compDigests.Add(sha);
                            globalDigests.Add(sha);

                            if (opts.CheckPropertyConformance)
                            {
                                VerifyPropertyConformance(liveInstance, type, type.Name, toState, tr.Trigger, appliedProps, compViolations, ref propPassed, ref propTotal);
                            }

                            RunSpecOracle(opts.SpecOracle, liveInstance, toState, art, type.Name, tr.Trigger, compViolations, ref propPassed, ref propTotal);
                            DrainAsyncFaults(capturingSyncCtx, type.Name, toState.Id, tr.Trigger, compViolations, ref propTotal);
                        }
                        else
                        {
                            consecutiveRenderFaults++;
                            compFailed++;
                            failedRenders++;
                            propTotal++;
                            compViolations.Add(new ModelOracleViolation(
                                ModelOracleKind.RuntimeFault,
                                type.Name,
                                toState.Id,
                                tr.Trigger,
                                renderErr ?? "Render failed"));
                            DrainAsyncFaults(capturingSyncCtx, type.Name, toState.Id, tr.Trigger, compViolations, ref propTotal);

                            if (baselineSha is null && consecutiveRenderFaults >= 3)
                                break;

                            // Recover a clean live instance only after a hard render exception
                            if (TryCreateInstance(type, out var recovered, out _) && recovered is not null)
                            {
                                liveInstance = recovered;
                                prepareInstance?.Invoke(liveInstance);
                                liveAssignments = new Dictionary<string, object?>(state0.Assignments, StringComparer.Ordinal);
                            }
                            else
                            {
                                break;
                            }
                        }
                    }
                    // Step 3b: Synthetic pointer/focus/keyboard interaction probe sequence on the live instance
                    if (opts.IncludeSyntheticInteractions && applyInteraction is not null && baselineSha is not null)
                    {
                        ApplyStateDelta(liveInstance, axisByName, liveAssignments, state0.Assignments, applyVisualState, type.Name, 0, "InteractionReset(s0)", compViolations, ref propTotal);
                        ReadOnlySpan<SyntheticInteractionKind> sequence =
                        [
                            SyntheticInteractionKind.PointerOver,
                            SyntheticInteractionKind.Pressed,
                            SyntheticInteractionKind.Focused,
                            SyntheticInteractionKind.KeyActivate,
                            SyntheticInteractionKind.Normal
                        ];

                        foreach (var interaction in sequence)
                        {
                            string trigger = $"Interact({interaction})";
                            try
                            {
                                applyInteraction(liveInstance, interaction);
                            }
                            catch (Exception ex)
                            {
                                propTotal++;
                                compViolations.Add(new ModelOracleViolation(
                                    ModelOracleKind.RuntimeFault,
                                    type.Name,
                                    0,
                                    trigger,
                                    $"Synthetic interaction '{interaction}' threw {ex.GetType().Name}: {ex.Message}"));
                                continue;
                            }

                            DrainAsyncFaults(capturingSyncCtx, type.Name, 0, trigger, compViolations, ref propTotal);
                            compLiveTransitions++;
                            totalLiveTransitions++;

                            if (TryRender(liveInstance, state0, $"{type.Name}_ix_{interaction}", renderState, out var ixArt, out var ixErr))
                            {
                                compTransitions++;
                                totalTransitions++;
                                compDigests.Add(ixArt.PixelSha256!);
                                globalDigests.Add(ixArt.PixelSha256!);
                                RunSpecOracle(opts.SpecOracle, liveInstance, state0, ixArt, type.Name, trigger, compViolations, ref propPassed, ref propTotal);
                            }
                            else
                            {
                                compFailed++;
                                failedRenders++;
                                propTotal++;
                                compViolations.Add(new ModelOracleViolation(
                                    ModelOracleKind.RuntimeFault,
                                    type.Name,
                                    0,
                                    trigger,
                                    ixErr ?? "Render failed after synthetic interaction"));
                            }
                        }
                    }
                }

                // Step 4: Commutativity oracle (Set A then Set B vs Set B then Set A)
                if (opts.CheckCommutativity && opts.MaxCommutativityPairsPerComponent > 0 && !(baselineSha is null && consecutiveRenderFaults >= 3))
                {
                    var propAxes = machine.Axes.Where(a => a.Property is not null && a.Values.Count >= 2).ToList();
                    int pairsRun = 0;
                    for (int i = 0; i < propAxes.Count && pairsRun < opts.MaxCommutativityPairsPerComponent; i++)
                    {
                        for (int j = i + 1; j < propAxes.Count && pairsRun < opts.MaxCommutativityPairsPerComponent; j++)
                        {
                            var axA = propAxes[i];
                            var axB = propAxes[j];
                            if (ComponentStateMachineBuilder.IsMinMaxPair(axA.Name, axB.Name))
                                continue;

                            if (!TryRunCommutativityPair(
                                    type, liveInstance, axisByName, liveAssignments, applyVisualState,
                                    axA, axB, state0,
                                    renderState, prepareInstance,
                                    out bool commMatch, out string? mismatchDetail))
                                continue;

                            DrainAsyncFaults(capturingSyncCtx, type.Name, -1, $"Commutativity({axA.Name},{axB.Name})", compViolations, ref propTotal);
                            pairsRun++;
                            commTotal++;
                            if (commMatch)
                            {
                                commPassed++;
                            }
                            else
                            {
                                compViolations.Add(new ModelOracleViolation(
                                    ModelOracleKind.Commutativity,
                                    type.Name,
                                    -1,
                                    $"({axA.Name} then {axB.Name}) vs ({axB.Name} then {axA.Name})",
                                    mismatchDetail ?? "Order-dependent state or visual divergence"));
                            }
                        }
                    }
                }

                int compStatesRendered = renderedStateIds.Count;
                totalStatesRendered += compStatesRendered;
                if (compStatesRendered > 0)
                    renderedComponents++;

                totalOraclePassed += propPassed + rtPassed + commPassed;
                totalOracleChecks += propTotal + rtTotal + commTotal;
                allViolations.AddRange(compViolations);

                compSw.Stop();
                results.Add(new ComponentModelResult(
                    ComponentName: type.Name,
                    AxisCount: machine.Axes.Count,
                    RawStateSpaceSize: machine.RawStateSpaceSize,
                    StatesRendered: compStatesRendered,
                    TransitionsExecuted: compTransitions,
                    DistinctDigests: compDigests.Count,
                    FailedStates: compFailed,
                    ElapsedMs: Math.Round(compSw.Elapsed.TotalMilliseconds, 2),
                    SkipOrErrorReason: null,
                    IsExhaustive: machine.IsExhaustive,
                    LiveInstanceTransitions: compLiveTransitions,
                    PropertyChecksPassed: propPassed,
                    PropertyChecksTotal: propTotal,
                    RoundTripChecksPassed: rtPassed,
                    RoundTripChecksTotal: rtTotal,
                    CommutativityChecksPassed: commPassed,
                    CommutativityChecksTotal: commTotal,
                    Violations: compViolations));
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
            Components: results,
            ExhaustiveComponents: exhaustiveComponents,
            BoundedComponents: boundedComponents,
            LiveInstanceTransitions: totalLiveTransitions,
            OracleChecksPassed: totalOraclePassed,
            OracleChecksTotal: totalOracleChecks,
            OracleViolationCount: allViolations.Count,
            Violations: allViolations);
    }

    private static readonly string[] ObservableDataPropertyNames =
    [
        "Value", "Text", "LowerValue", "UpperValue",
        "SelectedTime", "SelectedDate", "SelectedIndex", "SelectedItem", "SelectedValue",
        "DisplayDate", "DisplayTime", "CurrentTime", "IsOpen", "IsDialogOpen"
    ];

    private static bool HasInitialParent(object instance)
    {
        var prop = instance.GetType().GetProperty("Parent", BindingFlags.Public | BindingFlags.Instance);
        if (prop is { CanRead: true } && prop.GetIndexParameters().Length == 0)
        {
            try { return prop.GetValue(instance) is not null; }
            catch { }
        }
        return false;
    }

    private static Dictionary<string, object?> CaptureObservableDataProperties(object instance)
    {
        var snap = new Dictionary<string, object?>(StringComparer.Ordinal);
        var type = instance.GetType();
        foreach (var name in ObservableDataPropertyNames)
        {
            var prop = type.GetProperty(name, BindingFlags.Public | BindingFlags.Instance);
            if (prop is { CanRead: true } && prop.GetIndexParameters().Length == 0)
            {
                try { snap[name] = prop.GetValue(instance); }
                catch { }
            }
        }
        return snap;
    }

    private static bool DataPropertiesMatch(object instance, Dictionary<string, object?> baseline)
    {
        if (baseline.Count == 0)
            return true;
        var type = instance.GetType();
        foreach (var (name, expected) in baseline)
        {
            var prop = type.GetProperty(name, BindingFlags.Public | BindingFlags.Instance);
            if (prop is null) continue;
            try
            {
                if (!Equals(prop.GetValue(instance), expected))
                    return false;
            }
            catch { }
        }
        return true;
    }

    private static bool AxesMatchAssignments(
        object instance,
        IReadOnlyDictionary<string, StateAxis> axisByName,
        IReadOnlyDictionary<string, object?> target)
    {
        foreach (var (name, expected) in target)
        {
            if (!axisByName.TryGetValue(name, out var axis) || axis.Property is null)
                continue;
            try
            {
                if (!Equals(axis.Property.GetValue(instance), expected))
                    return false;
            }
            catch { return false; }
        }
        return true;
    }

    private static bool HasFrameworkCoercionCallback(Type componentType, PropertyInfo prop)
    {
        var field = componentType.GetField($"{prop.Name}Property", BindingFlags.Public | BindingFlags.Static | BindingFlags.FlattenHierarchy);
        var dpOrBp = field?.GetValue(null);
        if (dpOrBp is null)
            return false;

        string? typeName = dpOrBp.GetType().FullName;
        if (string.Equals(typeName, "System.Windows.DependencyProperty", StringComparison.Ordinal))
        {
            try
            {
                var getMeta = dpOrBp.GetType().GetMethod("GetMetadata", [typeof(Type)]);
                var meta = getMeta?.Invoke(dpOrBp, [componentType]);
                var coerceProp = meta?.GetType().GetProperty("CoerceValueCallback", BindingFlags.Public | BindingFlags.Instance);
                return coerceProp?.GetValue(meta) is not null;
            }
            catch { return false; }
        }

        if (string.Equals(typeName, "Microsoft.Maui.Controls.BindableProperty", StringComparison.Ordinal))
        {
            try
            {
                var coerceProp = dpOrBp.GetType().GetProperty("CoerceValue", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
                if (coerceProp is not null)
                    return coerceProp.GetValue(dpOrBp) is not null;
                var coerceField = dpOrBp.GetType().GetField("<CoerceValue>k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic);
                return coerceField?.GetValue(dpOrBp) is not null;
            }
            catch { return false; }
        }

        return false;
    }

    private static List<(StateAxis Axis, object? Expected)> ApplyStateDelta(
        object instance,
        IReadOnlyDictionary<string, StateAxis> axisByName,
        Dictionary<string, object?> liveAssignments,
        IReadOnlyDictionary<string, object?> target,
        Action<object, string>? applyVisualState,
        string componentName,
        int stateId,
        string trigger,
        List<ModelOracleViolation> violations,
        ref int oracleTotal)
    {
        var applied = new List<(StateAxis, object?)>();
        foreach (var (propName, val) in target)
        {
            if (liveAssignments.TryGetValue(propName, out var prevVal) && Equals(prevVal, val))
                continue;
            if (!axisByName.TryGetValue(propName, out var axis))
                continue;

            if (axis.Kind == StateAxisKind.VisualState)
            {
                try
                {
                    applyVisualState?.Invoke(instance, val?.ToString() ?? string.Empty);
                    liveAssignments[propName] = val;
                }
                catch (Exception ex)
                {
                    oracleTotal++;
                    violations.Add(new ModelOracleViolation(
                        ModelOracleKind.RuntimeFault,
                        componentName,
                        stateId,
                        trigger,
                        $"VisualState '{FmtVal(val)}' threw {ex.GetType().Name}: {ex.Message}"));
                }
            }
            else if (axis.Property is not null)
            {
                try
                {
                    axis.Property.SetValue(instance, val);
                    liveAssignments[propName] = val;
                    applied.Add((axis, val));
                }
                catch (Exception ex)
                {
                    var inner = ex is TargetInvocationException tie && tie.InnerException is not null ? tie.InnerException : ex;
                    oracleTotal++;
                    violations.Add(new ModelOracleViolation(
                        ModelOracleKind.RuntimeFault,
                        componentName,
                        stateId,
                        trigger,
                        $"Setter '{axis.Name}={FmtVal(val)}' threw {inner.GetType().Name}: {inner.Message}"));
                    try { liveAssignments[propName] = axis.Property.GetValue(instance); }
                    catch { }
                }
            }
        }
        return applied;
    }

    private static string FmtVal(object? value) => value?.ToString() ?? "null";

    private static void DrainAsyncFaults(
        CapturingSynchronizationContext syncCtx,
        string componentName,
        int stateId,
        string trigger,
        List<ModelOracleViolation> violations,
        ref int oracleTotal)
    {
        foreach (var ex in syncCtx.DrainFaults())
        {
            oracleTotal++;
            violations.Add(new ModelOracleViolation(
                ModelOracleKind.RuntimeFault,
                componentName,
                stateId,
                trigger,
                $"Uncaught async void {ex.GetType().Name}: {ex.Message}"));
        }
    }

    private static bool TryRender(
        object instance,
        ComponentState state,
        string sceneId,
        Func<object, ComponentState, string, RenderArtifact> renderState,
        out RenderArtifact artifact,
        out string? errorDetail)
    {
        try
        {
            artifact = renderState(instance, state, sceneId);
            if (!string.IsNullOrEmpty(artifact.PixelSha256) && artifact.NodeCount > 0)
            {
                errorDetail = null;
                return true;
            }
            errorDetail = $"Empty render output (NodeCount={artifact.NodeCount}, PixelSha256='{artifact.PixelSha256}')";
            return false;
        }
        catch (Exception ex)
        {
            artifact = default!;
            errorDetail = $"Render threw {ex.GetType().Name}: {ex.Message}";
            return false;
        }
    }

    private static void VerifyPropertyConformance(
        object liveInstance,
        Type componentType,
        string componentName,
        ComponentState state,
        string trigger,
        IReadOnlyList<(StateAxis Axis, object? Expected)> appliedProps,
        List<ModelOracleViolation> violations,
        ref int passed,
        ref int total)
    {
        foreach (var (axis, expected) in appliedProps)
        {
            if (axis.Property is null) continue;
            total++;
            object? actual;
            try { actual = axis.Property.GetValue(liveInstance); }
            catch (Exception ex)
            {
                violations.Add(new ModelOracleViolation(
                    ModelOracleKind.PropertyConformance,
                    componentName,
                    state.Id,
                    trigger,
                    $"Reading '{axis.Name}' threw {ex.GetType().Name}"));
                continue;
            }

            if (Equals(actual, expected) || HasFrameworkCoercionCallback(componentType, axis.Property))
            {
                passed++;
            }
            else
            {
                violations.Add(new ModelOracleViolation(
                    ModelOracleKind.PropertyConformance,
                    componentName,
                    state.Id,
                    trigger,
                    $"Property '{axis.Name}' expected '{FmtVal(expected)}' after setter succeeded, but read back '{FmtVal(actual)}'"));
            }
        }
    }

    private static void RunSpecOracle(
        Func<object, ComponentState, RenderArtifact, IReadOnlyList<string>>? specOracle,
        object instance,
        ComponentState state,
        RenderArtifact artifact,
        string componentName,
        string trigger,
        List<ModelOracleViolation> violations,
        ref int passed,
        ref int total)
    {
        if (specOracle is null) return;
        total++;
        var errors = specOracle(instance, state, artifact);
        if (errors is null || errors.Count == 0)
        {
            passed++;
            return;
        }
        foreach (var err in errors)
        {
            violations.Add(new ModelOracleViolation(
                ModelOracleKind.SpecOracle,
                componentName,
                state.Id,
                trigger,
                err));
        }
    }

    private static bool TryRunCommutativityPair(
        Type type,
        object liveInstance,
        IReadOnlyDictionary<string, StateAxis> axisByName,
        Dictionary<string, object?> liveAssignments,
        Action<object, string>? applyVisualState,
        StateAxis axA,
        StateAxis axB,
        ComponentState baseline,
        Func<object, ComponentState, string, RenderArtifact> renderState,
        Action<object>? prepareInstance,
        out bool match,
        out string? detail)
    {
        match = true;
        detail = null;

        var valA = axA.Values[1];
        var valB = axB.Values[1];
        var merged = new Dictionary<string, object?>(baseline.Assignments, StringComparer.Ordinal)
        {
            [axA.Name] = valA,
            [axB.Name] = valB
        };
        var statePair = new ComponentState(-1, $"{axA.Name}+{axB.Name}", merged);

        // Stage 1 (zero renders, ~0.02ms): verify pre-mount property commutativity on fresh instances
        // to catch order-dependent property setters without mounting.
        object? instAB = null;
        object? instBA = null;
        if (TryCreateInstance(type, out var freshAB, out _)
            && TryCreateInstance(type, out var freshBA, out _)
            && freshAB is not null && freshBA is not null)
        {
            prepareInstance?.Invoke(freshAB);
            prepareInstance?.Invoke(freshBA);
            try
            {
                axA.Property!.SetValue(freshAB, valA);
                axB.Property!.SetValue(freshAB, valB);

                axB.Property!.SetValue(freshBA, valB);
                axA.Property!.SetValue(freshBA, valA);

                object? preA1 = axA.Property.GetValue(freshAB);
                object? preB1 = axB.Property.GetValue(freshAB);
                object? preA2 = axA.Property.GetValue(freshBA);
                object? preB2 = axB.Property.GetValue(freshBA);

                if (!Equals(preA1, preA2) || !Equals(preB1, preB2))
                {
                    match = false;
                    detail = $"Property state diverged: AB=({axA.Name}:{FmtVal(preA1)},{axB.Name}:{FmtVal(preB1)}) vs BA=({axA.Name}:{FmtVal(preA2)},{axB.Name}:{FmtVal(preB2)})";
                    return true;
                }

                instAB = freshAB;
                instBA = freshBA;
            }
            catch
            {
                return false;
            }
        }
        else
        {
            return false;
        }

        // Stage 2 (warm renders, zero cold mounts): evaluate visual and post-render property commutativity
        // on the already-mounted liveInstance, reading properties AFTER each render pass completes.
        bool warmDiverged = false;
        var dummyViolations = new List<ModelOracleViolation>();
        int dummyTotal = 0;

        try
        {
            // Path 1 on warm liveInstance: reset to s0 -> Set A -> Set B -> render -> read post-render properties
            ApplyStateDelta(liveInstance, axisByName, liveAssignments, baseline.Assignments, applyVisualState, type.Name, 0, "CommResetAB", dummyViolations, ref dummyTotal);
            if (baseline.Assignments.TryGetValue(axA.Name, out var baseA1))
                axA.Property!.SetValue(liveInstance, baseA1);
            if (baseline.Assignments.TryGetValue(axB.Name, out var baseB1))
                axB.Property!.SetValue(liveInstance, baseB1);
            axA.Property!.SetValue(liveInstance, valA);
            liveAssignments[axA.Name] = valA;
            axB.Property!.SetValue(liveInstance, valB);
            liveAssignments[axB.Name] = valB;

            bool renderedAB = TryRender(liveInstance, statePair, $"{type.Name}_comm_warm_ab", renderState, out var warmArtAB, out _);
            object? warmA1 = axA.Property.GetValue(liveInstance);
            object? warmB1 = axB.Property.GetValue(liveInstance);
            liveAssignments[axA.Name] = warmA1;
            liveAssignments[axB.Name] = warmB1;

            // Path 2 on warm liveInstance: reset to s0 -> Set B -> Set A -> render -> read post-render properties
            ApplyStateDelta(liveInstance, axisByName, liveAssignments, baseline.Assignments, applyVisualState, type.Name, 0, "CommResetBA", dummyViolations, ref dummyTotal);
            if (baseline.Assignments.TryGetValue(axA.Name, out var baseA2))
                axA.Property!.SetValue(liveInstance, baseA2);
            if (baseline.Assignments.TryGetValue(axB.Name, out var baseB2))
                axB.Property!.SetValue(liveInstance, baseB2);
            axB.Property!.SetValue(liveInstance, valB);
            liveAssignments[axB.Name] = valB;
            axA.Property!.SetValue(liveInstance, valA);
            liveAssignments[axA.Name] = valA;

            bool renderedBA = TryRender(liveInstance, statePair, $"{type.Name}_comm_warm_ba", renderState, out var warmArtBA, out _);
            object? warmA2 = axA.Property.GetValue(liveInstance);
            object? warmB2 = axB.Property.GetValue(liveInstance);
            liveAssignments[axA.Name] = warmA2;
            liveAssignments[axB.Name] = warmB2;

            if (!renderedAB || !renderedBA
                || !Equals(warmA1, warmA2)
                || !Equals(warmB1, warmB2)
                || !string.Equals(warmArtAB.PixelSha256, warmArtBA.PixelSha256, StringComparison.Ordinal))
            {
                warmDiverged = true;
            }
        }
        catch
        {
            warmDiverged = true;
        }

        if (!warmDiverged)
            return true;

        // Stage 3 (rare fallback only on warm divergence): render the clean fresh instances from Stage 1
        // to separate genuine order-dependence from residual state on liveInstance.
        // Read instAB properties immediately while instAB is still mounted, BEFORE TryRender(instBA)
        // unmounts instAB from the shared host window (which fires Unloaded and closes popups/dropdowns).
        if (!TryRender(instAB, statePair, $"{type.Name}_comm_ab", renderState, out var artAB, out _))
            return false;

        object? readA1 = null, readB1 = null;
        try
        {
            readA1 = axA.Property!.GetValue(instAB);
            readB1 = axB.Property!.GetValue(instAB);
        }
        catch { }

        if (!TryRender(instBA, statePair, $"{type.Name}_comm_ba", renderState, out var artBA, out _))
            return false;

        object? readA2 = null, readB2 = null;
        try
        {
            readA2 = axA.Property!.GetValue(instBA);
            readB2 = axB.Property!.GetValue(instBA);
        }
        catch { }

        if (!Equals(readA1, readA2) || !Equals(readB1, readB2))
        {
            match = false;
            detail = $"Property state diverged: AB=({axA.Name}:{FmtVal(readA1)},{axB.Name}:{FmtVal(readB1)}) vs BA=({axA.Name}:{FmtVal(readA2)},{axB.Name}:{FmtVal(readB2)})";
            return true;
        }

        if (!string.Equals(artAB.PixelSha256, artBA.PixelSha256, StringComparison.Ordinal))
        {
            // Verify visual determinism before blaming property order (filters out random/infinite-animation controls)
            if (!TryRender(instBA, statePair, $"{type.Name}_comm_stab", renderState, out var artBA2, out _)
                || !string.Equals(artBA2.PixelSha256, artBA.PixelSha256, StringComparison.Ordinal))
                return false;

            match = false;
            detail = $"Pixel SHA-256 diverged: AB={artAB.PixelSha256} vs BA={artBA.PixelSha256}";
            return true;
        }

        return true;
    }

    internal static bool TryCreateInstance(Type type, out object? instance, out string? skipReason)
    {
        instance = null;
        skipReason = null;

        if (type.IsAbstract)
        {
            skipReason = "Abstract type";
            return false;
        }
        if (type.IsGenericTypeDefinition)
        {
            skipReason = "Open generic type";
            return false;
        }

        // 1. Prefer public parameterless constructor
        var defaultCtor = type.GetConstructor(Type.EmptyTypes);
        if (defaultCtor is not null)
        {
            try
            {
                instance = defaultCtor.Invoke(null);
                return instance is not null;
            }
            catch (Exception ex)
            {
                var inner = ex is TargetInvocationException tie && tie.InnerException is not null ? tie.InnerException : ex;
                skipReason = $"Ctor threw {inner.GetType().Name}";
                return false;
            }
        }

        // 2. Synthesize arguments for the simplest satisfiable public constructor
        var ctors = type.GetConstructors(BindingFlags.Public | BindingFlags.Instance)
            .OrderBy(c => c.GetParameters().Length)
            .ToArray();

        if (ctors.Length == 0)
        {
            skipReason = "No public constructor";
            return false;
        }

        string? lastError = null;
        foreach (var ctor in ctors)
        {
            var parms = ctor.GetParameters();
            var args = new object?[parms.Length];
            bool allSatisfied = true;
            for (int i = 0; i < parms.Length; i++)
            {
                if (!TrySynthesizeArgument(parms[i], depth: 0, out args[i]))
                {
                    allSatisfied = false;
                    break;
                }
            }
            if (!allSatisfied)
                continue;

            try
            {
                instance = ctor.Invoke(args);
                if (instance is not null)
                    return true;
            }
            catch (Exception ex)
            {
                var inner = ex is TargetInvocationException tie && tie.InnerException is not null ? tie.InnerException : ex;
                lastError = $"Ctor threw {inner.GetType().Name}";
            }
        }

        skipReason = lastError ?? "No synthesizable public constructor";
        return false;
    }

    private static bool TrySynthesizeArgument(ParameterInfo param, int depth, out object? value)
    {
        if (param.HasDefaultValue)
        {
            value = param.DefaultValue;
            return true;
        }

        var pt = param.ParameterType;
        if (pt == typeof(string)) { value = "Sample"; return true; }
        if (pt == typeof(bool)) { value = false; return true; }
        if (pt == typeof(int)) { value = 0; return true; }
        if (pt == typeof(double)) { value = 0.0; return true; }
        if (pt == typeof(float)) { value = 0f; return true; }
        if (pt == typeof(long)) { value = 0L; return true; }
        if (pt == typeof(decimal)) { value = 0m; return true; }
        if (pt == typeof(byte)) { value = (byte)0; return true; }
        if (pt.IsEnum)
        {
            var vals = Enum.GetValues(pt);
            value = vals.Length > 0 ? vals.GetValue(0) : Activator.CreateInstance(pt);
            return true;
        }
        if (Nullable.GetUnderlyingType(pt) is not null)
        {
            value = null;
            return true;
        }
        if (pt.IsArray)
        {
            value = Array.CreateInstance(pt.GetElementType()!, 0);
            return true;
        }
        if (pt.IsGenericType)
        {
            var gtd = pt.GetGenericTypeDefinition();
            if (gtd == typeof(IEnumerable<>) || gtd == typeof(IReadOnlyList<>) || gtd == typeof(IList<>) || gtd == typeof(ICollection<>) || gtd == typeof(List<>))
            {
                var elem = pt.GetGenericArguments()[0];
                value = Activator.CreateInstance(typeof(List<>).MakeGenericType(elem));
                return true;
            }
        }

        // Depth-limited construction of concrete parameterless dependencies (e.g. SnackbarPresenter, TreeView, UIElement)
        if (depth == 0 && !pt.IsAbstract && !pt.IsInterface && !pt.IsPointer && pt != typeof(nint) && pt != typeof(nuint))
        {
            var depCtor = pt.GetConstructor(Type.EmptyTypes);
            if (depCtor is not null)
            {
                try
                {
                    value = depCtor.Invoke(null);
                    return value is not null;
                }
                catch { }
            }
        }

        value = null;
        return false;
    }

    private sealed class CapturingSynchronizationContext : SynchronizationContext
    {
        private readonly System.Collections.Concurrent.ConcurrentQueue<Exception> _faults = new();

        public IReadOnlyList<Exception> DrainFaults()
        {
            if (_faults.IsEmpty)
                return [];
            var drained = new List<Exception>();
            while (_faults.TryDequeue(out var ex))
                drained.Add(ex);
            return drained;
        }

        public override void Post(SendOrPostCallback d, object? state)
        {
            try { d(state); }
            catch (Exception ex) { _faults.Enqueue(ex); }
        }

        public override void Send(SendOrPostCallback d, object? state)
        {
            try { d(state); }
            catch (Exception ex) { _faults.Enqueue(ex); }
        }
    }
}
