# Hydrogen Player 开发交接

版本 0.1.0.22，Windows x64。项目使用 C#、WinUI 3、.NET 10 和 Windows App SDK。下文命令均在仓库的 `Source` 目录运行。播放器源码、插件和测试由同一份 [解决方案](Hydrogen%20Player%20NET10.slnx) 管理。

## 插件中心

[plugins](plugins) 下的三个插件项目均引用 [Abstractions](plugins/Abstractions) 提供的共享接口。编译主项目会生成三个 `.hpplugin` 文件，放在程序旁的 `Extensions` 目录。宿主从这里发现离线包，把用户选择的插件安装到数据目录的 `Plugins` 子目录。详见 [扩展开发和打包](docs/Plugin-API.md)。

氢实验室使用运行中的插件类别生成化学式。组合规则见 `HydrogenPlayer_NET10/Plugins/PluginChemistry.cs`，图鉴和分子图见 `HydrogenPlayer_NET10/Views/PluginsPage.Lab.cs`。无需修改插件或迁移设置。

## 接力版的使用和数据恢复

- 从播放栏点击定时暂停，或按 Ctrl+T。定时面板显示暂停时刻和剩余时间。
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
.\scripts\Test-PlaybackInsights.ps1
.\scripts\Test-Localization.ps1
.\scripts\Test-Plugins.ps1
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

脚本复用常规构建的 NuGet 缓存，在仓库根目录的 `Dist` 下临时构建，校验程序和三个插件包后生成以下目录。

```text
Dist/HydrogenPlayer-Portable/
├─ 启动播放器.cmd          来自 packaging/portable
├─ 先读我.txt
├─ LICENSE
├─ Notices/
└─ Portable/
   ├─ HydrogenPlayer.exe
   ├─ portable.flag
   ├─ Extensions/          三个离线插件包
   └─ …                    运行依赖
```

发布目录可重复生成，Git 会忽略整个 `Dist`。若目标中已有 `Data` 或 `Music`，脚本会停止。请先退出播放器，把使用过的整包移到仓库外再发布。分发时复制全新的 `HydrogenPlayer-Portable`，同时提供对应版本的源码。日常曲库、歌词、封面和插件设置保存在个人副本的 `Portable\Data` 中，迁移前请备份该目录和自己的音乐。

发布无需证书。可用 `.\scripts\Sign-Publish.ps1 -CertificateThumbprint 证书指纹` 对刚生成的程序签名，需要自备带私钥的代码签名证书。发布和签名脚本均尝试设置 Medium 完整性级别。若遇到权限或文件系统警告，可用 `icacls ..\Dist\HydrogenPlayer-Portable\Portable\HydrogenPlayer.exe` 检查。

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
| Plugins/ | 宿主侧插件发现、加载、配置与事件适配 |
| ../plugins/Abstractions/ | 稳定插件契约程序集 |
| Views/PluginsPage*、MainWindow.Backdrop.cs | 扩展列表、设置与窗口背景 |
| ../plugins/PackExtension.targets | 单独生成离线扩展包 |
| ../plugins/Wallpaper/ | 图片与专辑封面背景 |
| ../plugins/NowPlayingFilePlugin/ | 播放信息文本导出示例 |
| ../plugins/PlaybackInsights/ | 播放次数与收听时长统计插件 |
| ../tests/PlaybackInsights.Smoke/ | 听歌统计测试 |
| Services/ | 播放、导入、歌词、数据保存和默认应用注册 |
| Helpers/ | AppIcons.cs、封面缓存、主题色、动效和转换器 |
| Models/、Strings/、Assets/ | 数据模型、中英文资源和图标 |

前两项相对 `Source`，其余路径相对 `HydrogenPlayer_NET10`。NuGet 依赖版本以 csproj 为准，项目采用 [GPL-3.0-only](../LICENSE) 授权，第三方材料见 [Notices](../Notices)。

插件开发说明见 [docs/Plugin-API.md](docs/Plugin-API.md)。插件安装在 `<数据目录>\Plugins`，新插件默认禁用，可在左侧栏“插件中心”页面中管理。

## 打包 MSIX

项目根目录的 `HydrogenPlayer_NET10/Package.appxmanifest` 仅在 `WindowsPackageType=MSIX` 时参与构建，普通便携发布仍保持 `WindowsPackageType=None`。MSIX 包使用自包含运行库，不包含 `portable.flag` 和个人 `Data`。

```powershell
$msixDir = [IO.Path]::GetFullPath((Join-Path $PWD '..\Dist\MSIX'))
dotnet publish .\HydrogenPlayer_NET10\HydrogenPlayer.csproj -c Release -r win-x64 --self-contained true `
  -p:WindowsPackageType=MSIX -p:GenerateAppxPackageOnBuild=true `
  -p:AppxPackageSigningEnabled=false -p:AppxBundle=Never "-p:AppxPackageDir=$msixDir/"
```

签名前应将 `Package.appxmanifest` 的 `Identity Publisher` 改为证书主题，例如 `CN=LocalDeveloper`，然后使用 `signtool.exe sign /sha1 <证书指纹> /fd SHA256 /tr http://timestamp.digicert.com /td SHA256 <msix路径>`。签名后可用 `signtool.exe verify /pa /v <msix路径>` 验证。

## 手工回归检查

- 从空库导入两首自有音频，检查切歌、搜索、收藏、队列和重启后恢复。
- 切换深浅主题、模糊和强调色，检查导航图标、滑块、歌词滚动与托盘。
- 录制快捷键并检查重复键拦截。测试定时暂停和播完暂停。
- 退出后移动便携目录，检查文件夹内音乐、封面和歌词路径。移动后如需文件关联，请重新注册。
- 在空数据目录确认能看到三个可安装扩展。选中画境，依次安装、启用、换图、调节不透明度，切换有无封面的曲目并重启检查。
- 从文件安装自编扩展，检查重复 ID 和缺少清单的 ZIP 被拒绝。卸载后检查 RemovedPlugins 归档。
