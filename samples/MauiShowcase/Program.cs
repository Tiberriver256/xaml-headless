using Microsoft.Maui.Controls;
using UraniumUI.Material.Resources;
using XamlHeadless.Core;
using XamlHeadless.Maui;

var outputDir = args.Length > 0
    ? Path.GetFullPath(args[0])
    : Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../../output/maui"));

using var engine = new HeadlessMauiEngine();
var artifacts = new List<RenderArtifact>();

// =========================================================================
// 1. UraniumUI.Material (https://github.com/enisn/UraniumUI)
//    Note: SettleDelayMs=140 lets UraniumUI's async void OnSizeAllocated (await Task.Delay(100))
//    complete InitializeBorder() so floating labels & notched StrokeDashArray borders settle!
// =========================================================================
foreach (var (profile, theme) in new[]
{
    (PlatformProfileKind.MauiAndroid, TargetTheme.Light),
    (PlatformProfileKind.MauiIos, TargetTheme.Light),
    (PlatformProfileKind.MauiWindows, TargetTheme.Dark)
})
{
    Console.WriteLine($"[MAUI] Rendering UraniumUI.Material (enisn/UraniumUI) [{profile}, {theme}]...");
    var opts = new HeadlessRenderOptions(
        Width: 1020,
        Height: 650,
        DpiScale: 1.5,
        Theme: theme,
        Profile: profile,
        BackgroundHex: theme == TargetTheme.Dark ? "#1C1B1F" : "#FFFBFE",
        SettleDelayMs: 140
    );

    engine.ConfigureEnvironment(opts);
    engine.LoadResourceDictionaries([new ColorResource(), new StyleResource()]);

    string uraniumXaml = """
        <Grid xmlns="http://schemas.microsoft.com/dotnet/2021/maui"
              xmlns:x="http://schemas.microsoft.com/winfx/2009/xaml"
              xmlns:material="http://schemas.enisn-projects.io/dotnet/maui/uraniumui/material"
              Padding="28"
              RowDefinitions="Auto,*"
              RowSpacing="20">

            <Border Grid.Row="0"
                    StrokeThickness="0"
                    StrokeShape="RoundRectangle 16"
                    BackgroundColor="{StaticResource Primary}"
                    Padding="22,16">
                <VerticalStackLayout Spacing="4">
                    <Label Text="UraniumUI.Material (enisn/UraniumUI)"
                           FontSize="24" FontAttributes="Bold"
                           TextColor="{StaticResource OnPrimary}"/>
                    <Label Text="Unmodified GitHub Material Design 3 .NET MAUI library rendered headlessly on Linux"
                           FontSize="13" Opacity="0.9"
                           TextColor="{StaticResource OnPrimary}"/>
                </VerticalStackLayout>
            </Border>

            <Grid Grid.Row="1" ColumnDefinitions="*,*" ColumnSpacing="20">
                <Border Grid.Column="0"
                        StrokeThickness="1"
                        Stroke="{AppThemeBinding Light={StaticResource OutlineVariant}, Dark={StaticResource OutlineVariantDark}}"
                        StrokeShape="RoundRectangle 16"
                        BackgroundColor="{AppThemeBinding Light={StaticResource Surface}, Dark={StaticResource SurfaceDark}}"
                        Padding="20"
                        VerticalOptions="Start">
                    <VerticalStackLayout Spacing="14">
                        <Label Text="Material 3 Buttons &amp; Selection"
                               FontSize="17" FontAttributes="Bold"
                               TextColor="{AppThemeBinding Light={StaticResource OnSurface}, Dark={StaticResource OnSurfaceDark}}"/>

                        <FlexLayout Wrap="Wrap" JustifyContent="Start" AlignItems="Center">
                            <Button StyleClass="FilledButton" Text="Filled Primary" Margin="0,0,10,10"/>
                            <Button StyleClass="FilledTonalButton" Text="Filled Tonal" Margin="0,0,10,10"/>
                            <Button StyleClass="ElevatedButton" Text="Elevated" Margin="0,0,10,10"/>
                            <Button StyleClass="OutlinedButton" Text="Outlined" Margin="0,0,10,10"/>
                            <Button StyleClass="TextButton" Text="Text Action" Margin="0,0,10,10"/>
                        </FlexLayout>

                        <BoxView HeightRequest="1"
                                 Color="{AppThemeBinding Light={StaticResource OutlineVariant}, Dark={StaticResource OutlineVariantDark}}"/>

                        <Label Text="UraniumUI CheckBox &amp; RadioButton"
                               FontSize="13"
                               TextColor="{AppThemeBinding Light={StaticResource OnSurfaceVariant}, Dark={StaticResource OnSurfaceVariantDark}}"/>

                        <HorizontalStackLayout Spacing="18">
                            <material:CheckBox Text="Material Tokens" IsChecked="True"/>
                            <material:CheckBox Text="Headless CI" IsChecked="True"/>
                            <material:CheckBox Text="Optional" IsChecked="False"/>
                        </HorizontalStackLayout>

                        <material:RadioButtonGroupView Orientation="Horizontal">
                            <material:RadioButton Text="Android" IsChecked="True" Margin="0,0,16,0"/>
                            <material:RadioButton Text="iOS" Margin="0,0,16,0"/>
                            <material:RadioButton Text="Windows"/>
                        </material:RadioButtonGroupView>

                        <Border StrokeThickness="0"
                                StrokeShape="RoundRectangle 12"
                                BackgroundColor="{AppThemeBinding Light={StaticResource SecondaryContainer}, Dark={StaticResource SecondaryContainerDark}}"
                                Padding="14,10">
                            <Label Text="ColorResource, StyleResource, notched StrokeDashArray borders, and floating labels resolved directly from UraniumUI.Material.dll."
                                   FontSize="12"
                                   TextColor="{AppThemeBinding Light={StaticResource OnSecondaryContainer}, Dark={StaticResource OnSecondaryContainerDark}}"/>
                        </Border>
                    </VerticalStackLayout>
                </Border>

                <Border Grid.Column="1"
                        StrokeThickness="1"
                        Stroke="{AppThemeBinding Light={StaticResource OutlineVariant}, Dark={StaticResource OutlineVariantDark}}"
                        StrokeShape="RoundRectangle 16"
                        BackgroundColor="{AppThemeBinding Light={StaticResource Surface}, Dark={StaticResource SurfaceDark}}"
                        Padding="20"
                        VerticalOptions="Start">
                    <VerticalStackLayout Spacing="18">
                        <Label Text="Material 3 Form Fields"
                               FontSize="17" FontAttributes="Bold"
                               TextColor="{AppThemeBinding Light={StaticResource OnSurface}, Dark={StaticResource OnSurfaceDark}}"/>

                        <material:TextField Title="Design Token Set" Text="Material3.SurfaceTokens"/>
                        <material:TextField Title="Figma File Key" Text="fig_d82k90x_ds"/>

                        <Label Text="Platform Profile Switch (&lt;OnPlatform&gt;)"
                               FontSize="13"
                               TextColor="{AppThemeBinding Light={StaticResource OnSurfaceVariant}, Dark={StaticResource OnSurfaceVariantDark}}"/>

                        <Border StrokeThickness="1"
                                Stroke="{AppThemeBinding Light={StaticResource Outline}, Dark={StaticResource OutlineDark}}"
                                StrokeShape="RoundRectangle 10"
                                Padding="14,10">
                            <Label FontSize="13" FontAttributes="Bold"
                                   TextColor="{AppThemeBinding Light={StaticResource Primary}, Dark={StaticResource PrimaryDark}}">
                                <Label.Text>
                                    <OnPlatform x:TypeArguments="x:String">
                                        <On Platform="Android" Value="Active &lt;OnPlatform&gt; branch: Android (Material 3)"/>
                                        <On Platform="iOS" Value="Active &lt;OnPlatform&gt; branch: iOS (UIKit)"/>
                                        <On Platform="WinUI" Value="Active &lt;OnPlatform&gt; branch: Windows (WinUI 3)"/>
                                    </OnPlatform>
                                </Label.Text>
                            </Label>
                        </Border>

                        <Slider Minimum="0" Maximum="100" Value="72"/>
                        <ProgressBar Progress="0.65"/>
                    </VerticalStackLayout>
                </Border>
            </Grid>
        </Grid>
        """;

    var root = engine.LoadXaml<Grid>(uraniumXaml);
    var artifact = engine.RenderView("uraniumui", "material3_showcase", root, opts, outputDir);
    artifacts.Add(artifact);
    Console.WriteLine($"  -> {artifact.PngPath} ({artifact.PixelWidth}x{artifact.PixelHeight}, {artifact.NodeCount} nodes, {artifact.Timings?.TotalMs}ms, sha={artifact.PixelSha256})");
}

// =========================================================================
// 2. AlohaKit (https://github.com/jsuarezruiz/AlohaKit)
//    Real GraphicsView / Microsoft.Maui.Graphics drawn UI kit rendered via SkiaCanvas!
// =========================================================================
{
    Console.WriteLine("[MAUI] Rendering AlohaKit (jsuarezruiz/AlohaKit) [Drawn GraphicsView Kit]...");
    var opts = new HeadlessRenderOptions(
        Width: 960,
        Height: 580,
        DpiScale: 1.5,
        Theme: TargetTheme.Light,
        Profile: PlatformProfileKind.MauiIos,
        BackgroundHex: "#F8FAFC"
    );
    engine.ConfigureEnvironment(opts);

    string alohaXaml = """
        <Grid xmlns="http://schemas.microsoft.com/dotnet/2021/maui"
              xmlns:x="http://schemas.microsoft.com/winfx/2009/xaml"
              xmlns:aloha="clr-namespace:AlohaKit.Controls;assembly=AlohaKit"
              Padding="30"
              RowDefinitions="Auto,*"
              RowSpacing="22">

            <VerticalStackLayout Grid.Row="0" Spacing="4">
                <Label Text="AlohaKit (jsuarezruiz/AlohaKit)"
                       FontSize="25" FontAttributes="Bold" TextColor="#0F172A"/>
                <Label Text="Unmodified Microsoft.Maui.Graphics / GraphicsView drawn control kit rendered via SkiaCanvas + virtual Animation.Tick()"
                       FontSize="13" TextColor="#475569"/>
            </VerticalStackLayout>

            <Grid Grid.Row="1" ColumnDefinitions="*,*" ColumnSpacing="22">
                <Border Grid.Column="0" BackgroundColor="White" Stroke="#E2E8F0" StrokeThickness="1"
                        StrokeShape="RoundRectangle 16" Padding="22" VerticalOptions="Start">
                    <VerticalStackLayout Spacing="16">
                        <Label Text="Drawn Buttons, CheckBoxes &amp; Rating" FontSize="16" FontAttributes="Bold" TextColor="#0F172A"/>

                        <HorizontalStackLayout Spacing="12">
                            <aloha:Button Text="Primary Drawn" WidthRequest="150" HeightRequest="44"
                                          CornerRadius="10" TextColor="White">
                                <aloha:Button.Background>
                                    <LinearGradientBrush StartPoint="0,0" EndPoint="1,1">
                                        <GradientStop Color="#6366F1" Offset="0.0"/>
                                        <GradientStop Color="#8B5CF6" Offset="1.0"/>
                                    </LinearGradientBrush>
                                </aloha:Button.Background>
                            </aloha:Button>
                            <aloha:Button Text="Emerald CTA" WidthRequest="140" HeightRequest="44"
                                          CornerRadius="22" TextColor="White">
                                <aloha:Button.Background>
                                    <SolidColorBrush Color="#10B981"/>
                                </aloha:Button.Background>
                            </aloha:Button>
                        </HorizontalStackLayout>

                        <HorizontalStackLayout Spacing="18" VerticalOptions="Center">
                            <aloha:CheckBox IsChecked="True" WidthRequest="28" HeightRequest="28"/>
                            <aloha:CheckBox IsChecked="False" WidthRequest="28" HeightRequest="28"/>
                            <aloha:Avatar Name="Ada Lovelace" AvatarSize="Small" WidthRequest="40" HeightRequest="40"
                                          Fill="#6366F1" TextColor="White"/>
                            <aloha:Avatar Name="Grace Hopper" AvatarSize="Small" WidthRequest="40" HeightRequest="40"
                                          Fill="#0EA5E9" TextColor="White"/>
                        </HorizontalStackLayout>

                        <Label Text="Rating Control (4 / 5)" FontSize="13" TextColor="#64748B"/>
                        <aloha:Rating Value="4" ItemsCount="5" WidthRequest="180" HeightRequest="34"
                                      SelectedFill="#F59E0B" UnSelectedFill="#E2E8F0"/>

                        <Label Text="AlohaKit ProgressBar (76% — FadeTo(1) animated via HeadlessAnimationManager)" FontSize="12" TextColor="#64748B"/>
                        <aloha:ProgressBar Progress="0.76" WidthRequest="360" HeightRequest="16" CornerRadius="8" RoundCorners="True"
                                           Background="#E2E8F0" ProgressBrush="#10B981"/>
                    </VerticalStackLayout>
                </Border>

                <Border Grid.Column="1" BackgroundColor="White" Stroke="#E2E8F0" StrokeThickness="1"
                        StrokeShape="RoundRectangle 16" Padding="22" VerticalOptions="Start">
                    <VerticalStackLayout Spacing="18">
                        <Label Text="Drawn Sliders &amp; Vertical LinearGauge" FontSize="16" FontAttributes="Bold" TextColor="#0F172A"/>

                        <Label Text="AlohaKit Slider (68%)" FontSize="12" TextColor="#64748B"/>
                        <aloha:Slider Value="0.68" Minimum="0" Maximum="1" WidthRequest="360" HeightRequest="34"
                                      MinimumBrush="#6366F1" MaximumBrush="#E2E8F0" ThumbBrush="#4F46E5"/>

                        <Label Text="AlohaKit LinearGauge (vertical orientation — 70×190)" FontSize="12" TextColor="#64748B"/>
                        <HorizontalStackLayout Spacing="24" VerticalOptions="Center">
                            <aloha:LinearGauge Value="72" RangeStart="0" RangeEnd="100" WidthRequest="70" HeightRequest="190"/>
                            <VerticalStackLayout Spacing="8" VerticalOptions="Center" WidthRequest="260">
                                <Label Text="Library vs. Renderer Attribution" FontSize="14" FontAttributes="Bold" TextColor="#0F172A"/>
                                <Label Text="AlohaKit's LinearGauge is vertical-only (60×200 default). Giving it vertical bounds lets its native IDrawable ticks render crisply."
                                       FontSize="12" TextColor="#475569"/>
                            </VerticalStackLayout>
                        </HorizontalStackLayout>
                    </VerticalStackLayout>
                </Border>
            </Grid>
        </Grid>
        """;

    var root = engine.LoadXaml<Grid>(alohaXaml);
    var artifact = engine.RenderView("alohakit", "graphics_showcase", root, opts, outputDir);
    artifacts.Add(artifact);
    Console.WriteLine($"  -> {artifact.PngPath} ({artifact.PixelWidth}x{artifact.PixelHeight}, {artifact.NodeCount} nodes, {artifact.Timings?.TotalMs}ms, sha={artifact.PixelSha256})");
}

// =========================================================================
// 3. Expanded MAUI Component Gallery (CollectionView, SearchBar, Picker, DatePicker,
//    TimePicker, Stepper, IndicatorView, FormattedText Spans, Vector Paths, VisualStates)
//    rendered across Windows, Android, and iOS profiles!
// =========================================================================
foreach (var profile in new[] { PlatformProfileKind.MauiWindows, PlatformProfileKind.MauiAndroid, PlatformProfileKind.MauiIos })
{
    Console.WriteLine($"[MAUI] Rendering Expanded Cross-Platform Profile Gallery [{profile}]...");
    var opts = new HeadlessRenderOptions(
        Width: 980,
        Height: 680,
        DpiScale: 1.5,
        Theme: TargetTheme.Light,
        Profile: profile
    );
    engine.ConfigureEnvironment(opts);

    string expandedXaml = """
        <Grid xmlns="http://schemas.microsoft.com/dotnet/2021/maui"
              xmlns:x="http://schemas.microsoft.com/winfx/2009/xaml"
              Padding="26" RowDefinitions="Auto,*" RowSpacing="18">

            <VerticalStackLayout Grid.Row="0" Spacing="4">
                <Label FontSize="22" FontAttributes="Bold" TextColor="#111827">
                    <Label.Text>
                        <OnPlatform x:TypeArguments="x:String">
                            <On Platform="WinUI" Value="MAUI Expanded Gallery — Windows (WinUI 3)"/>
                            <On Platform="Android" Value="MAUI Expanded Gallery — Android (Material 3)"/>
                            <On Platform="iOS" Value="MAUI Expanded Gallery — iOS (UIKit)"/>
                        </OnPlatform>
                    </Label.Text>
                </Label>
                <Label FontSize="13">
                    <Label.FormattedText>
                        <FormattedString>
                            <Span Text="Identical MAUI XAML rendered with " TextColor="#4B5563"/>
                            <Span Text="FormattedText Spans" FontAttributes="Bold" TextColor="#2563EB"/>
                            <Span Text=", " TextColor="#4B5563"/>
                            <Span Text="CollectionView" FontAttributes="Bold" TextColor="#7C3AED"/>
                            <Span Text=", native inputs, and " TextColor="#4B5563"/>
                            <Span Text="SVG Path icons" TextDecorations="Underline" TextColor="#059669"/>
                            <Span Text="." TextColor="#4B5563"/>
                        </FormattedString>
                    </Label.FormattedText>
                </Label>
            </VerticalStackLayout>

            <Grid Grid.Row="1" ColumnDefinitions="*,*" ColumnSpacing="20">
                <!-- Left Column: Native Form & Selection Controls -->
                <Border Grid.Column="0" BackgroundColor="White" Stroke="#E5E7EB" StrokeThickness="1"
                        StrokeShape="RoundRectangle 14" Padding="20" VerticalOptions="Start">
                    <Border.Shadow>
                        <Shadow Brush="#000000" Offset="0,4" Radius="12" Opacity="0.12"/>
                    </Border.Shadow>
                    <VerticalStackLayout Spacing="12">
                        <Label Text="Inputs, Pickers &amp; Selection" FontSize="15" FontAttributes="Bold" TextColor="#111827"/>

                        <SearchBar Placeholder="Search design tokens…"/>
                        <Entry Placeholder="Token name" Text="Brand.Accent.500"/>

                        <Grid ColumnDefinitions="*,*" ColumnSpacing="10">
                            <Picker Grid.Column="0" Title="Select Theme" SelectedIndex="0">
                                <Picker.ItemsSource>
                                    <x:Array Type="{x:Type x:String}">
                                        <x:String>Light Mode</x:String>
                                        <x:String>Dark Mode</x:String>
                                    </x:Array>
                                </Picker.ItemsSource>
                            </Picker>
                            <DatePicker Grid.Column="1" Date="2026-12-21"/>
                        </Grid>

                        <Grid ColumnDefinitions="*,Auto" ColumnSpacing="10">
                            <TimePicker Grid.Column="0" Time="14:30:00"/>
                            <Stepper Grid.Column="1" Value="4"/>
                        </Grid>

                        <HorizontalStackLayout Spacing="10">
                            <Button Text="Primary CTA"/>
                            <Button Text="Secondary" BackgroundColor="#E5E7EB" TextColor="#111827"/>
                            <Button Text="Disabled" IsEnabled="False"/>
                        </HorizontalStackLayout>

                        <HorizontalStackLayout Spacing="14" VerticalOptions="Center">
                            <Switch IsToggled="True"/>
                            <Switch IsToggled="False"/>
                            <CheckBox IsChecked="True"/>
                            <RadioButton Content="Active" IsChecked="True"/>
                        </HorizontalStackLayout>

                        <Slider Minimum="0" Maximum="100" Value="64"/>
                        <ProgressBar Progress="0.72"/>
                    </VerticalStackLayout>
                </Border>

                <!-- Right Column: CollectionView + Vector Path Icons + IndicatorView -->
                <Border Grid.Column="1" BackgroundColor="White" Stroke="#E5E7EB" StrokeThickness="1"
                        StrokeShape="RoundRectangle 14" Padding="20" VerticalOptions="Start">
                    <Border.Shadow>
                        <Shadow Brush="#000000" Offset="0,4" Radius="12" Opacity="0.12"/>
                    </Border.Shadow>
                    <VerticalStackLayout Spacing="14">
                        <HorizontalStackLayout Spacing="10" VerticalOptions="Center">
                            <Path Data="M12,2 L15,9 L22,9.5 L16.5,14 L18.2,21 L12,17.3 L5.8,21 L7.5,14 L2,9.5 L9,9 Z"
                                  Fill="#F59E0B" WidthRequest="22" HeightRequest="22" Aspect="Uniform"/>
                            <Label Text="CollectionView (DataTemplate Items)" FontSize="15" FontAttributes="Bold" TextColor="#111827" VerticalOptions="Center"/>
                        </HorizontalStackLayout>

                        <CollectionView x:Name="TokenList" HeightRequest="268">
                            <CollectionView.ItemsLayout>
                                <LinearItemsLayout Orientation="Vertical" ItemSpacing="8"/>
                            </CollectionView.ItemsLayout>
                            <CollectionView.ItemTemplate>
                                <DataTemplate>
                                    <Border BackgroundColor="#F8FAFC" Stroke="#E2E8F0" StrokeThickness="1"
                                            StrokeShape="RoundRectangle 10" Padding="12,10">
                                        <Grid ColumnDefinitions="Auto,*,Auto" ColumnSpacing="12">
                                            <BoxView Grid.Column="0" WidthRequest="24" HeightRequest="24" CornerRadius="6"
                                                     Color="{Binding SwatchHex}" VerticalOptions="Center"/>
                                            <VerticalStackLayout Grid.Column="1" Spacing="2" VerticalOptions="Center">
                                                <Label Text="{Binding TokenName}" FontSize="13" FontAttributes="Bold" TextColor="#0F172A"/>
                                                <Label Text="{Binding Category}" FontSize="11" TextColor="#64748B"/>
                                            </VerticalStackLayout>
                                            <Label Grid.Column="2" Text="{Binding SwatchHex}" FontSize="11" FontAttributes="Bold"
                                                   TextColor="#475569" VerticalOptions="Center"/>
                                        </Grid>
                                    </Border>
                                </DataTemplate>
                            </CollectionView.ItemTemplate>
                        </CollectionView>

                        <HorizontalStackLayout Spacing="12" HorizontalOptions="Center">
                            <IndicatorView Count="5" Position="2" IndicatorSize="9"/>
                        </HorizontalStackLayout>

                        <Editor Text="Multi-line token notes: Verified across Windows, Android, and iOS headless profiles."
                                HeightRequest="72"/>
                    </VerticalStackLayout>
                </Border>
            </Grid>
        </Grid>
        """;

    var root = engine.LoadXaml<Grid>(expandedXaml);
    var tokenList = root.FindByName<CollectionView>("TokenList");
    tokenList.ItemsSource = new[]
    {
        new { TokenName = "color.brand.primary", Category = "Brand Accent", SwatchHex = "#2563EB" },
        new { TokenName = "color.semantic.success", Category = "Status Positive", SwatchHex = "#10B981" },
        new { TokenName = "color.semantic.warning", Category = "Status Caution", SwatchHex = "#F59E0B" },
        new { TokenName = "color.semantic.danger", Category = "Status Critical", SwatchHex = "#EF4444" }
    };

    var artifact = engine.RenderView("maui_gallery", "expanded_components", root, opts, outputDir);
    artifacts.Add(artifact);
    Console.WriteLine($"  -> {artifact.PngPath} ({artifact.PixelWidth}x{artifact.PixelHeight}, {artifact.NodeCount} nodes, {artifact.Timings?.TotalMs}ms, sha={artifact.PixelSha256})");
}

// =========================================================================
// 4. Syncfusion.Maui.Toolkit (https://github.com/syncfusion/maui-toolkit) — Open-Source MIT
//    Renders real SfButton, SfChip, SfCircularProgressBar, SfLinearProgressBar, SfTextInputLayout
//    via our generic IDrawable + DrawingOrder SkiaCanvas pipeline!
// =========================================================================
{
    Console.WriteLine("[MAUI] Rendering Syncfusion.Maui.Toolkit (syncfusion/maui-toolkit) [Android, Light]...");
    var opts = new HeadlessRenderOptions(
        Width: 980,
        Height: 580,
        DpiScale: 1.5,
        Theme: TargetTheme.Light,
        Profile: PlatformProfileKind.MauiAndroid,
        BackgroundHex: "#F8FAFC"
    );
    engine.ConfigureEnvironment(opts);

    string sfXaml = """
        <Grid xmlns="http://schemas.microsoft.com/dotnet/2021/maui"
              xmlns:x="http://schemas.microsoft.com/winfx/2009/xaml"
              xmlns:sfBtn="clr-namespace:Syncfusion.Maui.Toolkit.Buttons;assembly=Syncfusion.Maui.Toolkit"
              xmlns:sfChip="clr-namespace:Syncfusion.Maui.Toolkit.Chips;assembly=Syncfusion.Maui.Toolkit"
              xmlns:sfProg="clr-namespace:Syncfusion.Maui.Toolkit.ProgressBar;assembly=Syncfusion.Maui.Toolkit"
              xmlns:sfInput="clr-namespace:Syncfusion.Maui.Toolkit.TextInputLayout;assembly=Syncfusion.Maui.Toolkit"
              Padding="28" RowDefinitions="Auto,*" RowSpacing="20">

            <Border Grid.Row="0" BackgroundColor="#4F46E5" StrokeShape="RoundRectangle 14" Padding="22,16">
                <VerticalStackLayout Spacing="4">
                    <Label Text="Syncfusion.Maui.Toolkit (Open-Source MIT)" FontSize="23" FontAttributes="Bold" TextColor="White"/>
                    <Label Text="Unmodified SfView / IDrawable toolkit controls rendered natively on Linux via SkiaCanvas"
                           FontSize="12" TextColor="#E0E7FF"/>
                </VerticalStackLayout>
            </Border>

            <Grid Grid.Row="1" ColumnDefinitions="*,*" ColumnSpacing="20">
                <Border Grid.Column="0" BackgroundColor="White" Stroke="#E2E8F0" StrokeThickness="1"
                        StrokeShape="RoundRectangle 14" Padding="20" VerticalOptions="Start">
                    <VerticalStackLayout Spacing="16">
                        <Label Text="SfButton &amp; SfChip (IDrawable)" FontSize="15" FontAttributes="Bold" TextColor="#0F172A"/>

                        <HorizontalStackLayout Spacing="10">
                            <sfBtn:SfButton Text="Primary SfButton" WidthRequest="155" HeightRequest="42"
                                            Background="#4F46E5" TextColor="White" CornerRadius="10"/>
                            <sfBtn:SfButton Text="Outlined" WidthRequest="120" HeightRequest="42"
                                            Background="White" TextColor="#4F46E5" Stroke="#4F46E5" StrokeThickness="1.5" CornerRadius="10"/>
                        </HorizontalStackLayout>

                        <HorizontalStackLayout Spacing="10">
                            <sfChip:SfChip Text="Tokens" WidthRequest="96" HeightRequest="34" Background="#EEF2FF" TextColor="#3730A3" Stroke="#C7D2FE"/>
                            <sfChip:SfChip Text="Material 3" WidthRequest="110" HeightRequest="34" Background="#ECFDF5" TextColor="#065F46" Stroke="#A7F3D0"/>
                            <sfChip:SfChip Text="Skia Drawn" WidthRequest="112" HeightRequest="34" Background="#FEF3C7" TextColor="#92400E" Stroke="#FDE68A"/>
                        </HorizontalStackLayout>

                        <Label Text="SfTextInputLayout (Outlined Container)" FontSize="13" TextColor="#64748B"/>
                        <sfInput:SfTextInputLayout Hint="Component Token" ContainerType="Outlined" OutlineCornerRadius="8" HeightRequest="64">
                            <Entry Text="SfButton.Primary.Fill"/>
                        </sfInput:SfTextInputLayout>
                    </VerticalStackLayout>
                </Border>

                <Border Grid.Column="1" BackgroundColor="White" Stroke="#E2E8F0" StrokeThickness="1"
                        StrokeShape="RoundRectangle 14" Padding="20" VerticalOptions="Start">
                    <VerticalStackLayout Spacing="18">
                        <Label Text="SfLinearProgressBar &amp; SfCircularProgressBar" FontSize="15" FontAttributes="Bold" TextColor="#0F172A"/>

                        <Label Text="Linear Progress (74%)" FontSize="12" TextColor="#64748B"/>
                        <sfProg:SfLinearProgressBar Progress="74" TrackHeight="10" ProgressHeight="10"
                                                    TrackCornerRadius="5" ProgressCornerRadius="5"
                                                    TrackFill="#E2E8F0" ProgressFill="#4F46E5" HeightRequest="18"/>

                        <Label Text="Circular Progress Gauges (82% / 58%)" FontSize="12" TextColor="#64748B"/>
                        <HorizontalStackLayout Spacing="26" HorizontalOptions="Center">
                            <sfProg:SfCircularProgressBar Progress="82" WidthRequest="120" HeightRequest="120"
                                                          TrackFill="#E2E8F0" ProgressFill="#10B981"
                                                          TrackThickness="10" ProgressThickness="10"
                                                          ProgressRadiusFactor="0.85" TrackRadiusFactor="0.85"/>
                            <sfProg:SfCircularProgressBar Progress="58" WidthRequest="120" HeightRequest="120"
                                                          TrackFill="#E2E8F0" ProgressFill="#F59E0B"
                                                          TrackThickness="10" ProgressThickness="10"
                                                          ProgressRadiusFactor="0.85" TrackRadiusFactor="0.85"/>
                        </HorizontalStackLayout>
                    </VerticalStackLayout>
                </Border>
            </Grid>
        </Grid>
        """;

    var root = engine.LoadXaml<Grid>(sfXaml);
    var artifact = engine.RenderView("syncfusion_toolkit", "sf_showcase", root, opts, outputDir);
    artifacts.Add(artifact);
    Console.WriteLine($"  -> {artifact.PngPath} ({artifact.PixelWidth}x{artifact.PixelHeight}, {artifact.NodeCount} nodes, {artifact.Timings?.TotalMs}ms, sha={artifact.PixelSha256})");
}

// =========================================================================
// 5. CommunityToolkit.Maui + SKCanvasView + UraniumUI MaterialSymbols FontImageSource
//    Tests embedded .ttf FontImageSource icon loading, SKCanvasView OnPaintSurface,
//    CommunityToolkit AvatarView/Expander/UniformItemsLayout, TextTransform, LineBreakMode, ZIndex!
// =========================================================================
{
    Console.WriteLine("[MAUI] Rendering CommunityToolkit.Maui + SKCanvasView + MaterialSymbols [iOS, Light]...");
    // Touch MaterialSymbols and CommunityToolkit.Maui assemblies so XmlnsDefinition & embedded fonts are loaded
    _ = typeof(UraniumUI.Icons.MaterialSymbols.MaterialOutlined);
    _ = typeof(CommunityToolkit.Maui.Views.AvatarView);

    var opts = new HeadlessRenderOptions(
        Width: 980,
        Height: 590,
        DpiScale: 1.5,
        Theme: TargetTheme.Light,
        Profile: PlatformProfileKind.MauiIos,
        BackgroundHex: "#F8FAFC"
    );
    engine.ConfigureEnvironment(opts);

    string toolkitXaml = """
        <Grid xmlns="http://schemas.microsoft.com/dotnet/2021/maui"
              xmlns:x="http://schemas.microsoft.com/winfx/2009/xaml"
              xmlns:toolkit="clr-namespace:CommunityToolkit.Maui.Views;assembly=CommunityToolkit.Maui"
              xmlns:toolkitLayouts="clr-namespace:CommunityToolkit.Maui.Layouts;assembly=CommunityToolkit.Maui"
              xmlns:skia="clr-namespace:SkiaSharp.Views.Maui.Controls;assembly=SkiaSharp.Views.Maui.Controls"
              xmlns:ms="clr-namespace:UraniumUI.Icons.MaterialSymbols;assembly=UraniumUI.Icons.MaterialSymbols"
              Padding="28" RowDefinitions="Auto,*" RowSpacing="20">

            <VerticalStackLayout Grid.Row="0" Spacing="4">
                <Label Text="CommunityToolkit.Maui + SKCanvasView + MaterialSymbols" FontSize="22" FontAttributes="Bold" TextColor="#0F172A"/>
                <Label Text="Embedded .ttf FontImageSource glyphs, direct SKCanvasView OnPaintSurface, AvatarView, UniformItemsLayout, and TextTransform"
                       FontSize="12" TextColor="#475569"/>
            </VerticalStackLayout>

            <Grid Grid.Row="1" ColumnDefinitions="*,*" ColumnSpacing="20">
                <Border Grid.Column="0" BackgroundColor="White" Stroke="#E2E8F0" StrokeThickness="1"
                        StrokeShape="RoundRectangle 14" Padding="20" VerticalOptions="Start">
                    <VerticalStackLayout Spacing="16">
                        <Label Text="CommunityToolkit.Maui Controls" FontSize="15" FontAttributes="Bold" TextColor="#0F172A"/>

                        <HorizontalStackLayout Spacing="14" VerticalOptions="Center">
                            <toolkit:AvatarView Text="AL" BackgroundColor="#6366F1" TextColor="White" WidthRequest="46" HeightRequest="46" CornerRadius="23" BorderWidth="0"/>
                            <toolkit:AvatarView Text="GH" BackgroundColor="#0EA5E9" TextColor="White" WidthRequest="46" HeightRequest="46" CornerRadius="23" BorderWidth="0"/>
                            <toolkit:AvatarView Text="KT" BackgroundColor="#10B981" TextColor="White" WidthRequest="46" HeightRequest="46" CornerRadius="12" BorderWidth="0"/>
                            <VerticalStackLayout Spacing="2" VerticalOptions="Center">
                                <Label Text="uppercase transform badge" TextTransform="Uppercase" FontSize="11" FontAttributes="Bold" TextColor="#4F46E5"/>
                                <Label Text="Long label text that automatically truncates cleanly with an ellipsis at the tail edge"
                                       LineBreakMode="TailTruncation" WidthRequest="210" FontSize="12" TextColor="#475569"/>
                            </VerticalStackLayout>
                        </HorizontalStackLayout>

                        <Label Text="MaterialSymbols Embedded FontImageSource Icons" FontSize="13" FontAttributes="Bold" TextColor="#334155"/>
                        <toolkitLayouts:UniformItemsLayout MaxRows="1" MaxColumns="6">
                            <Image WidthRequest="34" HeightRequest="34">
                                <Image.Source><FontImageSource FontFamily="MaterialOutlined" Glyph="{x:Static ms:MaterialOutlined.Home}" Color="#2563EB" Size="28"/></Image.Source>
                            </Image>
                            <Image WidthRequest="34" HeightRequest="34">
                                <Image.Source><FontImageSource FontFamily="MaterialOutlined" Glyph="{x:Static ms:MaterialOutlined.Search}" Color="#7C3AED" Size="28"/></Image.Source>
                            </Image>
                            <Image WidthRequest="34" HeightRequest="34">
                                <Image.Source><FontImageSource FontFamily="MaterialOutlined" Glyph="{x:Static ms:MaterialOutlined.Palette}" Color="#EC4899" Size="28"/></Image.Source>
                            </Image>
                            <Image WidthRequest="34" HeightRequest="34">
                                <Image.Source><FontImageSource FontFamily="MaterialOutlined" Glyph="{x:Static ms:MaterialOutlined.Check_circle}" Color="#10B981" Size="28"/></Image.Source>
                            </Image>
                            <Image WidthRequest="34" HeightRequest="34">
                                <Image.Source><FontImageSource FontFamily="MaterialOutlined" Glyph="{x:Static ms:MaterialOutlined.Settings}" Color="#F59E0B" Size="28"/></Image.Source>
                            </Image>
                            <Image WidthRequest="34" HeightRequest="34">
                                <Image.Source><FontImageSource FontFamily="MaterialOutlined" Glyph="{x:Static ms:MaterialOutlined.Bolt}" Color="#EF4444" Size="28"/></Image.Source>
                            </Image>
                        </toolkitLayouts:UniformItemsLayout>

                        <toolkit:Expander IsExpanded="True">
                            <toolkit:Expander.Header>
                                <Border BackgroundColor="#F1F5F9" StrokeShape="RoundRectangle 8" Padding="12,8">
                                    <Label Text="CommunityToolkit Expander (Expanded)" FontSize="13" FontAttributes="Bold" TextColor="#0F172A"/>
                                </Border>
                            </toolkit:Expander.Header>
                            <Border Padding="12,10">
                                <Label Text="CommunityToolkit.Maui AvatarView, UniformItemsLayout, and Expander all lay out and paint headlessly." FontSize="12" TextColor="#475569"/>
                            </Border>
                        </toolkit:Expander>
                    </VerticalStackLayout>
                </Border>

                <Border Grid.Column="1" BackgroundColor="White" Stroke="#E2E8F0" StrokeThickness="1"
                        StrokeShape="RoundRectangle 14" Padding="20" VerticalOptions="Start">
                    <VerticalStackLayout Spacing="14">
                        <Label Text="SKCanvasView (Direct SkiaSharp OnPaintSurface)" FontSize="15" FontAttributes="Bold" TextColor="#0F172A"/>
                        <skia:SKCanvasView x:Name="SkiaChart" WidthRequest="390" HeightRequest="260"/>
                        <Label Text="Any SkiaSharp-based MAUI kit (Microcharts, LiveChartsCore, Material.Components) renders directly onto our Skia surface."
                               FontSize="12" TextColor="#64748B"/>
                    </VerticalStackLayout>
                </Border>
            </Grid>
        </Grid>
        """;

    var root = engine.LoadXaml<Grid>(toolkitXaml);
    var skiaChart = root.FindByName<SkiaSharp.Views.Maui.Controls.SKCanvasView>("SkiaChart");
    skiaChart.PaintSurface += (_, e) =>
    {
        var c = e.Surface.Canvas;
        int w = e.Info.Width, h = e.Info.Height;
        using var bg = new SkiaSharp.SKPaint { Color = new SkiaSharp.SKColor(0xF8, 0xFA, 0xFC), IsAntialias = true };
        c.DrawRoundRect(new SkiaSharp.SKRect(0, 0, w, h), 12, 12, bg);

        float[] vals = [0.68f, 0.92f, 0.78f, 0.98f, 0.85f, 0.95f];
        string[] labels = ["WPF-UI", "Material", "MahApps", "Handy", "Uranium", "Syncf."];
        SkiaSharp.SKColor[] colors =
        [
            new(0x25, 0x63, 0xEB), new(0x7C, 0x3A, 0xED), new(0x0D, 0x94, 0x88),
            new(0xF5, 0x9E, 0x0B), new(0x10, 0xB9, 0x81), new(0x4F, 0x46, 0xE5)
        ];
        float barW = (w - 60f) / vals.Length;
        using var font = new SkiaSharp.SKFont(SkiaSharp.SKTypeface.Default, 12f) { Edging = SkiaSharp.SKFontEdging.Antialias };
        using var txtPaint = new SkiaSharp.SKPaint { Color = new SkiaSharp.SKColor(0x33, 0x41, 0x55), IsAntialias = true };
        for (int i = 0; i < vals.Length; i++)
        {
            float bh = (h - 70f) * vals[i];
            float x = 30f + i * barW + 8f;
            float y = h - 38f - bh;
            using var bar = new SkiaSharp.SKPaint { Color = colors[i], IsAntialias = true };
            c.DrawRoundRect(new SkiaSharp.SKRect(x, y, x + barW - 16f, h - 38f), 6, 6, bar);
            c.DrawText(labels[i], x + (barW - 16f) / 2f, h - 16f, SkiaSharp.SKTextAlign.Center, font, txtPaint);
            c.DrawText($"{(int)(vals[i] * 100)}%", x + (barW - 16f) / 2f, y - 6f, SkiaSharp.SKTextAlign.Center, font, txtPaint);
        }
    };

    var artifact = engine.RenderView("community_skia", "toolkit_skcanvas_icons", root, opts, outputDir);
    artifacts.Add(artifact);
    Console.WriteLine($"  -> {artifact.PngPath} ({artifact.PixelWidth}x{artifact.PixelHeight}, {artifact.NodeCount} nodes, {artifact.Timings?.TotalMs}ms, sha={artifact.PixelSha256})");
}

ArtifactSerializer.WriteManifest(Path.Combine(outputDir, "manifest.json"), artifacts);
Console.WriteLine($"[MAUI] Done! Wrote {artifacts.Count} headless renders to {outputDir}");
