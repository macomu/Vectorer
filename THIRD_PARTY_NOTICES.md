# Third-Party Notices

Vectorer is licensed under the **MIT License**. All third-party dependencies used in this project are required to use permissive open-source licenses compatible with MIT distribution.

## Reading the full texts offline

Extract the entire release archive. Open **About Vectorer → Third-party licenses** and select a package and file. The folder button opens the same files on disk. Keep the `licenses/` folder next to the executable when moving the app.

配布アーカイブ全体を展開し、バージョン情報画面の「サードパーティライセンス」でパッケージとファイルを選択してください。アプリを移動するときは、実行ファイルと一緒に `licenses/` フォルダーも移動してください。

## Dependencies

Packaged builds include a `licenses/` folder generated from the runtime dependency manifest for the target platform. The inventory in `licenses/DEPENDENCIES.txt` covers bundled managed and native dependencies and the self-contained .NET runtime. Each entry includes the applicable license text and any upstream third-party notices shipped in the restored package.

| Package | Version | License | Project URL |
| :--- | :--- | :--- | :--- |
| **Avalonia** (11.3.0 packages) | 11.3.0 | MIT | [Upstream license](https://github.com/AvaloniaUI/Avalonia/blob/d6edb46ce04f983892a61d3abf906014d3f5ec8d/licence.md) |
| **Avalonia.Angle.Windows.Natives** (Windows) | 2.1.22045.20230930 | BSD-3-Clause | https://github.com/google/angle |
| **MicroCom.Runtime** | 0.11.0 | MIT | [Upstream license](https://github.com/kekekeks/MicroCom/blob/4b8a38f773c109bad558ee3713d9f16d80776e42/LICENSE) |
| **HarfBuzzSharp** and native assets | 7.3.0.3 | MIT and bundled notices | https://github.com/mono/SkiaSharp |
| **Inter** (font assets bundled by `Avalonia.Fonts.Inter`) | 3.019 | SIL OFL 1.1 | [Upstream license](https://github.com/rsms/inter/blob/0a5106e0b/LICENSE.txt) |
| **SkiaSharp** | 2.88.9 | MIT | https://github.com/mono/SkiaSharp |
| **CommunityToolkit.Mvvm** | 8.4.2 | MIT | https://github.com/CommunityToolkit/dotnet |
| **Tmds.DBus.Protocol** | 0.21.3 | MIT | [Upstream license](https://github.com/tmds/Tmds.DBus/blob/8cb04f66c330b64244e996ff68f685f27f7381a0/COPYING) |
| **.NET runtime** | See `licenses/DEPENDENCIES.txt` | MIT and bundled notices | https://github.com/dotnet/runtime |

### Test dependencies

| Package | Version | License | Project URL |
| :--- | :--- | :--- | :--- |
| **xUnit** (`xunit.*`) | 2.9.3 / 3.0.2 | Apache-2.0 | https://github.com/xunit/xunit |
| **Microsoft.NET.Test.Sdk** | 17.13.0 | MIT | https://github.com/microsoft/vstest |
| **coverlet.collector** | 6.0.4 | MIT | https://github.com/coverlet-coverage/coverlet |

## Policy for Adding New Dependencies

1. **Permissive Licenses Only**: Only packages with `MIT`, `Apache-2.0`, `BSD-2-Clause`, `BSD-3-Clause`, or `ISC` licenses are permitted.
2. **Prohibited Licenses**: `GPL`, `LGPL`, `AGPL`, `SSPL`, or proprietary/commercial-restricted packages are strictly forbidden.
3. **Update Required**: When adding a new package to `Directory.Packages.props`, always verify its license and add an entry to this table.
