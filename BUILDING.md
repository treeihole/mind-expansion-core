# 技术构建说明 · MindExpansion.Core（0.5.0）

本文档面向开发者，说明如何从源码构建 `MindExpansion.Core.dll`。普通玩家请直接下载发行安装包并参阅 [README.md](README.md)。

## 前置条件

- Windows + PowerShell 5.1 或更高版本。
- .NET SDK **8.0.428**（目标框架 `net472`，C# 9）。其他 8.0.x SDK 通常可编译，但 DLL 指纹可能存在差异。
- RimWorld **1.6**（用于提供 `RimWorldWin64_Data\Managed` 下的 `Assembly-CSharp.dll` 与 `UnityEngine.*.dll`；本仓库不收录游戏文件）。
- Harmony 1.6 的 `0Harmony.dll`（`brrainz.harmony`）。
- **无需** RimJobWorld 编译期引用（`MindExpansion.Core.csproj` 不引用 `RJW.dll`，可选联动在运行时软桥接）。

## 构建命令

在仓库根目录运行：

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\Tools\Build.ps1
```

若本机未自动探测到依赖，可显式传参：

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\Tools\Build.ps1 `
  -DotNetPath "C:\path\to\dotnet.exe" `
  -RimWorldDir "C:\path\to\RimWorld" `
  -HarmonyPath "C:\path\to\0Harmony.dll"
```

离线构建可附加 `-NuGetFeed "C:\path\to\local-nuget-feed"`（仅需 `Microsoft.NETFramework.ReferenceAssemblies` 与 `Microsoft.NETFramework.ReferenceAssemblies.net472` `1.0.3`）。

## 构建产物与锁定指纹

Release 构建启用确定性输出（`Deterministic=true`、无 PDB、单进程编译）。

| 工程 | 输出路径 | 0.5.0 锁定 SHA-256 |
|---|---|---|
| `MindExpansion.Core` | `MindExpansion_Core/1.6/Assemblies/MindExpansion.Core.dll` | `31C13EE2E7F003BF6BF4FFC270052B09B1278C158D330685C325B2974BD5B8B7` |

> 说明：下游扩展包（石化、污秽与粘腻、侵蚀）的 `Directory.Build.props` 均锁定上述 `PinnedCoreSha256`。文档与 `About.xml` 改动不会改变 DLL 指纹；如无 Core 源码变更，请勿擅自修改下游锁值。

## 常见问题

- **找不到 .NET 8 SDK**：确认 `dotnet --list-sdks` 包含 `8.0.x` 或使用 `-DotNetPath`。
- **找不到 RimWorld / Harmony**：使用 `-RimWorldDir` 与 `-HarmonyPath` 显式传入。
- **公开源码树不含内部测试探针**：本公开源码树仅包含生产工程；`-IncludeTests` 仅适用于包含内部测试目录的开发环境。
