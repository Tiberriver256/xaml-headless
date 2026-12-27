namespace XamlHeadless.Core;

public sealed record CalibrationSceneSpec(
    string SceneId,
    string Framework,
    PlatformProfileKind Profile,
    TargetTheme Theme,
    int Width,
    int Height,
    double DpiScale,
    string Xaml
);

/// <summary>
/// Shared deterministic XAML calibration scenes rendered on both Linux headless and native OS
/// runners (such as Windows WPF) to track cross-OS layout IoU and perceptual SSIM drift.
/// </summary>
public static class CalibrationSceneDefinitions
{
    public static IReadOnlyList<CalibrationSceneSpec> WpfScenes { get; } =
    [
        new CalibrationSceneSpec(
            SceneId: "wpf_layout_grid_stack_light",
            Framework: "WPF",
            Profile: PlatformProfileKind.WpfWindows,
            Theme: TargetTheme.Light,
            Width: 640,
            Height: 360,
            DpiScale: 1.0,
            Xaml: """
            <Grid xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                  xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
                  x:Name="CalGridRoot" Background="#FFF8FAFC">
              <Grid.RowDefinitions>
                <RowDefinition Height="64"/>
                <RowDefinition Height="*"/>
                <RowDefinition Height="48"/>
              </Grid.RowDefinitions>
              <Border x:Name="HeaderBar" Grid.Row="0" Background="#FF0F172A" Padding="20,14">
                <TextBlock x:Name="HeaderTitle" Text="Calibration Layout Grid" Foreground="#FFFFFFFF" FontSize="20" FontWeight="SemiBold" VerticalAlignment="Center"/>
              </Border>
              <Grid Grid.Row="1" Margin="20">
                <Grid.ColumnDefinitions>
                  <ColumnDefinition Width="*"/>
                  <ColumnDefinition Width="16"/>
                  <ColumnDefinition Width="2*"/>
                </Grid.ColumnDefinitions>
                <Border x:Name="LeftCard" Grid.Column="0" Background="#FFFFFFFF" BorderBrush="#FFCBD5E1" BorderThickness="1" CornerRadius="8" Padding="14">
                  <StackPanel>
                    <TextBlock x:Name="SidebarLabel" Text="Sidebar" FontSize="15" FontWeight="Bold" Foreground="#FF1E293B" Margin="0,0,0,10"/>
                    <Rectangle x:Name="AccentBar" Height="10" Fill="#FF2563EB" RadiusX="4" RadiusY="4" Margin="0,0,0,10"/>
                    <Rectangle x:Name="SecondaryBar" Height="10" Fill="#FF10B981" RadiusX="4" RadiusY="4"/>
                  </StackPanel>
                </Border>
                <Border x:Name="MainCard" Grid.Column="2" Background="#FFFFFFFF" BorderBrush="#FFCBD5E1" BorderThickness="1" CornerRadius="8" Padding="16">
                  <StackPanel>
                    <TextBlock x:Name="MainHeading" Text="Primary Surface" FontSize="16" FontWeight="SemiBold" Foreground="#FF0F172A" Margin="0,0,0,8"/>
                    <TextBlock x:Name="MainBody" Text="Deterministic grid and stack layout alignment benchmark." Foreground="#FF475569" FontSize="13" TextWrapping="Wrap" Margin="0,0,0,14"/>
                    <StackPanel Orientation="Horizontal">
                      <Border x:Name="ChipOne" Background="#FFDBEAFE" CornerRadius="6" Padding="10,5" Margin="0,0,8,0">
                        <TextBlock Text="Grid" Foreground="#FF1D4ED8" FontSize="12"/>
                      </Border>
                      <Border x:Name="ChipTwo" Background="#FFDCFCE7" CornerRadius="6" Padding="10,5">
                        <TextBlock Text="StackPanel" Foreground="#FF15803D" FontSize="12"/>
                      </Border>
                    </StackPanel>
                  </StackPanel>
                </Border>
              </Grid>
              <Border x:Name="FooterBar" Grid.Row="2" Background="#FFE2E8F0" Padding="20,0">
                <TextBlock x:Name="FooterText" Text="Status: Ready" Foreground="#FF334155" FontSize="12" VerticalAlignment="Center"/>
              </Border>
            </Grid>
            """),

        new CalibrationSceneSpec(
            SceneId: "wpf_controls_form_light",
            Framework: "WPF",
            Profile: PlatformProfileKind.WpfWindows,
            Theme: TargetTheme.Light,
            Width: 640,
            Height: 360,
            DpiScale: 1.0,
            Xaml: """
            <Border xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                    xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
                    x:Name="FormRoot" Background="#FFF1F5F9" Padding="24">
              <Border x:Name="FormCard" Background="#FFFFFFFF" BorderBrush="#FFCBD5E1" BorderThickness="1" CornerRadius="10" Padding="20">
                <StackPanel>
                  <TextBlock x:Name="FormTitle" Text="Account Preferences" FontSize="18" FontWeight="SemiBold" Foreground="#FF0F172A" Margin="0,0,0,14"/>
                  <TextBox x:Name="EmailBox" Text="designer@example.com" Height="32" Margin="0,0,0,12" Padding="8,4"/>
                  <CheckBox x:Name="NotifyCheck" Content="Enable build notifications" IsChecked="True" Margin="0,0,0,8"/>
                  <RadioButton x:Name="StableRadio" Content="Release channel" IsChecked="True" Margin="0,0,0,12"/>
                  <ProgressBar x:Name="SyncProgress" Value="68" Maximum="100" Height="10" Margin="0,0,0,16"/>
                  <StackPanel Orientation="Horizontal" HorizontalAlignment="Right">
                    <Button x:Name="CancelBtn" Content="Cancel" Width="92" Height="32" Margin="0,0,10,0"/>
                    <Button x:Name="SaveBtn" Content="Save" Width="92" Height="32" Background="#FF2563EB" Foreground="#FFFFFFFF"/>
                  </StackPanel>
                </StackPanel>
              </Border>
            </Border>
            """),

        new CalibrationSceneSpec(
            SceneId: "wpf_controls_form_dark",
            Framework: "WPF",
            Profile: PlatformProfileKind.WpfWindows,
            Theme: TargetTheme.Dark,
            Width: 640,
            Height: 360,
            DpiScale: 1.0,
            Xaml: """
            <Border xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                    xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
                    x:Name="DarkFormRoot" Background="#FF0F172A" Padding="24">
              <Border x:Name="DarkFormCard" Background="#FF1E293B" BorderBrush="#FF334155" BorderThickness="1" CornerRadius="10" Padding="20">
                <StackPanel>
                  <TextBlock x:Name="DarkTitle" Text="Dark Surface Tokens" FontSize="18" FontWeight="SemiBold" Foreground="#FFF8FAFC" Margin="0,0,0,14"/>
                  <Border x:Name="DarkInputBox" Background="#FF0F172A" BorderBrush="#FF475569" BorderThickness="1" CornerRadius="6" Padding="10,7" Margin="0,0,0,12">
                    <TextBlock Text="surface.elevated" Foreground="#FFE2E8F0" FontSize="13"/>
                  </Border>
                  <ProgressBar x:Name="DarkProgress" Value="42" Maximum="100" Height="10" Foreground="#FF38BDF8" Background="#FF334155" Margin="0,0,0,16"/>
                  <StackPanel Orientation="Horizontal" HorizontalAlignment="Right">
                    <Button x:Name="DarkActionBtn" Content="Apply Theme" Width="120" Height="34" Background="#FF38BDF8" Foreground="#FF0F172A"/>
                  </StackPanel>
                </StackPanel>
              </Border>
            </Border>
            """),

        new CalibrationSceneSpec(
            SceneId: "wpf_vector_geometry_light",
            Framework: "WPF",
            Profile: PlatformProfileKind.WpfWindows,
            Theme: TargetTheme.Light,
            Width: 640,
            Height: 360,
            DpiScale: 1.0,
            Xaml: """
            <Grid xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                  xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
                  x:Name="VectorRoot" Background="#FFFFFFFF">
              <Canvas x:Name="VectorCanvas" Width="600" Height="320" ClipToBounds="True">
                <Rectangle x:Name="GradBox" Canvas.Left="24" Canvas.Top="24" Width="240" Height="120" RadiusX="14" RadiusY="14">
                  <Rectangle.Fill>
                    <LinearGradientBrush StartPoint="0,0" EndPoint="1,1">
                      <GradientStop Color="#FF2563EB" Offset="0"/>
                      <GradientStop Color="#FF7C3AED" Offset="1"/>
                    </LinearGradientBrush>
                  </Rectangle.Fill>
                </Rectangle>
                <Ellipse x:Name="OverlapCircle" Canvas.Left="200" Canvas.Top="80" Width="120" Height="120" Fill="#FF10B981" Opacity="0.75" Stroke="#FF065F46" StrokeThickness="3"/>
                <Path x:Name="ChevronPath" Canvas.Left="360" Canvas.Top="40" Stroke="#FF0F172A" StrokeThickness="5" Fill="#FFF59E0B" Data="M 0,40 L 60,0 L 120,40 L 90,110 L 30,110 Z"/>
                <Border x:Name="ClipContainer" Canvas.Left="360" Canvas.Top="180" Width="180" Height="90" Background="#FFF1F5F9" BorderBrush="#FF94A3B8" BorderThickness="2" CornerRadius="10" ClipToBounds="True">
                  <Ellipse Width="220" Height="140" Fill="#FFEF4444" Opacity="0.85"/>
                </Border>
              </Canvas>
            </Grid>
            """),

        new CalibrationSceneSpec(
            SceneId: "wpf_hidpi_typography_2x",
            Framework: "WPF",
            Profile: PlatformProfileKind.WpfWindows,
            Theme: TargetTheme.Light,
            Width: 480,
            Height: 240,
            DpiScale: 2.0,
            Xaml: """
            <Border xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                    xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
                    x:Name="HiDpiRoot" Background="#FFFFFFFF" Padding="24">
              <StackPanel>
                <TextBlock x:Name="DisplayText" Text="2x HiDPI Typography" FontSize="24" FontWeight="Bold" Foreground="#FF0F172A" Margin="0,0,0,8"/>
                <TextBlock x:Name="SubheadText" Text="Validating logical-to-physical pixel scaling at 192 DPI." FontSize="14" Foreground="#FF334155" Margin="0,0,0,16"/>
                <Border x:Name="HairlineBox" BorderBrush="#FF2563EB" BorderThickness="1" CornerRadius="6" Padding="12,8" Background="#FFEFF6FF">
                  <TextBlock x:Name="HairlineLabel" Text="1 DIP border rendered at 2 physical px" FontSize="13" Foreground="#FF1D4ED8"/>
                </Border>
              </StackPanel>
            </Border>
            """)
    ];

    public static IReadOnlyList<CalibrationSceneSpec> MauiScenes { get; } =
    [
        new CalibrationSceneSpec(
            SceneId: "maui_layout_grid_windows_light",
            Framework: ".NET MAUI",
            Profile: PlatformProfileKind.MauiWindows,
            Theme: TargetTheme.Light,
            Width: 640,
            Height: 360,
            DpiScale: 1.0,
            Xaml: """
            <Grid xmlns="http://schemas.microsoft.com/dotnet/2021/maui"
                  xmlns:x="http://schemas.microsoft.com/winfx/2009/xaml"
                  BackgroundColor="#F8FAFC" RowDefinitions="60,*,44" Padding="0">
              <Border Grid.Row="0" BackgroundColor="#0F172A" StrokeThickness="0" Padding="20,12">
                <Label Text="MAUI Calibration Grid" TextColor="#FFFFFF" FontSize="20" FontAttributes="Bold" VerticalTextAlignment="Center"/>
              </Border>
              <Grid Grid.Row="1" ColumnDefinitions="*,2*" ColumnSpacing="16" Padding="20">
                <Border Grid.Column="0" BackgroundColor="#FFFFFF" Stroke="#CBD5E1" StrokeThickness="1" Padding="14">
                  <VerticalStackLayout Spacing="10">
                    <Label Text="Sidebar" FontSize="15" FontAttributes="Bold" TextColor="#1E293B"/>
                    <BoxView HeightRequest="10" Color="#2563EB"/>
                    <BoxView HeightRequest="10" Color="#10B981"/>
                  </VerticalStackLayout>
                </Border>
                <Border Grid.Column="1" BackgroundColor="#FFFFFF" Stroke="#CBD5E1" StrokeThickness="1" Padding="16">
                  <VerticalStackLayout Spacing="8">
                    <Label Text="Primary Surface" FontSize="16" FontAttributes="Bold" TextColor="#0F172A"/>
                    <Label Text="Deterministic MAUI Windows light calibration scene." FontSize="13" TextColor="#475569"/>
                  </VerticalStackLayout>
                </Border>
              </Grid>
              <Border Grid.Row="2" BackgroundColor="#E2E8F0" StrokeThickness="0" Padding="20,0">
                <Label Text="Profile: MauiWindows" TextColor="#334155" FontSize="12" VerticalTextAlignment="Center"/>
              </Border>
            </Grid>
            """),

        new CalibrationSceneSpec(
            SceneId: "maui_controls_android_light",
            Framework: ".NET MAUI",
            Profile: PlatformProfileKind.MauiAndroid,
            Theme: TargetTheme.Light,
            Width: 420,
            Height: 360,
            DpiScale: 1.0,
            Xaml: """
            <VerticalStackLayout xmlns="http://schemas.microsoft.com/dotnet/2021/maui"
                                 xmlns:x="http://schemas.microsoft.com/winfx/2009/xaml"
                                 BackgroundColor="#F1F5F9" Padding="20" Spacing="12">
              <Label Text="Android Material Controls" FontSize="18" FontAttributes="Bold" TextColor="#0F172A"/>
              <Entry Text="mobile@example.com" TextColor="#0F172A" BackgroundColor="#FFFFFF"/>
              <HorizontalStackLayout Spacing="12">
                <Switch IsToggled="True" OnColor="#2563EB"/>
                <CheckBox IsChecked="True" Color="#2563EB"/>
              </HorizontalStackLayout>
              <ProgressBar Progress="0.65" ProgressColor="#2563EB"/>
              <Button Text="Continue" BackgroundColor="#2563EB" TextColor="#FFFFFF" CornerRadius="8"/>
            </VerticalStackLayout>
            """),

        new CalibrationSceneSpec(
            SceneId: "maui_controls_ios_dark",
            Framework: ".NET MAUI",
            Profile: PlatformProfileKind.MauiIos,
            Theme: TargetTheme.Dark,
            Width: 420,
            Height: 360,
            DpiScale: 1.0,
            Xaml: """
            <VerticalStackLayout xmlns="http://schemas.microsoft.com/dotnet/2021/maui"
                                 xmlns:x="http://schemas.microsoft.com/winfx/2009/xaml"
                                 BackgroundColor="#0F172A" Padding="20" Spacing="12">
              <Label Text="iOS Dark Surface" FontSize="18" FontAttributes="Bold" TextColor="#F8FAFC"/>
              <Border BackgroundColor="#1E293B" Stroke="#334155" StrokeThickness="1" Padding="14">
                <VerticalStackLayout Spacing="8">
                  <Label Text="Notification Sync" FontSize="14" TextColor="#E2E8F0"/>
                  <ProgressBar Progress="0.45" ProgressColor="#38BDF8"/>
                </VerticalStackLayout>
              </Border>
              <Button Text="Confirm" BackgroundColor="#38BDF8" TextColor="#0F172A" CornerRadius="10"/>
            </VerticalStackLayout>
            """)
    ];
}
