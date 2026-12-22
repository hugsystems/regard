# Third-party notices

Regard is licensed under the MIT licence (see [LICENSE](LICENSE)). It uses the components below. Each stays under its own licence; the licence texts are in the NuGet packages (and, for the redistributed ones, in the installation folder next to the program files).
The list is made from `dotnet list package --include-transitive` for every project that ships (Regard.Core, Regard.Cli, Regard.Cli.Host, Regard.Localization, Regard.Updates, Regard.App); the licence column comes from the package metadata.

## Shipped with the program

| Component | Version | Licence | Source |
|---|---|---|---|
| ClosedXML | 0.105.0 | MIT | https://github.com/ClosedXML/ClosedXML |
| ClosedXML.Parser | 2.0.0 | MIT | https://github.com/ClosedXML/ClosedXML.Parser |
| CommunityToolkit.Mvvm | 8.4.2 | MIT | https://github.com/CommunityToolkit/dotnet |
| DocumentFormat.OpenXml | 3.1.1 | MIT | https://github.com/dotnet/Open-XML-SDK |
| DocumentFormat.OpenXml.Framework | 3.1.1 | MIT | https://github.com/dotnet/Open-XML-SDK |
| ExcelNumberFormat | 1.1.0 | MIT | https://github.com/andersnm/ExcelNumberFormat |
| Microsoft.Data.Sqlite | 10.0.16 | MIT | https://github.com/dotnet/dotnet |
| Microsoft.Data.Sqlite.Core | 10.0.16 | MIT | https://github.com/dotnet/dotnet |
| Microsoft.Extensions.DependencyInjection | 8.0.1 | MIT | https://github.com/dotnet/runtime |
| Microsoft.Extensions.DependencyInjection.Abstractions | 8.0.2 | MIT | https://github.com/dotnet/runtime |
| Microsoft.Web.WebView2 | 1.0.3719.77 | BSD-3-Clause | https://aka.ms/webview |
| Microsoft.WindowsAppSDK.Base | 2.7.2 | Microsoft Software License Terms (see the package) | https://github.com/microsoft/windowsappsdk |
| Microsoft.WindowsAppSDK.Foundation | 2.7.2 | Microsoft Software License Terms (see the package) | https://aka.ms/windowsappsdk |
| Microsoft.WindowsAppSDK.InteractiveExperiences | 2.7.2 | Microsoft Software License Terms (see the package) | https://aka.ms/windowsappsdk |
| Microsoft.WindowsAppSDK.WinUI | 2.7.2 | Microsoft Software License Terms (see the package) | https://github.com/microsoft/windowsappsdk |
| RBush.Signed | 4.0.0 | MIT | https://github.com/viceroypenguin/RBush |
| SixLabors.Fonts | 1.0.0 | Apache-2.0 | https://github.com/SixLabors/Fonts |
| SQLitePCLRaw.bundle_e_sqlite3 | 2.1.14 | Apache-2.0 | https://github.com/ericsink/SQLitePCL.raw |
| SQLitePCLRaw.core | 2.1.14 | Apache-2.0 | https://github.com/ericsink/SQLitePCL.raw |
| SQLitePCLRaw.lib.e_sqlite3 | 2.1.14 | Apache-2.0 | https://github.com/ericsink/SQLitePCL.raw |
| SQLitePCLRaw.provider.e_sqlite3 | 2.1.14 | Apache-2.0 | https://github.com/ericsink/SQLitePCL.raw |
| System.IO.Packaging | 8.0.1 | MIT | https://github.com/dotnet/runtime |
| System.Memory | 4.5.3 | MIT (.NET libraries, https://github.com/dotnet/corefx/blob/master/LICENSE.TXT) | https://dot.net/ |
| Velopack | 1.2.161 | MIT | https://github.com/velopack/velopack |
| WinUIEx | 2.10.0 | MIT | https://github.com/dotMorten/WinUIEx |

Not NuGet packages, but part of the program or its files:

| Component | Licence | Notes |
|---|---|---|
| .NET runtime and libraries (self-contained, win-x64) | MIT | https://github.com/dotnet/runtime |
| SQLite (inside SQLitePCLRaw.lib.e_sqlite3) | Public domain | https://sqlite.org/copyright.html |
| Windows App SDK runtime (inside Microsoft.WindowsAppSDK.*) | Microsoft Software License Terms | The packages carry Microsoft's own licence terms (not MIT). They allow redistribution with the app, which is how the self-contained build ships. See `license.txt` in each package. |
| Velopack (installer, `Update.exe`, update client) | MIT | https://github.com/velopack/velopack (the NuGet package above plus the `vpk` tool used at release time) |
| Inter typeface (SIL Open Font License 1.1) | OFL-1.1 | Used only for the "Regard" lettering of the wordmark images in `docs/branding/` (`regard-wortbild*.svg/.png`), converted to outlines. The font is not embedded in the program and not shipped. https://rsms.me/inter/ and https://openfontlicense.org |
| Segoe UI / Segoe Fluent Icons | Part of Windows | Used from the operating system, not redistributed. |

## Used to build the program (not shipped)

| Component | Version | Licence | Source |
|---|---|---|---|
| Microsoft.Windows.SDK.BuildTools | 10.0.26100.9457 | https://aka.ms/WinSDKLicenseURL | https://aka.ms/WinSDKProjectURL |
| Microsoft.Windows.SDK.BuildTools.MSIX | 1.7.251221100 | Microsoft Software License Terms (see the package) | https://aka.ms/WinSDKProjectURL |

## Used by the tests (not shipped)

| Component | Version | Licence | Source |
|---|---|---|---|
| Microsoft.CodeCoverage | 18.13.0 | MIT | https://github.com/microsoft/vstest |
| Microsoft.NET.Test.Sdk | 18.13.0 | MIT | https://github.com/microsoft/vstest |
| Microsoft.TestPlatform.ObjectModel | 18.13.0 | MIT | https://github.com/microsoft/vstest |
| Microsoft.TestPlatform.TestHost | 18.13.0 | MIT | https://github.com/microsoft/vstest |
| xunit | 2.9.3 | Apache-2.0 | https://github.com/xunit/xunit |
| xunit.abstractions | 2.0.3 | https://raw.githubusercontent.com/xunit/xunit/master/license.txt | https://github.com/xunit/xunit |
| xunit.analyzers | 1.18.0 | Apache-2.0 | https://github.com/xunit/xunit.analyzers |
| xunit.assert | 2.9.3 | Apache-2.0 | https://github.com/xunit/xunit |
| xunit.core | 2.9.3 | Apache-2.0 | https://github.com/xunit/xunit |
| xunit.extensibility.core | 2.9.3 | Apache-2.0 | https://github.com/xunit/xunit |
| xunit.extensibility.execution | 2.9.3 | Apache-2.0 | https://github.com/xunit/xunit |
| xunit.runner.visualstudio | 4.0.2 | Apache-2.0 | https://github.com/xunit/visualstudio.xunit |

## Policy

A new package needs a licence that allows redistribution in a MIT-licensed program with an installer (MIT, Apache-2.0, BSD, Microsoft redistribution terms; no GPL or LGPL). Add it to this file in the same pull request (see [CONTRIBUTING.md](CONTRIBUTING.md)).
