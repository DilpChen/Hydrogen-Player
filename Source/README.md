# Hydrogen Player 开发交接

版本 0.1.0.21，Windows x64。项目使用 C#、WinUI 3、.NET 10 和 Windows App SDK。源码发布输出在 Source\Portable，随包程序在上一级 Portable，两者相互独立；MSIX 使用项目内 Package.appxmanifest 单独打包。

## 插件中心

解决方案中可分别编辑播放器、共享接口、画境、听歌统计和正在播放导出。编译主项目会生成三个 `.hpplugin` 文件并放入输出的 `Extensions` 目录。扩展的实现只依赖共享契约。见 [扩展开发和打包](docs/Plugin-API.md)。随包程序为 Windows x64 便携版；MSIX 使用相同版本号单独打包。

氢实验室使用运行中的插件类别生成化学式。组合规则见 `HydrogenPlayer_NET10/Plugins/PluginChemistry.cs`，图鉴和分子图见 `HydrogenPlayer_NET10/Views/PluginsPage.Lab.cs`。无需修改插件或迁移设置。

## 接力版的使用和数据恢复

- 从播放栏点击定时暂停，或按 Ctrl+T。定时面板显示暂停时刻和剩余时间。上层工作区原版的左侧入口和标题栏倒计时只适用于原版。
- 清理缺失歌曲后，播放队列同步更新。如果移除了当前歌曲，播放器会停在下一首，若已到队尾则停在剩余的最后一首。队列为空时停止播放。
- 从音乐库移除歌曲会保留导入的歌词副本。重新添加歌曲时可能需要到 Data/Lyrics 手动选择原来的歌词。删除本地音频需要在确认框中另行勾选。
- 刷新音乐库会重新扫描已添加的文件夹，并重试没有缩略图的歌曲；“文件位置 → 清理缺失歌曲”用于移除本地文件或所在子目录已不存在的曲目。收藏页和正在播放页的随机播放会打乱整组歌曲，保留全局随机开关原值。
- Data/library.json 保存曲库。保存时还会更新 Data/settings.recovery.json，仅备份设置。损坏文件按内容备份到 Data/library.json.corrupt-*。重建会尽量恢复可读取的条目和偏好。若文件被截断，歌曲和歌单可能无法恢复。定期备份整个 Data 目录，分享软件时排除该目录。

## 从源码构建

在 Windows x64 安装 .NET 10 SDK。已验证 SDK 10.0.300，global.json 允许同一 10.0 的更新功能带。可使用支持 .slnx 和 .NET 10 的 Visual Studio，安装 WinUI 应用开发相关组件。首次构建需要访问 NuGet。建议使用短的本地可写目录。

在本文件所在的 Source 目录打开 PowerShell，依次运行

```powershell
dotnet --version
dotnet build "Hydrogen Player NET10.slnx" -c Release -m:1
dotnet run --project .\HydrogenPlayer_NET10\HydrogenPlayer.csproj -c Release --no-build
dotnet run --project .\PlaybackInsights.Smoke\PlaybackInsights.Smoke.csproj -c Release
.\scripts\Test-Localization.ps1
```

调试运行默认使用 %LOCALAPPDATA%\HydrogenPlayer。若需要隔离开发数据，可在运行前设置当前 PowerShell 会话的环境变量

```powershell
$env:HYDROGEN_PLAYER_DATA_DIR = Join-Path $PWD "Data"
```

此变量优先于便携模式。关闭当前终端可结束本次会话的覆盖。

## 发布修改后的版本

关闭正在运行的开发副本。在 Source 中运行

```powershell
.\scripts\Publish-Portable.ps1
```

脚本将依赖还原到 Source\.packages，在唯一的临时 staging 目录发布，成功后整体替换 Source\Portable。旧文件、Data、缓存和 PDB 不会混入新输出，也不会覆盖上一级随包程序。发布不要求证书；脚本会独立执行 Medium 完整性修正。若文件系统不是 NTFS 或 icacls 失败，会给出明确警告而不是中断发布。

项目已设置 `DebugType=None` 和 `DebugSymbols=false`，发布脚本也显式传入同样属性。发布完成后检查 `icacls Source\Portable\HydrogenPlayer.exe`，应显示 `Mandatory Label\Medium Mandatory Level:(I)(NW)`；如只有警告，可按警告中说明的权限或文件系统原因处理。

若不运行脚本，也可以直接执行

```powershell
dotnet publish .\HydrogenPlayer_NET10\HydrogenPlayer.csproj -c Release -r win-x64 --self-contained true -p:DebugType=None -p:DebugSymbols=false -o .\Portable
Set-Content .\Portable\portable.flag "Hydrogen Player"
# 复用发布/签名脚本中的 Medium 完整性修正；不会执行签名。
. .\scripts\Sign-Publish.ps1
Set-PublishIntegrityLevel -PublishDirectory .\Portable
```

手动命令不会清理旧输出，仅建议在空目录中使用。如需更新随包程序，先退出并备份个人 Data 和 Music，再用干净的 Source\Portable 整体替换上一级 Portable；不要把源码发布目录里的个人数据或测试材料一并替换进去。不要把 .packages、bin、obj 当作源码依赖发送。

签名脚本可选，需自行准备有私钥的代码签名证书。示例命令为 `.\scripts\Sign-Publish.ps1 -PublishDirectory .\Portable -CertificateThumbprint 证书指纹`。签名后也会调用同一个 Medium 完整性修正；该修正失败只警告，不使签名结果失效。本包没有签名密钥、账号或证书。

`DefaultPlayer.Register` 注册当前用户的 ProgID、Capabilities 和 RegisteredApplications；`DefaultPlayer.Unregister` 只清理本应用对应的这些条目，不触碰其他应用注册。通过 `dotnet HydrogenPlayer.dll` 启动时，注册优先使用 `AppContext.BaseDirectory\HydrogenPlayer.exe`，找不到可执行文件会报清晰错误。

## 代码入口

| 路径 | 内容 |
| --- | --- |
| Hydrogen Player NET10.slnx | 解决方案入口 |
| HydrogenPlayer_NET10/HydrogenPlayer.csproj | 目标平台和依赖版本 |
| App.xaml、App.xaml.cs | 主题资源、启动和文件打开 |
| MainWindow.xaml、MainWindow.xaml.cs | 导航、外观、窗口与托盘 |
| MainWindow.Listening.cs、Models/Shortcut.cs | 定时暂停和按键绑定 |
| Views/ | 音乐库、歌词、搜索、设置和快捷键编辑 |
| Controls/ | 播放栏、歌曲列表、画廊 |
| Plugins/ | 插件发现、AssemblyLoadContext 加载、配置与事件适配 |
| ../HydrogenPlayer.Plugins.Abstractions/ | 稳定插件契约程序集 |
| Views/PluginsPage*、MainWindow.Backdrop.cs | 扩展列表、设置与窗口背景 |
| ../plugins/PackExtension.targets | 单独生成离线扩展包 |
| ../plugins/Wallpaper/ | 图片与专辑封面背景 |
| ../samples/NowPlayingFilePlugin/ | 播放信息文本导出 |
| ../plugins/PlaybackInsights/ | 播放次数与收听时长统计插件 |
| Services/ | 播放、导入、歌词、数据保存和默认应用注册 |
| Helpers/ | 封面缓存、主题色、动效和转换器 |
| Models/、Strings/、Assets/ | 数据模型、中英文资源和图标 |

上述项目内路径相对于 HydrogenPlayer_NET10。NuGet 依赖版本以 csproj 为准，第三方材料见上一级 Notices。交接包保留 .gitignore，省略历史记录、个人数据和编译缓存。项目采用 GPL-3.0-only 授权，全文见上一级 LICENSE；第三方组件仍适用各自许可证。

插件开发说明见 [docs/Plugin-API.md](docs/Plugin-API.md)。插件安装在 `<数据目录>\Plugins`，新插件默认禁用，可在左侧栏“插件中心”页面中管理。

## 打包 MSIX

项目根目录的 `HydrogenPlayer_NET10/Package.appxmanifest` 仅在 `WindowsPackageType=MSIX` 时参与构建，普通便携发布仍保持 `WindowsPackageType=None`。MSIX 包使用自包含运行库，不包含 `portable.flag` 和个人 `Data`。

```powershell
dotnet publish .\HydrogenPlayer_NET10\HydrogenPlayer.csproj -c Release -r win-x64 --self-contained true `
  -p:WindowsPackageType=MSIX -p:GenerateAppxPackageOnBuild=true `
  -p:AppxPackageSigningEnabled=false -p:AppxBundle=Never -p:AppxPackageDir=.\Dist\MSIX
```

签名前应将 `Package.appxmanifest` 的 `Identity Publisher` 改为证书主题，例如 `CN=LocalDeveloper`，然后使用 `signtool.exe sign /sha1 <证书指纹> /fd SHA256 /tr http://timestamp.digicert.com /td SHA256 <msix路径>`。签名后可用 `signtool.exe verify /pa /v <msix路径>` 验证。

## 手工回归检查

- 从空库导入两首自有音频，检查切歌、搜索、收藏、队列和重启后恢复。
- 切换深浅主题、模糊和强调色，检查导航图标、滑块、歌词滚动与托盘。
- 录制快捷键并检查重复键拦截。测试定时暂停和播完暂停。
- 退出后移动便携目录，检查文件夹内音乐、封面和歌词路径。移动后如需文件关联，请重新注册。
- 在空数据目录确认能看到三个可安装扩展。选中画境，依次安装、启用、换图、调节不透明度，切换有无封面的曲目并重启检查。
- 从文件安装自编扩展，检查重复 ID 和缺少清单的 ZIP 被拒绝。卸载后检查 RemovedPlugins 归档。
