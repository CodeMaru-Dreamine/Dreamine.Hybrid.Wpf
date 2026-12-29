<!--!
\file README.md
Dreamine.Hybrid.Wpf - WPF + BlazorWebView(WebView2) hybrid hosting infrastructure.
\details This README documents architecture, installation, and quick-start usage.
\author Dreamine
\date 2026-02-23
\version 1.0.4
-->

# Dreamine.Hybrid.Wpf

[![CI](https://github.com/CodeMaru-Dreamine/Dreamine.Hybrid.Wpf/actions/workflows/ci.yml/badge.svg)](https://github.com/CodeMaru-Dreamine/Dreamine.Hybrid.Wpf/actions/workflows/ci.yml)
[![Quality Gate](https://sonarcloud.io/api/project_badges/measure?project=CodeMaru-Dreamine_Dreamine.Hybrid.Wpf&metric=alert_status)](https://sonarcloud.io/summary/new_code?id=CodeMaru-Dreamine_Dreamine.Hybrid.Wpf)
[![Security](https://sonarcloud.io/api/project_badges/measure?project=CodeMaru-Dreamine_Dreamine.Hybrid.Wpf&metric=security_rating)](https://sonarcloud.io/summary/new_code?id=CodeMaru-Dreamine_Dreamine.Hybrid.Wpf)
[![Coverage](https://sonarcloud.io/api/project_badges/measure?project=CodeMaru-Dreamine_Dreamine.Hybrid.Wpf&metric=coverage)](https://sonarcloud.io/summary/new_code?id=CodeMaru-Dreamine_Dreamine.Hybrid.Wpf)
[![License](https://img.shields.io/badge/license-MIT-blue.svg)](LICENSE)
[![.NET](https://img.shields.io/badge/.NET-8-512BD4)](https://dotnet.microsoft.com/)
[![WPF](https://img.shields.io/badge/WPF-Windows-0078D4)](https://learn.microsoft.com/dotnet/desktop/wpf/)
[![NuGet](https://img.shields.io/nuget/v/Dreamine.Hybrid.Wpf.svg)](https://www.nuget.org/packages/Dreamine.Hybrid.Wpf)
[![Downloads](https://img.shields.io/nuget/dt/Dreamine.Hybrid.Wpf.svg)](https://www.nuget.org/packages/Dreamine.Hybrid.Wpf)
[![Docs](https://img.shields.io/badge/Docs-dreamine.kr-2596BE)](https://dreamine.kr/libraries?lang=en)
[![Guide](https://img.shields.io/badge/Guide-dreamine.kr-2596BE)](https://dreamine.kr/guide?lang=en)
[![Playground](https://img.shields.io/badge/Playground-dreamine.kr-6F42C1)](https://dreamine.kr/playground?lang=en)
[![Book](https://img.shields.io/badge/Book-MVVM%20Architecture-black)](https://bookk.co.kr/bookStore/69c0f1b41461ec1ae849a0f6)

A **production-minded hybrid hosting layer** that embeds **Blazor UI** inside a **WPF** application via **BlazorWebView (WebView2)**, designed for the Dreamine architecture.

[➡️ 한국어 문서 보기](README_ko.md)

---

## Install 1.0.4 and try it

This branch targets net8.0-windows7.0. Enable WPF in a Windows desktop application. This package requires Windows.

Check that your configured source contains the version below. Before publication, use a local feed containing the build. The NuGet badge links to the published versions.

```sh
dotnet add package Dreamine.Hybrid.Wpf --version 1.0.4
```

### Example

```csharp
using Dreamine.Hybrid.Wpf.Hosting;
using Microsoft.Extensions.Hosting;
using System.Windows;

internal static class Startup
{
    internal static void Run(IHost host) =>
        DreamineWpfHostExtensions.RunDreamineWpfApp<Application>(host);
}
```

```mermaid
flowchart LR
    Desktop --> WpfHost --> Hybrid
```

### Upgrade and release notes

Startup failures preserve the original exception and cleanup failures. The desktop host manages its application-level resources. Keep startup and UI activation on the WPF dispatcher.

No public member was removed. Check the following when migrating.

### Troubleshooting

Check the inner exceptions and WebView2 environment if host startup fails. Use a Windows project with UseWPF enabled. Invoke this method once from the composition root.

## Screenshots

### Embedded Mode
![Embedded Mode](./assets/embedded-mode.png)

### Server Mode (WebView2)
![Server Mode (WebView2)](./assets/server-mode-webview2.png)

### External Browser Access
![External Browser Access](./assets/external-browser-access.png)

---
## What this library is for

If you want to:

- keep your **WPF Shell** (windowing, native controls, device/industrial UI)
- host modern **Blazor components** (dashboard, rich UI, fast iteration)
- integrate in an **MVVM-friendly** way (explicit wiring, no magic)
- avoid common WebView2 pitfalls (cache path issues, init lifecycle)

…then this module is the "hybrid host" piece.

---

## Key Features

- **HybridHostControl**: a WPF `UserControl` that hosts `BlazorWebView`
- **Explicit wiring** (MVVM-friendly): `HostPage`, `RootComponentType`, `RootSelector`, `Services`
- **DI helper**: `AddDreamineHybridWpf()` to register required services in one call
- **Design-time safe**: avoids initializing BlazorWebView in Visual Studio designer
- **Internal WebView2 diagnostics & safe cache path** used by the bundled hosting flow

---

## Requirements

- **.NET**: `net8.0-windows7.0`
- **WPF**: enabled (`<UseWPF>true</UseWPF>`)
- **Packages**:
  - `Microsoft.AspNetCore.Components.WebView.Wpf` 8.x
  - `Microsoft.Web.WebView2` 1.x
- **WebView2 Runtime** installed on the target PC (typically available via Evergreen runtime)

**Project references:**
- `Dreamine.Hybrid` — Core interfaces (e.g. `IHybridMessageBus`)
- Your Blazor component project — the root component type used by `HybridHostControl`

---

## Installation

### Option A) Project reference (recommended for now)

Add a project reference to **Dreamine.Hybrid.Wpf** from your WPF shell project.

```xml
<ItemGroup>
  <ProjectReference Include="..\Dreamine.Hybrid.Wpf\Dreamine.Hybrid.Wpf.csproj" />
</ItemGroup>
```

### Option B) (Future) NuGet

If/when published, install via NuGet and proceed with the same Quick Start steps.

---

## Project Structure

```
Dreamine.Hybrid.Wpf/
├── Controls/
│   ├── HybridHostControl.xaml          # UserControl that hosts BlazorWebView
│   └── HybridHostControl.xaml.cs       # Code-behind: wires HostPage, Services, RootComponent
├── Converters/
│   └── BooleanToVisibilityConverter.cs # bool → Visibility converter (singleton)
├── DependencyInjection/
│   └── ServiceCollectionExtensions.cs  # AddDreamineHybridWpf() extension method
├── Internal/
│   └── WebView2Initializer.cs          # Safe WebView2 creation & offline fallback page
├── Utility/
│   └── DesignTimeGuard.cs              # XAML designer detection helper
└── Dreamine.Hybrid.Wpf.csproj
```

---

## Architecture

```
WPF Shell (Window / UserControl)
│
├── HybridHostControl
│   └── BlazorWebView (WebView2)
│       └── Blazor Root Component (e.g. App.razor)
│
└── IHybridMessageBus (InMemoryHybridMessageBus)
    ↔ shared between WPF ViewModels and Blazor components
```

---

## Quick Start

### 1) Register services (DI)

In your WPF app startup (e.g. `App.xaml.cs`):

```csharp
using Dreamine.Hybrid.Wpf.DependencyInjection;
using Microsoft.Extensions.DependencyInjection;
using System;

public partial class App
{
    private IServiceProvider? _services;

    protected override void OnStartup(System.Windows.StartupEventArgs e)
    {
        base.OnStartup(e);

        var services = new ServiceCollection();
        services.AddDreamineHybridWpf();

        _services = services.BuildServiceProvider();

        new MainWindow().Show();
    }

    public IServiceProvider Services => _services
        ?? throw new InvalidOperationException("ServiceProvider is not initialized.");
}
```

> `AddDreamineHybridWpf()` internally calls `AddWpfBlazorWebView()` and registers:
> `IHybridMessageBus → InMemoryHybridMessageBus` (singleton). In Debug builds, it also enables BlazorWebView developer tools.

---

### 2) Place `HybridHostControl` in XAML

```xml
<Window x:Class="Sample.MainWindow"
        xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
        xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
        xmlns:hybrid="clr-namespace:Dreamine.Hybrid.Wpf.Controls;assembly=Dreamine.Hybrid.Wpf"
        Title="Hybrid Shell" Width="1200" Height="800">
    <Grid>
        <hybrid:HybridHostControl x:Name="HybridHost"
                                  HorizontalAlignment="Stretch"
                                  VerticalAlignment="Stretch"/>
    </Grid>
</Window>
```

---

### 3) Wire up at runtime

```csharp
public partial class MainWindow
{
    public MainWindow()
    {
        InitializeComponent();

        HybridHost.HostPage = "wwwroot/index.html";
        HybridHost.RootSelector = "#app";
        HybridHost.RootComponentType = typeof(MyBlazorApp.App);
        HybridHost.Services = ((App)System.Windows.Application.Current).Services;
    }
}
```

The control auto-initializes on `Loaded` (once only). It throws `InvalidOperationException` if `Services` or `RootComponentType` is not set before load.

---

## Component Reference

### `HybridHostControl`

A WPF `UserControl` that wraps `BlazorWebView`. Configure via properties before the control loads:

| Property | Type | Default | Required | Description |
|---|---|---|---|---|
| `HostPage` | `string` | `"wwwroot/index.html"` | No | Path to the Blazor host HTML file |
| `RootComponentType` | `Type?` | `null` | **Yes** | Blazor root component type |
| `RootSelector` | `string` | `"#app"` | No | CSS selector for the root mount point |
| `Services` | `IServiceProvider?` | `null` | **Yes** | DI container with BlazorWebView registrations |

---

### `BooleanToVisibilityConverter`

Standard `bool → Visibility` converter. Use via singleton in XAML:

```xml
<TextBlock Visibility="{Binding IsVisible,
    Converter={x:Static converters:BooleanToVisibilityConverter.Instance}}" />
```

---

### `DesignTimeGuard`

Exposes `IsInDesignMode` static bool. Useful for XAML triggers or code-behind to suppress runtime logic in the Visual Studio designer.

---

## Design-Time Safety

This library avoids initialization inside the designer:

- `HybridHostControl` checks `DesignerProperties.GetIsInDesignMode(this)` and returns early.
- `DesignTimeGuard.IsInDesignMode` is also available for XAML-side logic.

```xml
<!-- Hide the control in designer to keep XAML editing smooth -->
<hybrid:HybridHostControl
    Visibility="{Binding Source={x:Static local:DesignTimeGuard.IsInDesignMode},
                 Converter={x:Static converters:BooleanToVisibilityConverter.Instance}}"/>
```

---

## WebView2 Safe Cache Path & Diagnostics

The package keeps its WebView2 initialization helper internal so WebView2-specific setup does not become part of the public API surface. The bundled host uses an ASCII-safe cache path under `%LocalAppData%\Dreamine\WebView2Cache` and writes initialization/navigation diagnostics through `Debug.WriteLine`.

For custom low-level `WebView2` hosting, configure `CoreWebView2CreationProperties.UserDataFolder` directly in the application layer.

---

## Roadmap

- Publish to NuGet (versioning + packaging policy)
- Extend service registration options (logging, cache policy, environment-specific config)
- Provide a "host builder" style bootstrap for WPF shell
- Add more samples (message bus bridge, navigation patterns, ViewModel integration)

---

## License

See `LICENSE`.
