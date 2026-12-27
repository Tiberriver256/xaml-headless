using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;

namespace XamlHeadless.Wpf;

/// <summary>
/// Automatically wraps child-only WPF controls (such as TabItem, TreeViewItem, ListViewItem,
/// ListBoxItem, MenuItem, ToolBar, or library-specific *Item/*Tab controls) inside their matching
/// parent container so standalone headless rendering and stateful model-based testing succeed without
/// hardcoding any third-party library names.
/// </summary>
public static class WpfContainerHostHelper
{
    private static readonly ConditionalWeakTable<FrameworkElement, FrameworkElement> HostCache = new();

    public static bool TryGetCachedHost(FrameworkElement element, out FrameworkElement? host)
        => HostCache.TryGetValue(element, out host);

    public static FrameworkElement GetOrWrapHost(FrameworkElement element)
    {
        if (HostCache.TryGetValue(element, out var cached))
            return cached;

        FrameworkElement host = TryCreateHostContainer(element) ?? element;
        HostCache.AddOrUpdate(element, host);
        return host;
    }

    private static FrameworkElement? TryCreateHostContainer(FrameworkElement element)
    {
        // Never re-wrap an element that already has a logical parent
        if (element.Parent is not null)
            return null;

        var type = element.GetType();

        // 1. Check for a matching library-declared parent ItemsControl by naming convention (<Stem>Item / <Stem>Tab -> <Stem>)
        if (TryFindMatchingItemsControl(type, out var customContainerType))
        {
            var customHost = TryWrapInItemsControl(customContainerType!, element);
            if (customHost is not null)
                return customHost;
        }

        // 2. Fall back to standard WPF container hosts by base control type
        if (element is TreeViewItem)
            return WrapInItemsControl(new TreeView(), element);
        if (element is TabItem)
            return WrapInItemsControl(new TabControl(), element);
        if (element is ListViewItem)
            return WrapInItemsControl(new ListView(), element);
        if (element is ListBoxItem)
            return WrapInItemsControl(new ListBox(), element);
        if (element is ComboBoxItem)
            return WrapInItemsControl(new ComboBox(), element);
        if (element is MenuItem)
            return WrapInItemsControl(new Menu(), element);
        if (element is ToolBar toolBar)
        {
            var tray = new ToolBarTray
            {
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
            try
            {
                tray.ToolBars.Add(toolBar);
                return tray;
            }
            catch
            {
                return null;
            }
        }

        return null;
    }

    private static bool TryFindMatchingItemsControl(Type itemType, out Type? containerType)
    {
        containerType = null;
        string name = itemType.Name;
        string? stem = null;

        if (name.EndsWith("Item", StringComparison.Ordinal) && name.Length > 4)
            stem = name[..^4];
        else if (name.EndsWith("Tab", StringComparison.Ordinal) && name.Length > 3)
            stem = name[..^3];

        if (stem is null)
            return false;

        Type[] asmTypes;
        try { asmTypes = itemType.Assembly.GetExportedTypes(); }
        catch { return false; }

        foreach (var candidate in asmTypes)
        {
            if (candidate.IsAbstract || candidate.IsGenericTypeDefinition || candidate == itemType)
                continue;
            if (!typeof(ItemsControl).IsAssignableFrom(candidate))
                continue;
            if (candidate.GetConstructor(Type.EmptyTypes) is null)
                continue;
            if (string.Equals(candidate.Name, stem, StringComparison.Ordinal)
                || string.Equals(candidate.Name, stem + "Control", StringComparison.Ordinal))
            {
                containerType = candidate;
                return true;
            }
        }

        return false;
    }

    private static FrameworkElement? TryWrapInItemsControl(Type containerType, FrameworkElement child)
    {
        try
        {
            if (Activator.CreateInstance(containerType) is ItemsControl ic)
                return WrapInItemsControl(ic, child);
        }
        catch { }
        return null;
    }

    private static FrameworkElement? WrapInItemsControl(ItemsControl host, FrameworkElement child)
    {
        try
        {
            host.HorizontalAlignment = HorizontalAlignment.Center;
            host.VerticalAlignment = VerticalAlignment.Center;
            host.Items.Add(child);
            return host;
        }
        catch
        {
            return null;
        }
    }
}
