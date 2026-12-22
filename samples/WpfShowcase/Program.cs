using System.IO;
using System.Windows;
using System.Windows.Media;
using MaterialDesignColors;
using MaterialDesignThemes.Wpf;
using Wpf.Ui.Appearance;
using Wpf.Ui.Markup;
using XamlHeadless.Core;
using XamlHeadless.Wpf;

var outputDir = args.Length > 0
    ? Path.GetFullPath(args[0])
    : Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../../output/wpf"));

using var engine = new HeadlessWpfEngine();
var artifacts = new List<RenderArtifact>();

// =========================================================================
// 1. WPF-UI (https://github.com/lepoco/wpfui) - Microsoft Fluent 2 Design System
// =========================================================================
foreach (var theme in new[] { TargetTheme.Light, TargetTheme.Dark })
{
    Console.WriteLine($"[WPF] Rendering WPF-UI (lepoco/wpfui) [{theme}]...");
    var appTheme = theme == TargetTheme.Dark ? ApplicationTheme.Dark : ApplicationTheme.Light;
    var accent = Color.FromRgb(0x00, 0x78, 0xD4);
    var light1 = Color.FromRgb(0x4C, 0xC2, 0xFF);
    var light2 = Color.FromRgb(0x60, 0xCD, 0xFF);
    var dark1 = Color.FromRgb(0x00, 0x5A, 0x9E);
    var accentDict = new ResourceDictionary
    {
        ["SystemAccentColor"] = accent,
        ["SystemAccentColorPrimary"] = theme == TargetTheme.Dark ? light1 : accent,
        ["SystemAccentColorSecondary"] = theme == TargetTheme.Dark ? light2 : dark1,
        ["SystemAccentColorTertiary"] = dark1,
        ["SystemAccentColorBrush"] = new SolidColorBrush(accent),
        ["SystemAccentColorPrimaryBrush"] = new SolidColorBrush(theme == TargetTheme.Dark ? light1 : accent),
        ["SystemAccentColorSecondaryBrush"] = new SolidColorBrush(theme == TargetTheme.Dark ? light2 : dark1),
        ["SystemAccentColorTertiaryBrush"] = new SolidColorBrush(dark1),
    };
    engine.LoadResourceDictionaries([accentDict]);
    foreach (var key in accentDict.Keys)
        Application.Current.Resources[key] = accentDict[key];

    var themesDict = new ThemesDictionary { Theme = appTheme };
    var controlsDict = new ControlsDictionary();
    Application.Current.Resources.MergedDictionaries.Add(themesDict);
    Application.Current.Resources.MergedDictionaries.Add(controlsDict);
    ApplicationAccentColorManager.Apply(accent, appTheme);

    string wpfUiXaml = """
        <Grid xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
              xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
              xmlns:ui="http://schemas.lepo.co/wpfui/2022/xaml"
              Margin="32">
            <Grid.RowDefinitions>
                <RowDefinition Height="Auto"/>
                <RowDefinition Height="*"/>
            </Grid.RowDefinitions>

            <!-- Header -->
            <StackPanel Grid.Row="0" Margin="0,0,0,24">
                <TextBlock Text="WPF-UI (lepoco/wpfui)" FontSize="26" FontWeight="SemiBold"
                           Foreground="{DynamicResource TextFillColorPrimaryBrush}"/>
                <TextBlock Text="Unmodified GitHub Fluent Design System rendered headlessly on Linux via WPF-NT"
                           FontSize="13" Margin="0,4,0,0"
                           Foreground="{DynamicResource TextFillColorSecondaryBrush}"/>
            </StackPanel>

            <!-- Component Grid -->
            <Grid Grid.Row="1">
                <Grid.ColumnDefinitions>
                    <ColumnDefinition Width="*"/>
                    <ColumnDefinition Width="20"/>
                    <ColumnDefinition Width="*"/>
                </Grid.ColumnDefinitions>

                <!-- Left Card: Buttons, Badges, Toggles -->
                <ui:Card Grid.Column="0" VerticalAlignment="Top" Padding="20">
                    <StackPanel>
                        <TextBlock Text="Actions &amp; Status" FontSize="16" FontWeight="SemiBold" Margin="0,0,0,14"
                                   Foreground="{DynamicResource TextFillColorPrimaryBrush}"/>

                        <WrapPanel Margin="0,0,0,16">
                            <ui:Button Content="Primary Action" Appearance="Primary" Margin="0,0,8,8"/>
                            <ui:Button Content="Secondary" Appearance="Secondary" Margin="0,0,8,8"/>
                            <ui:Button Content="Success" Appearance="Success" Margin="0,0,8,8"/>
                            <ui:Button Content="Caution" Appearance="Caution" Margin="0,0,8,8"/>
                            <ui:Button Content="Danger" Appearance="Danger" Margin="0,0,8,8"/>
                            <ui:Button Content="Disabled" IsEnabled="False" Margin="0,0,8,8"/>
                        </WrapPanel>

                        <TextBlock Text="Badges" FontSize="13" FontWeight="Medium" Margin="0,4,0,8"
                                   Foreground="{DynamicResource TextFillColorSecondaryBrush}"/>
                        <StackPanel Orientation="Horizontal" Margin="0,0,0,16">
                            <ui:Badge Appearance="Primary" Margin="0,0,8,0"><TextBlock Text="Fluent 2"/></ui:Badge>
                            <ui:Badge Appearance="Success" Margin="0,0,8,0"><TextBlock Text="Verified"/></ui:Badge>
                            <ui:Badge Appearance="Caution" Margin="0,0,8,0"><TextBlock Text="Preview"/></ui:Badge>
                            <ui:Badge Appearance="Danger"><TextBlock Text="Alert"/></ui:Badge>
                        </StackPanel>

                        <TextBlock Text="Selection Controls" FontSize="13" FontWeight="Medium" Margin="0,4,0,8"
                                   Foreground="{DynamicResource TextFillColorSecondaryBrush}"/>
                        <StackPanel Orientation="Horizontal" Margin="0,0,0,12">
                            <ui:ToggleSwitch Content="Auto-Sync" IsChecked="True" Margin="0,0,16,0"/>
                            <ui:ToggleSwitch Content="Telemetry" IsChecked="False"/>
                        </StackPanel>
                        <StackPanel Orientation="Horizontal" Margin="0,0,0,14">
                            <CheckBox Content="Include Tokens" IsChecked="True" Margin="0,0,16,0"/>
                            <CheckBox Content="Emit Dark Theme" IsChecked="True"/>
                        </StackPanel>

                        <Slider Minimum="0" Maximum="100" Value="68" Margin="0,4,0,12"/>
                        <ProgressBar Minimum="0" Maximum="100" Value="74" Height="6"/>
                    </StackPanel>
                </ui:Card>

                <!-- Right Card: Form Inputs & InfoBar -->
                <ui:Card Grid.Column="2" VerticalAlignment="Top" Padding="20">
                    <StackPanel>
                        <TextBlock Text="Inputs &amp; Feedback" FontSize="16" FontWeight="SemiBold" Margin="0,0,0,14"
                                   Foreground="{DynamicResource TextFillColorPrimaryBrush}"/>

                        <TextBlock Text="Design System Name" FontSize="12" Margin="0,0,0,6"
                                   Foreground="{DynamicResource TextFillColorSecondaryBrush}"/>
                        <ui:TextBox Text="Acme Design Tokens v2" Margin="0,0,0,14"/>

                        <TextBlock Text="Target Platform" FontSize="12" Margin="0,0,0,6"
                                   Foreground="{DynamicResource TextFillColorSecondaryBrush}"/>
                        <ComboBox SelectedIndex="0" Margin="0,0,0,14">
                            <ComboBoxItem Content="WPF (.NET 10)"/>
                            <ComboBoxItem Content=".NET MAUI (Win/Android/iOS)"/>
                        </ComboBox>

                        <ui:InfoBar Title="Headless Render Ready"
                                    Message="Visual tree measured, arranged, and rasterized without a display server."
                                    Severity="Success"
                                    IsOpen="True"
                                    IsClosable="False"
                                    Margin="0,4,0,12"/>

                        <ui:InfoBar Title="Differential Oracle"
                                    Message="Layout JSON exported alongside PNG for automated Figma comparison."
                                    Severity="Informational"
                                    IsOpen="True"
                                    IsClosable="False"/>
                    </StackPanel>
                </ui:Card>
            </Grid>
        </Grid>
        """;

    var root = (FrameworkElement)engine.ParseXaml(wpfUiXaml);
    var opts = new HeadlessRenderOptions(
        Width: 1040,
        Height: 620,
        DpiScale: 1.5,
        Theme: theme,
        Profile: PlatformProfileKind.WpfWindows,
        BackgroundHex: theme == TargetTheme.Dark ? "#202020" : "#F3F3F3"
    );

    var artifact = engine.RenderElement("wpfui", "fluent_showcase", root, opts, outputDir);
    artifacts.Add(artifact);
    Console.WriteLine($"  -> {artifact.PngPath} ({artifact.PixelWidth}x{artifact.PixelHeight}, {artifact.NodeCount} nodes, {artifact.RenderTimeMs}ms)");
}

// =========================================================================
// 2. MaterialDesignInXAML (https://github.com/MaterialDesignInXAML/MaterialDesignInXamlToolkit)
// =========================================================================
foreach (var theme in new[] { TargetTheme.Light, TargetTheme.Dark })
{
    Console.WriteLine($"[WPF] Rendering MaterialDesignInXAML [{theme}]...");
    var bundledTheme = new BundledTheme
    {
        BaseTheme = theme == TargetTheme.Dark ? BaseTheme.Dark : BaseTheme.Light,
        PrimaryColor = PrimaryColor.DeepPurple,
        SecondaryColor = SecondaryColor.Lime
    };
    var mdDefaults = new ResourceDictionary
    {
        Source = new Uri("pack://application:,,,/MaterialDesignThemes.Wpf;component/Themes/MaterialDesign2.Defaults.xaml")
    };
    engine.LoadResourceDictionaries([bundledTheme, mdDefaults]);

    string mdXaml = """
        <Grid xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
              xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
              xmlns:materialDesign="http://materialdesigninxaml.net/winfx/xaml/themes"
              Margin="32"
              TextElement.Foreground="{DynamicResource MaterialDesign.Brush.Foreground}">
            <Grid.RowDefinitions>
                <RowDefinition Height="Auto"/>
                <RowDefinition Height="*"/>
            </Grid.RowDefinitions>

            <!-- Top Material ColorZone Header -->
            <materialDesign:ColorZone Grid.Row="0" Mode="PrimaryMid" Padding="20,16" CornerRadius="8" Margin="0,0,0,22">
                <StackPanel>
                    <TextBlock Text="MaterialDesignInXAML Toolkit" FontSize="24" FontWeight="Medium"/>
                    <TextBlock Text="Unmodified MaterialDesignThemes.Wpf NuGet binary rendered headlessly on Linux"
                               FontSize="13" Opacity="0.88" Margin="0,4,0,0"/>
                </StackPanel>
            </materialDesign:ColorZone>

            <Grid Grid.Row="1">
                <Grid.ColumnDefinitions>
                    <ColumnDefinition Width="*"/>
                    <ColumnDefinition Width="20"/>
                    <ColumnDefinition Width="*"/>
                </Grid.ColumnDefinitions>

                <!-- Left Material Card -->
                <materialDesign:Card Grid.Column="0" Padding="20" UniformCornerRadius="10" VerticalAlignment="Top">
                    <StackPanel>
                        <TextBlock Text="Material Buttons &amp; Chips" FontSize="17" FontWeight="SemiBold" Margin="0,0,0,14"/>

                        <WrapPanel Margin="0,0,0,14">
                            <Button Style="{StaticResource MaterialDesignRaisedButton}" Content="RAISED PRIMARY" Margin="0,0,10,10"/>
                            <Button Style="{StaticResource MaterialDesignRaisedSecondaryButton}" Content="SECONDARY" Margin="0,0,10,10"/>
                            <Button Style="{StaticResource MaterialDesignOutlinedButton}" Content="OUTLINED" Margin="0,0,10,10"/>
                            <Button Style="{StaticResource MaterialDesignFlatButton}" Content="FLAT ACTION" Margin="0,0,10,10"/>
                            <Button Style="{StaticResource MaterialDesignRaisedButton}" Content="DISABLED" IsEnabled="False" Margin="0,0,10,10"/>
                        </WrapPanel>

                        <TextBlock Text="Chips" FontSize="13" Opacity="0.7" Margin="0,4,0,8"/>
                        <WrapPanel Margin="0,0,0,16">
                            <materialDesign:Chip Content="Design Tokens" Margin="0,0,8,8"/>
                            <materialDesign:Chip Content="Headless WPF" IsDeletable="True" Margin="0,0,8,8"/>
                            <materialDesign:Chip Content="Linux x64" Margin="0,0,8,8"/>
                        </WrapPanel>

                        <TextBlock Text="Selection Controls" FontSize="13" Opacity="0.7" Margin="0,4,0,8"/>
                        <StackPanel Orientation="Horizontal" Margin="0,0,0,14">
                            <CheckBox Style="{StaticResource MaterialDesignCheckBox}" Content="Material Check" IsChecked="True" Margin="0,0,16,0"/>
                            <RadioButton Style="{StaticResource MaterialDesignRadioButton}" Content="Option A" IsChecked="True" Margin="0,0,12,0"/>
                            <RadioButton Style="{StaticResource MaterialDesignRadioButton}" Content="Option B"/>
                        </StackPanel>

                        <StackPanel Orientation="Horizontal" Margin="0,0,0,14">
                            <ToggleButton Style="{StaticResource MaterialDesignSwitchToggleButton}" IsChecked="True" Margin="0,0,12,0"/>
                            <TextBlock Text="Dark Mode Ready" VerticalAlignment="Center"/>
                        </StackPanel>

                        <ProgressBar Value="62" Height="6" Margin="0,4,0,0"/>
                    </StackPanel>
                </materialDesign:Card>

                <!-- Right Material Card -->
                <materialDesign:Card Grid.Column="2" Padding="20" UniformCornerRadius="10" VerticalAlignment="Top">
                    <StackPanel>
                        <TextBlock Text="Material Form Fields" FontSize="17" FontWeight="SemiBold" Margin="0,0,0,16"/>

                        <TextBox Style="{StaticResource MaterialDesignOutlinedTextBox}"
                                 materialDesign:HintAssist.Hint="Component Name"
                                 Text="PrimaryButton"
                                 Margin="0,0,0,18"/>

                        <TextBox Style="{StaticResource MaterialDesignFilledTextBox}"
                                 materialDesign:HintAssist.Hint="Figma Node ID"
                                 Text="142:8841"
                                 Margin="0,0,0,18"/>

                        <Slider Minimum="0" Maximum="100" Value="45" TickFrequency="10" Margin="0,8,0,18"/>

                        <Border Background="{DynamicResource MaterialDesign.Brush.Primary.Light}"
                                CornerRadius="8" Padding="14,10">
                            <TextBlock Text="Theme brushes, ControlTemplates, and elevation shadows resolved directly from MaterialDesignThemes.Wpf."
                                       TextWrapping="Wrap"
                                       Foreground="{DynamicResource MaterialDesign.Brush.Primary.Light.Foreground}"/>
                        </Border>
                    </StackPanel>
                </materialDesign:Card>
            </Grid>
        </Grid>
        """;

    var root = (FrameworkElement)engine.ParseXaml(mdXaml);
    var opts = new HeadlessRenderOptions(
        Width: 1040,
        Height: 620,
        DpiScale: 1.5,
        Theme: theme,
        Profile: PlatformProfileKind.WpfWindows,
        BackgroundHex: theme == TargetTheme.Dark ? "#121212" : "#FAFAFA"
    );

    var artifact = engine.RenderElement("materialdesigninxaml", "material_showcase", root, opts, outputDir);
    artifacts.Add(artifact);
    Console.WriteLine($"  -> {artifact.PngPath} ({artifact.PixelWidth}x{artifact.PixelHeight}, {artifact.NodeCount} nodes, {artifact.Timings?.TotalMs}ms, sha={artifact.PixelSha256})");
}

// =========================================================================
// 3. WPF-UI Expanded Data & Navigation (TabControl, ListView/GridView, Expander, TreeView, NumberBox, Rating)
// =========================================================================
{
    Console.WriteLine("[WPF] Rendering WPF-UI Expanded Data & Navigation [Light]...");
    var accent = Color.FromRgb(0x00, 0x78, 0xD4);
    var accentDict = new ResourceDictionary
    {
        ["SystemAccentColor"] = accent,
        ["SystemAccentColorPrimary"] = accent,
        ["SystemAccentColorSecondary"] = Color.FromRgb(0x00, 0x5A, 0x9E),
        ["SystemAccentColorTertiary"] = Color.FromRgb(0x00, 0x45, 0x78),
        ["SystemAccentColorBrush"] = new SolidColorBrush(accent),
        ["SystemAccentColorPrimaryBrush"] = new SolidColorBrush(accent),
        ["SystemAccentColorSecondaryBrush"] = new SolidColorBrush(Color.FromRgb(0x00, 0x5A, 0x9E)),
        ["SystemAccentColorTertiaryBrush"] = new SolidColorBrush(Color.FromRgb(0x00, 0x45, 0x78)),
    };
    engine.LoadResourceDictionaries([accentDict]);
    foreach (var key in accentDict.Keys)
        Application.Current.Resources[key] = accentDict[key];

    Application.Current.Resources.MergedDictionaries.Add(new ThemesDictionary { Theme = ApplicationTheme.Light });
    Application.Current.Resources.MergedDictionaries.Add(new ControlsDictionary());
    ApplicationAccentColorManager.Apply(accent, ApplicationTheme.Light);

    string wpfUiExpandedXaml = """
        <Grid xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
              xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
              xmlns:ui="http://schemas.lepo.co/wpfui/2022/xaml"
              Margin="28">
            <Grid.RowDefinitions>
                <RowDefinition Height="Auto"/>
                <RowDefinition Height="*"/>
            </Grid.RowDefinitions>

            <StackPanel Grid.Row="0" Margin="0,0,0,18">
                <TextBlock Text="WPF-UI — Navigation, Data &amp; Trees" FontSize="24" FontWeight="SemiBold"
                           Foreground="{DynamicResource TextFillColorPrimaryBrush}"/>
                <TextBlock Text="TabControl, ListView/GridView, TreeView, Expander, NumberBox &amp; RatingControl rendered headlessly"
                           FontSize="13" Margin="0,4,0,0"
                           Foreground="{DynamicResource TextFillColorSecondaryBrush}"/>
            </StackPanel>

            <Grid Grid.Row="1">
                <Grid.ColumnDefinitions>
                    <ColumnDefinition Width="1.15*"/>
                    <ColumnDefinition Width="18"/>
                    <ColumnDefinition Width="0.85*"/>
                </Grid.ColumnDefinitions>

                <ui:Card Grid.Column="0" VerticalAlignment="Top" Padding="18">
                    <StackPanel>
                        <TabControl SelectedIndex="0" Margin="0,0,0,14">
                            <TabItem Header="Design Tokens">
                                <StackPanel Margin="0,12,0,4">
                                    <ListView BorderThickness="1" BorderBrush="#E5E7EB" Height="175">
                                        <ListView.View>
                                            <GridView>
                                                <GridViewColumn Header="Token" Width="170" DisplayMemberBinding="{Binding Name}"/>
                                                <GridViewColumn Header="Value" Width="110" DisplayMemberBinding="{Binding Value}"/>
                                                <GridViewColumn Header="Target" Width="145" DisplayMemberBinding="{Binding Target}"/>
                                            </GridView>
                                        </ListView.View>
                                    </ListView>
                                </StackPanel>
                            </TabItem>
                            <TabItem Header="Typography"/>
                            <TabItem Header="Elevation"/>
                        </TabControl>

                        <Grid Margin="0,4,0,0">
                            <Grid.ColumnDefinitions>
                                <ColumnDefinition Width="*"/>
                                <ColumnDefinition Width="14"/>
                                <ColumnDefinition Width="*"/>
                            </Grid.ColumnDefinitions>
                            <StackPanel Grid.Column="0">
                                <TextBlock Text="Grid Scale (px)" FontSize="12" Margin="0,0,0,6"
                                           Foreground="{DynamicResource TextFillColorSecondaryBrush}"/>
                                <ui:NumberBox Value="8" Minimum="2" Maximum="32" SpinButtonPlacementMode="Inline"/>
                            </StackPanel>
                            <StackPanel Grid.Column="2">
                                <TextBlock Text="Quality Score" FontSize="12" Margin="0,0,0,6"
                                           Foreground="{DynamicResource TextFillColorSecondaryBrush}"/>
                                <ui:RatingControl Value="4.5" MaxRating="5" Margin="0,4,0,0"/>
                            </StackPanel>
                        </Grid>
                    </StackPanel>
                </ui:Card>

                <ui:Card Grid.Column="2" VerticalAlignment="Top" Padding="18">
                    <StackPanel>
                        <TextBlock Text="Component Hierarchy (TreeView)" FontSize="15" FontWeight="SemiBold" Margin="0,0,0,10"
                                   Foreground="{DynamicResource TextFillColorPrimaryBrush}"/>
                        <TreeView BorderThickness="1" BorderBrush="#E5E7EB" Padding="6" Margin="0,0,0,14">
                            <TreeViewItem Header="DesignSystem.Tokens" IsExpanded="True">
                                <TreeViewItem Header="Colors (Light / Dark)" IsExpanded="True">
                                    <TreeViewItem Header="Accent.Primary (#0078D4)"/>
                                    <TreeViewItem Header="Surface.Card (#FFFFFF)"/>
                                </TreeViewItem>
                                <TreeViewItem Header="Components">
                                    <TreeViewItem Header="Button.xaml"/>
                                </TreeViewItem>
                            </TreeViewItem>
                        </TreeView>

                        <Expander Header="Headless Verification Summary" IsExpanded="True">
                            <StackPanel Margin="4,8,4,4">
                                <TextBlock Text="All WPF ControlTemplates, DynamicResources, and measure/arrange passes execute natively via WPF-NT."
                                           TextWrapping="Wrap" FontSize="12"
                                           Foreground="{DynamicResource TextFillColorSecondaryBrush}"/>
                            </StackPanel>
                        </Expander>
                    </StackPanel>
                </ui:Card>
            </Grid>
        </Grid>
        """;

    var root = (FrameworkElement)engine.ParseXaml(wpfUiExpandedXaml);
    // Populate ListView items
    var listView = FindFirst<System.Windows.Controls.ListView>(root);
    if (listView is not null)
    {
        listView.ItemsSource = new[]
        {
            new { Name = "color.accent.primary", Value = "#0078D4", Target = "WPF + MAUI" },
            new { Name = "color.surface.card", Value = "#FFFFFF", Target = "WPF + MAUI" },
            new { Name = "radius.control.md", Value = "8px", Target = "WinUI / iOS" },
            new { Name = "elevation.level2", Value = "0 4 12", Target = "Material 3" }
        };
    }

    var opts = new HeadlessRenderOptions(
        Width: 1040,
        Height: 590,
        DpiScale: 1.5,
        Theme: TargetTheme.Light,
        Profile: PlatformProfileKind.WpfWindows,
        BackgroundHex: "#F3F3F3"
    );

    var artifact = engine.RenderElement("wpfui", "expanded_data_nav", root, opts, outputDir);
    artifacts.Add(artifact);
    Console.WriteLine($"  -> {artifact.PngPath} ({artifact.PixelWidth}x{artifact.PixelHeight}, {artifact.NodeCount} nodes, {artifact.Timings?.TotalMs}ms, sha={artifact.PixelSha256})");
}

// =========================================================================
// 4. MaterialDesignInXAML Expanded (Tabs, Expander, RatingBar, FABs, ComboBox, Data Table)
// =========================================================================
{
    Console.WriteLine("[WPF] Rendering MaterialDesignInXAML Expanded [Light]...");
    var bundledTheme = new BundledTheme
    {
        BaseTheme = BaseTheme.Light,
        PrimaryColor = PrimaryColor.Indigo,
        SecondaryColor = SecondaryColor.Pink
    };
    var mdDefaults = new ResourceDictionary
    {
        Source = new Uri("pack://application:,,,/MaterialDesignThemes.Wpf;component/Themes/MaterialDesign2.Defaults.xaml")
    };
    engine.LoadResourceDictionaries([bundledTheme, mdDefaults]);

    string mdExpandedXaml = """
        <Grid xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
              xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
              xmlns:materialDesign="http://materialdesigninxaml.net/winfx/xaml/themes"
              Margin="28"
              TextElement.Foreground="{DynamicResource MaterialDesign.Brush.Foreground}">
            <Grid.RowDefinitions>
                <RowDefinition Height="Auto"/>
                <RowDefinition Height="*"/>
            </Grid.RowDefinitions>

            <materialDesign:ColorZone Grid.Row="0" Mode="PrimaryMid" Padding="20,14" CornerRadius="8" Margin="0,0,0,18">
                <DockPanel>
                    <StackPanel DockPanel.Dock="Left">
                        <TextBlock Text="MaterialDesignInXAML — Expanded Components" FontSize="22" FontWeight="Medium"/>
                        <TextBlock Text="Tabs, FABs, Badged Actions, RatingBar, Expander, ComboBox &amp; Data List" FontSize="12" Opacity="0.88" Margin="0,3,0,0"/>
                    </StackPanel>
                    <StackPanel DockPanel.Dock="Right" Orientation="Horizontal" VerticalAlignment="Center" HorizontalAlignment="Right">
                        <Button Style="{StaticResource MaterialDesignFloatingActionMiniSecondaryButton}" ToolTip="Add" Margin="0,0,10,0">
                            <Path Data="M19,13H13V19H11V13H5V11H11V5H13V11H19V13Z" Fill="White" Width="16" Height="16" Stretch="Uniform"/>
                        </Button>
                        <Button Style="{StaticResource MaterialDesignFloatingActionMiniButton}" ToolTip="Check">
                            <Path Data="M9,16.17L4.83,12l-1.42,1.41L9,19 21,7l-1.41-1.41z" Fill="White" Width="16" Height="16" Stretch="Uniform"/>
                        </Button>
                    </StackPanel>
                </DockPanel>
            </materialDesign:ColorZone>

            <Grid Grid.Row="1">
                <Grid.ColumnDefinitions>
                    <ColumnDefinition Width="1.1*"/>
                    <ColumnDefinition Width="18"/>
                    <ColumnDefinition Width="0.9*"/>
                </Grid.ColumnDefinitions>

                <materialDesign:Card Grid.Column="0" Padding="18" UniformCornerRadius="10" VerticalAlignment="Top">
                    <StackPanel>
                        <TabControl Style="{StaticResource MaterialDesignTabControl}" SelectedIndex="0" Margin="0,0,0,14">
                            <TabItem Header="TOKENS">
                                <ListView BorderThickness="0" Height="208" Margin="0,8,0,0">
                                    <ListView.View>
                                        <GridView>
                                            <GridViewColumn Header="Name" Width="170" DisplayMemberBinding="{Binding Name}"/>
                                            <GridViewColumn Header="Hex" Width="95" DisplayMemberBinding="{Binding Value}"/>
                                            <GridViewColumn Header="Status" Width="120" DisplayMemberBinding="{Binding Target}"/>
                                        </GridView>
                                    </ListView.View>
                                </ListView>
                            </TabItem>
                            <TabItem Header="COMPONENTS"/>
                            <TabItem Header="AUDITS"/>
                        </TabControl>

                        <StackPanel Orientation="Horizontal" Margin="0,8,0,0">
                            <materialDesign:Badged Badge="12" Margin="0,8,20,0">
                                <Button Style="{StaticResource MaterialDesignOutlinedButton}" Content="NOTIFICATIONS"/>
                            </materialDesign:Badged>
                            <StackPanel VerticalAlignment="Center">
                                <TextBlock Text="Material RatingBar (4/5)" FontSize="11" Opacity="0.7" Margin="0,0,0,2"/>
                                <materialDesign:RatingBar Value="4" Max="5"/>
                            </StackPanel>
                        </StackPanel>
                    </StackPanel>
                </materialDesign:Card>

                <materialDesign:Card Grid.Column="2" Padding="18" UniformCornerRadius="10" VerticalAlignment="Top">
                    <StackPanel>
                        <TextBlock Text="Pickers &amp; Accordion" FontSize="16" FontWeight="SemiBold" Margin="0,0,0,14"/>
                        <ComboBox Style="{StaticResource MaterialDesignOutlinedComboBox}"
                                  materialDesign:HintAssist.Hint="Color Scheme"
                                  SelectedIndex="0" Margin="0,0,0,16">
                            <ComboBoxItem Content="Indigo + Pink"/>
                            <ComboBoxItem Content="DeepPurple + Lime"/>
                            <ComboBoxItem Content="Teal + Amber"/>
                        </ComboBox>

                        <DatePicker Style="{StaticResource MaterialDesignOutlinedDatePicker}"
                                    materialDesign:HintAssist.Hint="Release Date"
                                    SelectedDate="2026-12-21"
                                    Margin="0,0,0,16"/>

                        <Expander Header="Determinism &amp; Diff Audit" IsExpanded="True">
                            <TextBlock Margin="12,8,12,10" TextWrapping="Wrap" FontSize="12" Opacity="0.82"
                                       Text="Every WPF render exports pixel SHA-256 hashes, full bounding-box JSON, and automated visual diagnostics."/>
                        </Expander>
                    </StackPanel>
                </materialDesign:Card>
            </Grid>
        </Grid>
        """;

    var root = (FrameworkElement)engine.ParseXaml(mdExpandedXaml);
    var listView = FindFirst<System.Windows.Controls.ListView>(root);
    if (listView is not null)
    {
        listView.ItemsSource = new[]
        {
            new { Name = "md.sys.color.primary", Value = "#3F51B5", Target = "Verified" },
            new { Name = "md.sys.color.secondary", Value = "#E91E63", Target = "Verified" },
            new { Name = "md.sys.shape.medium", Value = "10dp", Target = "Verified" },
            new { Name = "md.sys.motion.fast", Value = "150ms", Target = "Verified" }
        };
    }

    var opts = new HeadlessRenderOptions(
        Width: 1040,
        Height: 590,
        DpiScale: 1.5,
        Theme: TargetTheme.Light,
        Profile: PlatformProfileKind.WpfWindows,
        BackgroundHex: "#FAFAFA"
    );

    var artifact = engine.RenderElement("materialdesigninxaml", "expanded_data_tabs", root, opts, outputDir);
    artifacts.Add(artifact);
    Console.WriteLine($"  -> {artifact.PngPath} ({artifact.PixelWidth}x{artifact.PixelHeight}, {artifact.NodeCount} nodes, {artifact.Timings?.TotalMs}ms, sha={artifact.PixelSha256})");
}

// =========================================================================
// 5. WPF-UI FluentWindow (Real WindowBackdropType="Mica" + Win32 DWM/UxTheme P/Invokes!)
// =========================================================================
{
    Console.WriteLine("[WPF] Rendering WPF-UI FluentWindow [Mica Backdrop + Win32 P/Invoke Shim]...");
    var accent = Color.FromRgb(0x00, 0x78, 0xD4);
    var accentDict = new ResourceDictionary
    {
        ["SystemAccentColor"] = accent,
        ["SystemAccentColorPrimary"] = accent,
        ["SystemAccentColorSecondary"] = Color.FromRgb(0x00, 0x5A, 0x9E),
        ["SystemAccentColorTertiary"] = Color.FromRgb(0x00, 0x45, 0x78),
        ["SystemAccentColorBrush"] = new SolidColorBrush(accent),
        ["SystemAccentColorPrimaryBrush"] = new SolidColorBrush(accent),
        ["SystemAccentColorSecondaryBrush"] = new SolidColorBrush(Color.FromRgb(0x00, 0x5A, 0x9E)),
        ["SystemAccentColorTertiaryBrush"] = new SolidColorBrush(Color.FromRgb(0x00, 0x45, 0x78)),
    };
    engine.LoadResourceDictionaries([accentDict]);
    foreach (var key in accentDict.Keys)
        Application.Current.Resources[key] = accentDict[key];
    Application.Current.Resources.MergedDictionaries.Add(new ThemesDictionary { Theme = ApplicationTheme.Light });
    Application.Current.Resources.MergedDictionaries.Add(new ControlsDictionary());
    ApplicationAccentColorManager.Apply(accent, ApplicationTheme.Light);

    string fluentWinXaml = """
        <ui:FluentWindow xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                         xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
                         xmlns:ui="http://schemas.lepo.co/wpfui/2022/xaml"
                         Title="WPF-UI FluentWindow (Mica)"
                         WindowBackdropType="Mica"
                         WindowCornerPreference="Round"
                         ExtendsContentIntoTitleBar="True">
            <Grid>
                <Grid.RowDefinitions>
                    <RowDefinition Height="Auto"/>
                    <RowDefinition Height="*"/>
                </Grid.RowDefinitions>
                <ui:TitleBar Grid.Row="0" Title="WPF-UI FluentWindow — Live Win32 DWM Mica &amp; UxTheme Shim"/>
                <Grid Grid.Row="1" Margin="24,10,24,24">
                    <Grid.ColumnDefinitions>
                        <ColumnDefinition Width="*"/>
                        <ColumnDefinition Width="18"/>
                        <ColumnDefinition Width="*"/>
                    </Grid.ColumnDefinitions>
                    <ui:Card Grid.Column="0" Padding="18" VerticalAlignment="Top">
                        <StackPanel>
                            <TextBlock Text="Win32 P/Invoke Intercepted Chrome" FontSize="16" FontWeight="SemiBold" Margin="0,0,0,12"
                                       Foreground="{DynamicResource TextFillColorPrimaryBrush}"/>
                            <ui:CardExpander Header="FluentWindow Backdrop" IsExpanded="True" Margin="0,0,0,12">
                                <TextBlock Text="WindowBackdropType='Mica' and WindowCornerPreference='Round' invoked real dwmapi!DwmSetWindowAttribute, ntdll!RtlGetVersion, and user32!GetDpiForWindow via libwin32headless.so."
                                           TextWrapping="Wrap" FontSize="12"
                                           Foreground="{DynamicResource TextFillColorSecondaryBrush}"/>
                            </ui:CardExpander>
                            <StackPanel Orientation="Horizontal" Margin="0,4,0,12">
                                <ui:SplitButton Content="Deploy Tokens" Appearance="Primary" Margin="0,0,10,0"/>
                                <ui:DropDownButton Content="Export Format"/>
                            </StackPanel>
                            <StackPanel Orientation="Horizontal" VerticalAlignment="Center">
                                <ui:ProgressRing IsIndeterminate="False" Progress="75" Width="32" Height="32" Margin="0,0,12,0"/>
                                <ui:InfoBadge Value="9" Severity="Success" Margin="0,0,8,0"/>
                                <ui:InfoBadge Value="3" Severity="Caution" Margin="0,0,8,0"/>
                                <ui:InfoBadge Value="1" Severity="Critical"/>
                            </StackPanel>
                        </StackPanel>
                    </ui:Card>
                    <ui:Card Grid.Column="2" Padding="18" VerticalAlignment="Top">
                        <StackPanel>
                            <TextBlock Text="Security &amp; Open Popup Overlay" FontSize="16" FontWeight="SemiBold" Margin="0,0,0,12"
                                       Foreground="{DynamicResource TextFillColorPrimaryBrush}"/>
                            <TextBlock Text="API Token (PasswordBox)" FontSize="12" Margin="0,0,0,6"
                                       Foreground="{DynamicResource TextFillColorSecondaryBrush}"/>
                            <ui:PasswordBox Password="super-secret-token" Margin="0,0,0,14"/>
                            <Border x:Name="PopupAnchor" Background="#EFF6FF" BorderBrush="#93C5FD" BorderThickness="1" CornerRadius="6" Padding="12,8" Margin="0,0,0,8">
                                <TextBlock Text="Popup Anchor Target (Open WPF Popup Below)" FontSize="12" Foreground="#1E40AF"/>
                            </Border>
                            <Popup IsOpen="True" PlacementTarget="{Binding ElementName=PopupAnchor}" Placement="Bottom" VerticalOffset="6">
                                <Border Background="White" BorderBrush="#CBD5E1" BorderThickness="1" CornerRadius="8" Padding="14,10" Width="280">
                                    <StackPanel>
                                        <TextBlock Text="Composited WPF Popup" FontWeight="SemiBold" FontSize="13" Foreground="#0F172A"/>
                                        <TextBlock Text="Captured &amp; alpha-composited from separate Popup root!" FontSize="11" Foreground="#475569" Margin="0,3,0,0"/>
                                    </StackPanel>
                                </Border>
                            </Popup>
                        </StackPanel>
                    </ui:Card>
                </Grid>
            </Grid>
        </ui:FluentWindow>
        """;

    var fluentWin = (Window)engine.ParseXaml(fluentWinXaml);
    var opts = new HeadlessRenderOptions(1040, 520, 1.5, TargetTheme.Light, PlatformProfileKind.WpfWindows);
    var (artifact, _) = engine.RenderWindowWithTree("wpfui", "fluentwindow_mica_popup", fluentWin, opts, outputDir);
    artifacts.Add(artifact);
    var st = Win32HeadlessShim.GetState();
    Console.WriteLine($"  -> {artifact.PngPath} ({artifact.PixelWidth}x{artifact.PixelHeight}, {artifact.NodeCount} nodes, {artifact.Timings?.TotalMs}ms, dwmBackdrop={st.DwmBackdropType}, corners={st.DwmCornerPreference}, sha={artifact.PixelSha256})");
}

// =========================================================================
// 6. MahApps.Metro (https://github.com/MahApps/MahApps.Metro) Light & Dark
// =========================================================================
foreach (var theme in new[] { TargetTheme.Light, TargetTheme.Dark })
{
    Console.WriteLine($"[WPF] Rendering MahApps.Metro 3.0 [{theme}]...");
    string themeFile = theme == TargetTheme.Dark ? "Dark.Crimson.xaml" : "Light.Blue.xaml";
    engine.LoadResourceDictionaries([
        new ResourceDictionary { Source = new Uri("pack://application:,,,/MahApps.Metro;component/Styles/Controls.xaml") },
        new ResourceDictionary { Source = new Uri("pack://application:,,,/MahApps.Metro;component/Styles/Fonts.xaml") },
        new ResourceDictionary { Source = new Uri($"pack://application:,,,/MahApps.Metro;component/Styles/Themes/{themeFile}") }
    ]);

    string mahXaml = """
        <Grid xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
              xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
              xmlns:mah="http://metro.mahapps.com/winfx/xaml/controls"
              Margin="28"
              TextElement.Foreground="{DynamicResource MahApps.Brushes.ThemeForeground}">
            <Grid.RowDefinitions>
                <RowDefinition Height="Auto"/>
                <RowDefinition Height="*"/>
            </Grid.RowDefinitions>

            <Border Grid.Row="0" Background="{DynamicResource MahApps.Brushes.Accent}" CornerRadius="6" Padding="20,14" Margin="0,0,0,18">
                <StackPanel>
                    <TextBlock Text="MahApps.Metro 3.0 (MahApps/MahApps.Metro)" FontSize="23" FontWeight="SemiBold" Foreground="White"/>
                    <TextBlock Text="Unmodified MahApps.Metro + ControlzEx NuGet binaries rendered headlessly on Linux" FontSize="12" Foreground="#FFFFFFDF" Margin="0,3,0,0"/>
                </StackPanel>
            </Border>

            <Grid Grid.Row="1">
                <Grid.ColumnDefinitions>
                    <ColumnDefinition Width="*"/>
                    <ColumnDefinition Width="20"/>
                    <ColumnDefinition Width="*"/>
                </Grid.ColumnDefinitions>

                <Border Grid.Column="0" Background="{DynamicResource MahApps.Brushes.ThemeBackground}"
                        BorderBrush="{DynamicResource MahApps.Brushes.Gray8}" BorderThickness="1" CornerRadius="6" Padding="18" VerticalAlignment="Top">
                    <StackPanel>
                        <mah:MetroHeader Header="METRO CONTROLS &amp; TILES" Margin="0,0,0,12">
                            <StackPanel>
                                <WrapPanel Margin="0,6,0,12">
                                    <Button Content="Accent Action" Style="{DynamicResource MahApps.Styles.Button.Square.Accent}" Margin="0,0,10,8" Padding="14,6"/>
                                    <Button Content="Default Square" Style="{DynamicResource MahApps.Styles.Button.Square}" Margin="0,0,10,8" Padding="14,6"/>
                                    <mah:Badged Badge="7" Margin="0,2,10,8">
                                        <Button Content="Updates" Padding="14,6"/>
                                    </mah:Badged>
                                </WrapPanel>
                                <StackPanel Orientation="Horizontal" Margin="0,4,0,12">
                                    <mah:ToggleSwitch Header="Auto Sync" IsOn="True" Margin="0,0,22,0"/>
                                    <mah:ToggleSwitch Header="Telemetry" IsOn="False"/>
                                </StackPanel>
                                <StackPanel Orientation="Horizontal" Margin="0,4,0,12">
                                    <mah:Tile Title="Tokens" Count="142" Width="130" Height="90" Margin="0,0,10,0"/>
                                    <mah:Tile Title="Themes" Count="8" Width="130" Height="90" Background="#0F766E"/>
                                </StackPanel>
                                <mah:MetroProgressBar Value="68" Minimum="0" Maximum="100" Height="8" Margin="0,6,0,0"/>
                            </StackPanel>
                        </mah:MetroHeader>
                    </StackPanel>
                </Border>

                <Border Grid.Column="2" Background="{DynamicResource MahApps.Brushes.ThemeBackground}"
                        BorderBrush="{DynamicResource MahApps.Brushes.Gray8}" BorderThickness="1" CornerRadius="6" Padding="18" VerticalAlignment="Top">
                    <StackPanel>
                        <mah:MetroHeader Header="NUMERIC, RANGE &amp; TABS" Margin="0,0,0,12">
                            <StackPanel Margin="0,6,0,0">
                                <TextBox Text="MahApps.DesignSystem" mah:TextBoxHelper.Watermark="Library name" Margin="0,0,0,12"/>
                                <mah:NumericUpDown Value="24" Minimum="0" Maximum="100" Margin="0,0,0,14"/>
                                <TextBlock Text="RangeSlider (20 - 80)" FontSize="12" Opacity="0.75" Margin="0,0,0,4"/>
                                <mah:RangeSlider Minimum="0" Maximum="100" LowerValue="20" UpperValue="80" Margin="0,0,0,16"/>
                                <TabControl SelectedIndex="0">
                                    <TabItem Header="Overview">
                                        <TextBlock Text="ControlzEx &amp; MahApps.Metro styles, dynamic theme accents, and Win32 P/Invokes resolved cleanly."
                                                   TextWrapping="Wrap" Margin="6,10,6,6" FontSize="12"/>
                                    </TabItem>
                                    <TabItem Header="Tokens"/>
                                    <TabItem Header="Diagnostics"/>
                                </TabControl>
                            </StackPanel>
                        </mah:MetroHeader>
                    </StackPanel>
                </Border>
            </Grid>
        </Grid>
        """;

    var root = (FrameworkElement)engine.ParseXaml(mahXaml);
    var opts = new HeadlessRenderOptions(1040, 580, 1.5, theme, PlatformProfileKind.WpfWindows,
        BackgroundHex: theme == TargetTheme.Dark ? "#1E1E1E" : "#F5F5F5");
    var artifact = engine.RenderElement("mahapps_metro", "metro_showcase", root, opts, outputDir);
    artifacts.Add(artifact);
    Console.WriteLine($"  -> {artifact.PngPath} ({artifact.PixelWidth}x{artifact.PixelHeight}, {artifact.NodeCount} nodes, {artifact.Timings?.TotalMs}ms, sha={artifact.PixelSha256})");
}

// =========================================================================
// 7. HandyControl (https://github.com/HandyOrg/HandyControl) 3.5.1
// =========================================================================
{
    Console.WriteLine("[WPF] Rendering HandyControl 3.5.1 [Light]...");
    engine.LoadResourceDictionaries([
        new ResourceDictionary { Source = new Uri("pack://application:,,,/HandyControl;component/Themes/SkinDefault.xaml") },
        new ResourceDictionary { Source = new Uri("pack://application:,,,/HandyControl;component/Themes/Theme.xaml") }
    ]);

    string hcXaml = """
        <Grid xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
              xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
              xmlns:hc="https://handyorg.github.io/handycontrol"
              Margin="28">
            <Grid.RowDefinitions>
                <RowDefinition Height="Auto"/>
                <RowDefinition Height="*"/>
            </Grid.RowDefinitions>

            <StackPanel Grid.Row="0" Margin="0,0,0,18">
                <TextBlock Text="HandyControl 3.5.1 (HandyOrg/HandyControl)" FontSize="24" FontWeight="SemiBold" Foreground="#1F2937"/>
                <TextBlock Text="80+ control WPF design system with 101 Win32 P/Invoke imports rendered headlessly on Linux"
                           FontSize="12" Foreground="#6B7280" Margin="0,3,0,0"/>
            </StackPanel>

            <Grid Grid.Row="1">
                <Grid.ColumnDefinitions>
                    <ColumnDefinition Width="*"/>
                    <ColumnDefinition Width="20"/>
                    <ColumnDefinition Width="*"/>
                </Grid.ColumnDefinitions>

                <Border Grid.Column="0" Background="White" BorderBrush="#E5E7EB" BorderThickness="1" CornerRadius="8" Padding="18" VerticalAlignment="Top">
                    <StackPanel>
                        <TextBlock Text="Buttons, Tags, Badges &amp; Shields" FontSize="15" FontWeight="SemiBold" Margin="0,0,0,12"/>
                        <WrapPanel Margin="0,0,0,12">
                            <Button Content="Primary" Style="{StaticResource ButtonPrimary}" Margin="0,0,8,8"/>
                            <Button Content="Success" Style="{StaticResource ButtonSuccess}" Margin="0,0,8,8"/>
                            <Button Content="Info" Style="{StaticResource ButtonInfo}" Margin="0,0,8,8"/>
                            <Button Content="Warning" Style="{StaticResource ButtonWarning}" Margin="0,0,8,8"/>
                            <Button Content="Danger" Style="{StaticResource ButtonDanger}" Margin="0,0,8,8"/>
                        </WrapPanel>
                        <WrapPanel Margin="0,0,0,12">
                            <hc:Tag Content="WPF Headless" ShowCloseButton="False" Margin="0,0,8,6"/>
                            <hc:Tag Content="Win32 Shim" Background="{StaticResource PrimaryBrush}" Foreground="White" BorderThickness="0" ShowCloseButton="False" Margin="0,0,8,6"/>
                            <hc:Tag Content="Verified" Background="{StaticResource SuccessBrush}" Foreground="White" BorderThickness="0" ShowCloseButton="False" Margin="0,0,8,6"/>
                        </WrapPanel>
                        <WrapPanel Margin="0,0,0,14">
                            <hc:Shield Subject="Engine" Status="Passing" Color="#10B981" Margin="0,0,10,6"/>
                            <hc:Shield Subject="P/Invokes" Status="Shimmed" Color="#3B82F6" Margin="0,0,10,6"/>
                            <hc:Badge Value="24" Style="{StaticResource BadgeDanger}" Margin="6,4,0,0">
                                <Button Content="Inbox"/>
                            </hc:Badge>
                        </WrapPanel>
                        <hc:Divider Content="Step Progress"/>
                        <hc:StepBar StepIndex="2" Margin="0,6,0,0">
                            <hc:StepBarItem Content="Parse"/>
                            <hc:StepBarItem Content="Layout"/>
                            <hc:StepBarItem Content="Raster"/>
                            <hc:StepBarItem Content="Verify"/>
                        </hc:StepBar>
                    </StackPanel>
                </Border>

                <Border Grid.Column="2" Background="White" BorderBrush="#E5E7EB" BorderThickness="1" CornerRadius="8" Padding="18" VerticalAlignment="Top">
                    <StackPanel>
                        <TextBlock Text="Gauges, Search, Rating &amp; Pagination" FontSize="15" FontWeight="SemiBold" Margin="0,0,0,12"/>
                        <hc:SearchBar Text="Design Tokens" Style="{StaticResource SearchBarPlus}" Margin="0,0,0,14"/>
                        <StackPanel Orientation="Horizontal" Margin="0,4,0,16">
                            <hc:CircleProgressBar Value="78" Width="88" Height="88" Margin="0,0,18,0"/>
                            <hc:WaveProgressBar Value="64" Width="88" Height="88" Margin="0,0,18,0"/>
                            <StackPanel VerticalAlignment="Center">
                                <TextBlock Text="Quality Rate" FontSize="12" Foreground="#6B7280" Margin="0,0,0,6"/>
                                <hc:Rate Value="4.5" AllowHalf="True"/>
                            </StackPanel>
                        </StackPanel>
                        <hc:Pagination MaxPageCount="8" PageIndex="3" HorizontalAlignment="Left"/>
                    </StackPanel>
                </Border>
            </Grid>
        </Grid>
        """;

    var root = (FrameworkElement)engine.ParseXaml(hcXaml);
    var opts = new HeadlessRenderOptions(1040, 560, 1.5, TargetTheme.Light, PlatformProfileKind.WpfWindows, BackgroundHex: "#F8FAFC");
    var artifact = engine.RenderElement("handycontrol", "hc_showcase", root, opts, outputDir);
    artifacts.Add(artifact);
    Console.WriteLine($"  -> {artifact.PngPath} ({artifact.PixelWidth}x{artifact.PixelHeight}, {artifact.NodeCount} nodes, {artifact.Timings?.TotalMs}ms, sha={artifact.PixelSha256})");
}

// =========================================================================
// 8. ModernWpfUI (https://github.com/Kinnara/ModernWpf) 0.9.6 — WinUI 2 for WPF
// =========================================================================
{
    Console.WriteLine("[WPF] Rendering ModernWpfUI 0.9.6 (Kinnara/ModernWpf) [Light]...");
    ModernWpf.ThemeManager.Current.ApplicationTheme = ModernWpf.ApplicationTheme.Light;
    var winAccent = Color.FromRgb(0x00, 0x78, 0xD4);
    var winAccentBrush = new SolidColorBrush(winAccent);
    winAccentBrush.Freeze();
    ModernWpf.ThemeManager.Current.AccentColor = winAccent;
    engine.LoadResourceDictionaries([
        new ModernWpf.ThemeResources(),
        new ModernWpf.Controls.XamlControlsResources()
    ]);
    Application.Current.Resources["SystemAccentColor"] = winAccent;
    Application.Current.Resources["SystemControlHighlightAccentBrush"] = winAccentBrush;
    Application.Current.Resources["SystemControlBackgroundAccentBrush"] = winAccentBrush;
    Application.Current.Resources["SystemControlForegroundAccentBrush"] = winAccentBrush;
    Application.Current.Resources["SystemControlHighlightAltAccentBrush"] = winAccentBrush;
    Application.Current.Resources["AccentButtonBackground"] = winAccentBrush;
    Application.Current.Resources["ToggleSwitchFillOn"] = winAccentBrush;
    Application.Current.Resources["CheckBoxCheckBackgroundFillChecked"] = winAccentBrush;
    Application.Current.Resources["RadioButtonOuterEllipseCheckedStroke"] = winAccentBrush;
    Application.Current.Resources["SliderTrackValueFill"] = winAccentBrush;
    Application.Current.Resources["SliderThumbBackground"] = winAccentBrush;
    Application.Current.Resources["ProgressBarForeground"] = winAccentBrush;
    Application.Current.Resources["ProgressRingForeground"] = winAccentBrush;

    string modernXaml = """
        <Grid xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
              xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
              xmlns:ui="http://schemas.modernwpf.com/2019"
              xmlns:uib="clr-namespace:ModernWpf.Controls;assembly=ModernWpf"
              xmlns:uic="clr-namespace:ModernWpf.Controls;assembly=ModernWpf.Controls"
              Margin="28"
              ui:ThemeManager.RequestedTheme="Light">
            <Grid.RowDefinitions>
                <RowDefinition Height="Auto"/>
                <RowDefinition Height="*"/>
            </Grid.RowDefinitions>

            <StackPanel Grid.Row="0" Margin="0,0,0,18">
                <TextBlock Text="ModernWpfUI 0.9.6 (Kinnara/ModernWpf)" FontSize="24" FontWeight="SemiBold"/>
                <TextBlock Text="WinUI 2 / UWP design system for WPF exercising ntdll!RtlGetVersion, uxtheme!#135, and kernel32!GetCurrentPackageFullName"
                           FontSize="12" Opacity="0.72" Margin="0,3,0,0"/>
            </StackPanel>

            <Grid Grid.Row="1">
                <Grid.ColumnDefinitions>
                    <ColumnDefinition Width="*"/>
                    <ColumnDefinition Width="20"/>
                    <ColumnDefinition Width="*"/>
                </Grid.ColumnDefinitions>

                <Border Grid.Column="0" Background="White" BorderBrush="#E5E7EB" BorderThickness="1" CornerRadius="8" Padding="18" VerticalAlignment="Top">
                    <StackPanel>
                        <TextBlock Text="WinUI 2 Actions &amp; Toggles" FontSize="15" FontWeight="SemiBold" Margin="0,0,0,12"/>
                        <StackPanel Orientation="Horizontal" Margin="0,0,0,12">
                            <Button Content="Accent Button" Style="{StaticResource AccentButtonStyle}" Margin="0,0,10,0"/>
                            <Button Content="Standard" Margin="0,0,10,0"/>
                            <Button Content="Disabled" IsEnabled="False"/>
                        </StackPanel>
                        <StackPanel Orientation="Horizontal" Margin="0,0,0,12">
                            <uic:ToggleSwitch Header="Fluent Motion" IsOn="True" Margin="0,0,18,0"/>
                            <uic:ToggleSwitch Header="Compact Density" IsOn="False"/>
                        </StackPanel>
                        <StackPanel Orientation="Horizontal" Margin="0,0,0,12">
                            <CheckBox Content="WinUI CheckBox" IsChecked="True" Margin="0,0,16,0"/>
                            <RadioButton Content="Option 1" IsChecked="True" Margin="0,0,12,0"/>
                            <RadioButton Content="Option 2"/>
                        </StackPanel>
                        <Slider Minimum="0" Maximum="100" Value="58" Margin="0,0,0,12"/>
                        <ProgressBar Value="72" Minimum="0" Maximum="100"/>
                    </StackPanel>
                </Border>

                <Border Grid.Column="2" Background="White" BorderBrush="#E5E7EB" BorderThickness="1" CornerRadius="8" Padding="18" VerticalAlignment="Top">
                    <StackPanel>
                        <TextBlock Text="WinUI 2 Inputs &amp; ProgressRing" FontSize="15" FontWeight="SemiBold" Margin="0,0,0,12"/>
                        <TextBox ui:ControlHelper.Header="Component Package" Text="ModernWpf.Controls" Margin="0,0,0,12"/>
                        <uic:NumberBox Header="Corner Radius (px)" Value="8" SpinButtonPlacementMode="Inline" Margin="0,0,0,12"/>
                        <ComboBox ui:ControlHelper.Header="Theme Mode" SelectedIndex="0" Width="260" HorizontalAlignment="Left" Margin="0,0,0,14">
                            <ComboBoxItem Content="Light (WinUI 2)"/>
                            <ComboBoxItem Content="Dark (WinUI 2)"/>
                        </ComboBox>
                        <StackPanel Orientation="Horizontal" VerticalAlignment="Center">
                            <uic:ProgressRing IsActive="True" Width="32" Height="32" Margin="0,0,14,0"/>
                            <TextBlock Text="WinUI 2 ProgressRing + P/Invoke Shims Active" VerticalAlignment="Center" FontSize="12" Opacity="0.8"/>
                        </StackPanel>
                    </StackPanel>
                </Border>
            </Grid>
        </Grid>
        """;

    var root = (FrameworkElement)engine.ParseXaml(modernXaml);
    var opts = new HeadlessRenderOptions(1040, 540, 1.5, TargetTheme.Light, PlatformProfileKind.WpfWindows, BackgroundHex: "#F3F3F3");
    var artifact = engine.RenderElement("modernwpf", "winui2_showcase", root, opts, outputDir);
    artifacts.Add(artifact);
    Console.WriteLine($"  -> {artifact.PngPath} ({artifact.PixelWidth}x{artifact.PixelHeight}, {artifact.NodeCount} nodes, {artifact.Timings?.TotalMs}ms, sha={artifact.PixelSha256})");
}

// Print Win32 P/Invoke interception telemetry across all 5 WPF design systems!
var telemetry = Win32HeadlessShim.GetTelemetry();
Console.WriteLine($"\n[Win32Shim] Intercepted {telemetry.Values.Sum()} total Win32 P/Invoke calls across {telemetry.Count} unique APIs:");
foreach (var kv in telemetry.OrderByDescending(x => x.Value))
    Console.WriteLine($"    {kv.Key,-44} x{kv.Value}");

ArtifactSerializer.WriteManifest(Path.Combine(outputDir, "manifest.json"), artifacts);
Console.WriteLine($"\n[WPF] Done! Wrote {artifacts.Count} headless renders to {outputDir}");

static T? FindFirst<T>(DependencyObject root) where T : DependencyObject
{
    if (root is T match) return match;
    foreach (var child in LogicalTreeHelper.GetChildren(root))
    {
        if (child is DependencyObject dep)
        {
            var found = FindFirst<T>(dep);
            if (found is not null) return found;
        }
    }
    return null;
}
