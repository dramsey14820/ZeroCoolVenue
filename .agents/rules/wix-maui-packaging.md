# WiX v7 + .NET MAUI Blazor Hybrid (Unpackaged Windows) Packaging Standard

Reusable pipeline guide for packaging an unpackaged `.NET 10+` MAUI Blazor Hybrid Windows desktop application into a single-file per-machine `.msi` installer using **WiX Toolset v7 SDK**.

---

## 1. WiX Project Settings (`Installer.wixproj` & `installer/Directory.Build.props`)

- **Build Prerequisite**: One-time user EULA acceptance on the build machine: `wix eula accept wix7`.
- **WiX SDK**: Use `Sdk="WixToolset.Sdk/7.0.1"`.
- **Output Type**: `<OutputType>Package</OutputType>` to produce an `.msi`.
- **Target Architecture**: `<InstallerPlatform>x64</InstallerPlatform>` to match the `win-x64` publish output and 64-bit Program Files.

```xml
<Project Sdk="WixToolset.Sdk/7.0.1">
  <PropertyGroup>
    <OutputType>Package</OutputType>
    <InstallerPlatform>x64</InstallerPlatform>
  </PropertyGroup>
</Project>
```

- **Isolate WiX from Root C# Analyzers (`installer/Directory.Build.props`)**:
  - Place a `Directory.Build.props` inside `installer/` to isolate the `.wixproj` from C#-only Roslyn analyzer properties in the repo-root `Directory.Build.props` (`Nullable`, `ImplicitUsings`, `EnforceCodeStyleInBuild`, `AnalysisLevel`) while keeping `<TreatWarningsAsErrors>true</TreatWarningsAsErrors>`.

```xml
<Project>
  <PropertyGroup>
    <TreatWarningsAsErrors>true</TreatWarningsAsErrors>
  </PropertyGroup>
</Project>
```

---

## 2. WiX Package Definition (`Package.wxs`)

- **Schema**: `xmlns="http://wixtoolset.org/schemas/v4/wxs"`.
- **Package Metadata**: Set `Id`, `Name`, `Manufacturer`, `Version` (e.g., `1.0.0.0`), a fixed `UpgradeCode` GUID, and `Scope="perMachine"`.
- **In-Place Upgrades**: Include `<MajorUpgrade DowngradeErrorMessage="..." />` to support clean upgrades and block downgrades.
- **Single-File MSI**: Include `<MediaTemplate EmbedCab="yes" />` so the `.cab` is embedded directly inside the `.msi`.
- **Shortcut Icon**: Reference the MAUI-generated `.ico` from resizetizer:
  ```xml
  <Icon Id="<AppId>Icon"
        SourceFile="..\<App>.Maui\obj\Release\net10.0-windows10.0.19041.0\win-x64\resizetizer\r\appicon.ico" />
  ```
- **Install & Start Menu Directories**:
  - `ProgramFiles64Folder` -> `INSTALLFOLDER` (`<App Display Name>`)
  - `ProgramMenuFolder` -> `AppStartMenuFolder` (`<App Display Name>`)
- **File Harvesting & Exclusions**:
  - Harvest `..\<App>.Maui\bin\Release\net10.0-windows10.0.19041.0\win-x64\publish\**` into `INSTALLFOLDER`.
  - **Exclude `**\*.pdb`** so debug symbols are not packaged into the MSI.
  - **Exclude `<App>.Maui.exe.WebView2\**`** so local WebView2 runtime cache/profile files are never packaged into the MSI.
  - **Handle `**\*.mui` cleanly**: Exclude `**\*.mui` during bulk harvesting to avoid duplicate/conflicting localized `.mui` resource files, and explicitly re-include `publish\en-us\**` into `Subdirectory="en-us"` so English `.mui` resources are installed cleanly.
  - *(Optional bundled read-only data)*: Harvest `..\src\Data\**\*.json` (or app seed files) into `INSTALLFOLDER\Data`.
- **Start Menu Shortcut Component**:
  - `<Shortcut>` targeting `[INSTALLFOLDER]<App>.Maui.exe` with `WorkingDirectory="INSTALLFOLDER"`, `Icon="<AppId>Icon"`, `IconIndex="0"`.
  - `<RemoveFolder Id="RemoveStartMenuFolder" On="uninstall" />` for clean uninstall.
  - `<RegistryValue Root="HKCU" Key="Software\<AppId>" Name="Installed" Type="integer" Value="1" KeyPath="yes" />` to satisfy MSI validation (**ICE38 / ICE43**) requiring a registry `KeyPath` on a user-profile Start Menu shortcut.

---

## 3. MAUI Project Settings (`<App>.Maui.csproj`)

- **Unpackaged Self-Contained Windows Mode**: Conditioned on the Windows TFM, set `<WindowsPackageType>None</WindowsPackageType>` and `<WindowsAppSDKSelfContained>true</WindowsAppSDKSelfContained>` so MAUI builds an unpackaged Win32/WinUI app suitable for MSI distribution instead of MSIX.
- **Prevent Duplicate Bundled Data Files in Publish** *(when WiX harvests data directly)*: Set `CopyToPublishDirectory="Never"` while keeping `CopyToOutputDirectory="PreserveNewest"` on bundled data files (e.g., `..\src\Data\**\*.json`) so `dotnet publish` does not duplicate files already harvested by `Package.wxs`.

---

## 4. Runtime Settings Required for Per-Machine (`Program Files`) Installs

Because `Scope="perMachine"` installs into **read-only** `C:\Program Files\<App Display Name>\`, the application MUST never write runtime state next to the `.exe`:

1. **Writable WebView2 User Data Folder (`Platforms/Windows/App.xaml.cs` + `MainPage.xaml.cs`)**:
   - In `Platforms/Windows/App.xaml.cs` (before `InitializeComponent()`), create `%LOCALAPPDATA%\<AppId>\WebView2` and set `Environment.SetEnvironmentVariable("WEBVIEW2_USER_DATA_FOLDER", userDataFolder)`.
   - Also handle `BlazorWebViewInitializing` in `MainPage.xaml.cs` and set `e.UserDataFolder = userDataFolder` as defense-in-depth.
   - Without `WEBVIEW2_USER_DATA_FOLDER` set before WebView2 initializes, unpackaged WinUI 3 WebView2 can ignore `e.UserDataFolder` and attempt to create `<App>.Maui.exe.WebView2` inside read-only `Program Files`, failing silently with a blank window.

   **Reference — `src/<App>.Maui/Platforms/Windows/App.xaml.cs`**:
   ```csharp
   namespace <App>.Maui.WinUI;

   public partial class App : MauiWinUIApplication
   {
       public App()
       {
           // Unpackaged per-machine installs live under read-only Program Files.
           // WinUI 3 WebView2 does not reliably honor BlazorWebViewInitializingEventArgs.UserDataFolder,
           // so redirect WebView2's user data folder via environment variable before any WebView2 initializes.
           var userDataFolder = Path.Combine(
               Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
               "<AppId>",
               "WebView2");
           Directory.CreateDirectory(userDataFolder);
           Environment.SetEnvironmentVariable("WEBVIEW2_USER_DATA_FOLDER", userDataFolder);

           InitializeComponent();
       }

       protected override MauiApp CreateMauiApp() => MauiProgram.CreateMauiApp();
   }
   ```

   **Reference — `src/<App>.Maui/MainPage.xaml.cs` (Defense-in-Depth)**:
   ```csharp
   private static void OnBlazorWebViewInitializing(object? sender, BlazorWebViewInitializingEventArgs e)
   {
   #if WINDOWS
       var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
       var userDataFolder = Path.Combine(localAppData, "<AppId>", "WebView2");
       Directory.CreateDirectory(userDataFolder);
       e.UserDataFolder = userDataFolder;
   #endif
   }
   ```

2. **Writable App Data / SQLite / Seeded Files (`MauiProgram.cs`)**:
   - Store all writable data (SQLite database, user settings, imported/exported state) under `FileSystem.AppDataDirectory` or `%LOCALAPPDATA%\<AppId>\`.
   - If the installer ships read-only seed files under `Path.Combine(AppContext.BaseDirectory, "Data")`, copy them on first startup into the writable app data directory rather than opening them for write in place.

---

## 5. Automated Guardrail Tests (`WindowsPackagingTests.cs`)

Ensure the xUnit packaging test suite verifies that `Platforms/Windows/App.xaml.cs` configures `WEBVIEW2_USER_DATA_FOLDER` under `LocalApplicationData` (and that no MSIX-only APIs such as `Windows.ApplicationModel.Package.Current` or `ApplicationData.Current` are used):

```csharp
var winAppXamlCsContent = File.ReadAllText(
    Path.Combine(mauiDir, "Platforms", "Windows", "App.xaml.cs"));
winAppXamlCsContent.Should().Contain("Environment.SpecialFolder.LocalApplicationData");
winAppXamlCsContent.Should().Contain("WEBVIEW2_USER_DATA_FOLDER");
```

---

## 6. Companion WiX v7 MSI Checklist (Quick Reference)

| Area | Required Setting |
| :--- | :--- |
| `<App>.Maui.csproj` | `<WindowsPackageType>None</WindowsPackageType>` and `<WindowsAppSDKSelfContained>true</WindowsAppSDKSelfContained>` (conditioned on Windows TFM) |
| `Platforms/Windows/App.xaml.cs` | Create `%LOCALAPPDATA%\<AppId>\WebView2` and set `WEBVIEW2_USER_DATA_FOLDER` before `InitializeComponent()` |
| `MainPage.xaml.cs` | Defense-in-depth `BlazorWebViewInitializing` setting `e.UserDataFolder` under `LocalApplicationData` (`#if WINDOWS`) |
| `WindowsPackagingTests.cs` | Assert `Platforms/Windows/App.xaml.cs` contains `Environment.SpecialFolder.LocalApplicationData` and `WEBVIEW2_USER_DATA_FOLDER`, and no MSIX-only APIs are used |
| `installer/Directory.Build.props` | Isolate WiX from C#-only Roslyn analyzer properties while keeping `<TreatWarningsAsErrors>true</TreatWarningsAsErrors>` |
| `*.wixproj` | `Sdk="WixToolset.Sdk/7.0.1"`, `<OutputType>Package</OutputType>`, `<InstallerPlatform>x64</InstallerPlatform>` |
| `Package.wxs` | `Scope="perMachine"`, fixed `UpgradeCode`, `<MajorUpgrade />`, `<MediaTemplate EmbedCab="yes" />`, `ProgramFiles64Folder` -> `INSTALLFOLDER`, exclude `**\*.pdb` and `<App>.Maui.exe.WebView2\**` (and handle `**\*.mui` cleanly if needed), Start Menu `<Shortcut>` with `<RemoveFolder On="uninstall" />` and HKCU `<RegistryValue ... KeyPath="yes" />` (ICE38/ICE43) |
| Build Prerequisite | One-time user EULA acceptance on the build machine: `wix eula accept wix7` |
| Verification | `dotnet build -warnaserror`, `dotnet test`, rebuild `.msi`, install to `C:\Program Files\...`, and confirm the app renders without a blank window and creates `%LOCALAPPDATA%\<AppId>\WebView2` |
