# Hydrogen Player 插件接口 1.1

适用于 Hydrogen Player 0.1.0.22。扩展在宿主进程内运行，拥有当前用户权限。只启用可信扩展，发生崩溃时可能影响整个播放器。

## 项目结构

```text
Source/
  plugins/Abstractions/                  插件契约程序集
  HydrogenPlayer_NET10/Plugins/          宿主发现、加载、配置和事件适配
  plugins/Wallpaper/                     画境和设置示例
  plugins/PlaybackInsights/              听歌统计
  plugins/PackExtension.targets          生成离线扩展包
  plugins/NowPlayingFilePlugin/          播放信息导出示例
  tests/PlaybackInsights.Smoke/          听歌统计测试
  docs/Plugin-API.md                     本文档
```

插件只应引用 `HydrogenPlayer.Plugins.Abstractions`，不要引用 `HydrogenPlayer.exe`、`App`、`MusicLibraryService` 或 `PlaybackService`。

## 从示例生成一个包

在 `Source` 目录构建示例。只编译扩展时无需构建播放器。

```powershell
dotnet build .\plugins\NowPlayingFilePlugin\NowPlayingFilePlugin.csproj -c Release
```

1. 得到 `plugins\NowPlayingFilePlugin\obj\bundles\Release\NowPlayingFilePlugin.hpplugin`。
2. 在「插件中心 → 从文件安装」选择该包，核对作者、ID 和版本，再点「安装」。安装完成后需要手动启用。已安装同 ID 时会拒绝覆盖。
3. 启用后切换歌曲，点「打开目录」查看 `now-playing.txt`。默认只输出标题与歌手。

也可将包放进播放器旁的 `Extensions` 目录，进入插件中心刷新即可出现在离线列表中。这里仅扫描 `.hpplugin`。内置包与用户已经安装的副本各自独立。

## 开发自己的扩展

复制示例到 `Source/plugins/MyPlugin`。重命名项目和代码，给 `PluginAttribute` 和 `plugin.json` 指定相同的新 ID，修改名称、作者和主 DLL 文件名。沿用示例的契约引用和打包目标即可。下列片段位于项目的 `Project` 元素内，图片声明按需添加。

```xml
<ItemGroup>
  <ProjectReference Include="../Abstractions/HydrogenPlayer.Plugins.Abstractions.csproj" />
  <ExtensionAsset Include="preview.svg" />
</ItemGroup>
<Import Project="../PackExtension.targets" />
```

以 `Release` 编译后，在项目的 `obj/bundles/Release` 中找到扩展包。这个目标把主 DLL、清单及显式声明的资源放在压缩包根目录。对带子目录的私有依赖，请自行按下文的目录结构组装 ZIP。发布扩展时只需分发包。希望随主程序内置时，再照着播放器项目中的 `ProjectReference` 与 `Content` 添加构建和复制规则。

## 1.1 可选接口

旧扩展可以继续只实现 `IHydrogenPlayerPlugin`。三个新接口都可选，定义在 [PluginContributions.cs](../plugins/Abstractions/PluginContributions.cs)。

| 接口 | 播放器调用方式 |
| --- | --- |
| `IPluginPreferences` | 从 `GetOptions(bool chinese)` 生成设置控件。宿主写入设置后调用 `SettingsChanged()`。请使用稳定且互不重复的键，读取时采用与控件相同的默认值。 |
| `IPluginSummary` | 详情页打开时读取 `GetSummary(bool chinese)`，每两秒更新一次。适合简短统计或输出位置。 |
| `IBackdropProvider` | `GetBackdrop(string? currentCoverPath)` 返回本地图片绝对路径和 0 到 1 的不透明度，宿主显示时最多使用 0.8。可在返回的 `Backdrop` 上设置可选属性 `Blur`（0 到 100，默认 0），对位图背景应用实时模糊；SVG 保持矢量清晰。无可用图片时可以返回 null。详情页预览会传入 null 封面。 |

设置控件支持 `ToggleOption`、`RangeOption` 和 `PictureOption`，值分别为布尔、整数和相对文件名。图片由宿主管理副本，请使用 `context.PluginDirectory` 定位。选图支持 PNG、JPEG、WebP 和 BMP，上限 32 MiB 和 8000 万像素。可参考 [画境](../plugins/Wallpaper)。让回调尽快返回，并在 `Dispose()` 释放事件、计时器和文件句柄。

## 数据目录

插件目录复用播放器现有数据根目录：

| 运行方式 | 数据根目录 |
| --- | --- |
| 便携版 | `Portable\Data` |
| MSIX / 普通安装 | `%LOCALAPPDATA%\HydrogenPlayer` |
| 环境变量覆盖 | `HYDROGEN_PLAYER_DATA_DIR` 指定的目录 |

插件安装目录为 `<数据根目录>\Plugins\<插件目录>`。宿主配置保存在 `<数据根目录>\Plugins\plugins.json`。

各扩展的独立设置保存在其目录下的 `settings.json`。卸载后，文件归档到 `<数据根目录>\RemovedPlugins\<原目录名>-<唯一编号>`。如要沿用原设置，停用新副本并将原设置及相关图片等数据复制回去，再启用。

## 插件清单

每个插件目录必须包含 `plugin.json`：

```json
{
  "schemaVersion": 1,
  "id": "sample.now-playing-file",
  "name": "Now Playing File",
  "version": "1.0.0",
  "author": "DilpChen",
  "description": "Writes the current track and playback state to now-playing.txt.",
  "assembly": "NowPlayingFilePlugin.dll",
  "apiVersion": "1.1",
  "nameZh": "正在播放导出",
  "descriptionZh": "导出当前歌曲信息。",
  "category": "tools",
  "platforms": ["win-x64"]
}
```

可选字段 `type` 用于显式指定插件类的完整名称。未指定时，宿主会查找带有匹配 `PluginAttribute.Id` 的实现。

支持外观 `appearance`、统计 `insights` 和工具 `tools` 分类。可选 `preview` 为根目录 SVG 文件名，包内预览图最大 512 KiB。

氢实验室读取现有的 `category` 字段。启用的 `appearance` 对应氧、`insights` 对应碳、`tools` 对应氮。未指定或未识别的类别按工具显示。同一类别有多个插件时，只有最后一个停用后才会移除该元素。这个展示功能不改变插件接口或生命周期。

### 清单要求

- `schemaVersion` 当前必须为 `1`。
- `apiVersion` 支持 `1.0` 与 `1.1`。
- `platforms` 必须包含 `win-x64`。
- `assembly` 必须是插件目录内的相对文件名，禁止目录跳转。
- 插件 ID 必须唯一。文件安装要求以英文字母或数字开头，只含英文字母、数字、点、下划线或连字符，总长最多 96 个字符，不能是 Windows 保留设备名或以点结尾。
- 插件类必须实现 `IHydrogenPlayerPlugin` 并具有公共无参构造函数。

## 实现插件

```csharp
using HydrogenPlayer.Plugins.Abstractions;

[Plugin("sample.my-plugin", "My Plugin", "1.0.0", Description = "Example plugin.")]
public sealed class MyPlugin : IHydrogenPlayerPlugin
{
    private IPluginContext _context = null!;

    public void Initialize(IPluginContext context)
    {
        _context = context;
        context.Log.Info("Initialized.");
        context.TrackChanged += OnTrackChanged;
        context.PlaybackStateChanged += OnPlaybackStateChanged;
        context.LibraryChanged += OnLibraryChanged;
    }

    public void Dispose()
    {
        _context.TrackChanged -= OnTrackChanged;
        _context.PlaybackStateChanged -= OnPlaybackStateChanged;
        _context.LibraryChanged -= OnLibraryChanged;
    }

    private void OnTrackChanged(object? sender, TrackChangedEventArgs e)
    {
        _context.Log.Info($"Track: {e.Track?.Title ?? "none"}");
    }

    private void OnPlaybackStateChanged(object? sender, PlaybackStateChangedEventArgs e)
    {
        // e.Snapshot is an immutable copy.
    }

    private void OnLibraryChanged(object? sender, LibraryChangedEventArgs e)
    {
        // e.TrackCount and e.PlaylistCount are current counts.
    }
}
```

## 上下文 API

`IPluginContext` 提供：

- `HostVersion`：宿主版本。
- `DataDirectory`：播放器数据根目录。
- `PluginDirectory`：当前插件目录。
- `Log`：写入插件目录 `plugin.log`。
- `Settings`：JSON 持久化的插件独立设置。
- `Library`：当前歌曲的只读快照。
- `Playback`：当前播放状态快照。
- `TrackChanged`：当前歌曲变化。
- `PlaybackStateChanged`：播放、暂停、音量、随机和循环状态变化。
- `LibraryChanged`：音乐库内容变化。
- `PlaybackError`：播放错误。

快照类型包括 `TrackInfo`、`PlaybackSnapshot` 和对应事件参数。插件不能通过上下文修改宿主对象。

## 生命周期与线程

- 插件在音乐库初始化完成后加载。
- 每个插件使用独立 `AssemblyLoadContext`，私有依赖从插件目录解析。
- 契约程序集与宿主共享，保证接口类型一致。
- 事件回调目前由宿主 UI 线程触发；插件应快速处理，耗时工作放到自己的后台任务。
- 单个插件的加载、初始化、事件或释放异常会被记录，不会阻断其他插件。
- 宿主关闭和语言切换重启时会释放插件。

## 依赖与打包

插件目录可以包含私有托管依赖、`.deps.json` 和 `runtimes\win-x64\native` 原生文件。不要复制 .NET/Windows App SDK 运行库或宿主 EXE。

扩展包是 ZIP 文件，根目录必须直接包含 `plugin.json`，无需嵌套目录。最多 256 个条目，解压后合计不超过 64 MiB，清单不超过 64 KiB。请勿混入共享契约 DLL、设置、日志或个人数据。

```text
<压缩包根目录>/
  plugin.json
  <Plugin>.dll
  <Plugin>.deps.json
  <private dependencies>
  runtimes/win-x64/native/...
```

## 当前限制

- 宿主提供设置控件、摘要和背景。当前不支持自定义整页 UI、命令面板或进程隔离。
- 插件以当前用户完全权限运行。
- 原生 DLL 在进程中按名称加载，不受 AssemblyLoadContext 隔离。
- 复杂插件建议在启用前备份数据目录，并只安装可信来源的插件。

## Playback Insights 插件

`plugins/PlaybackInsights` 是第一个完整统计插件，演示了当前接口的典型用法：

- 通过 `TrackChanged` 识别歌曲切换。
- 通过 `PlaybackStateChanged` 开始和停止计时。
- 达到 `MinimumPlaySeconds` 后增加播放次数。
- 将结果写入 `stats.json`、`play-history.jsonl` 和 `summary.txt`。
- 存储失败不会导致宿主或插件崩溃。

可使用以下命令运行统计逻辑测试：

```powershell
dotnet run --project .\tests\PlaybackInsights.Smoke\PlaybackInsights.Smoke.csproj -c Release
```
