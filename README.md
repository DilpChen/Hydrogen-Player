# Hydrogen Player 0.1.0.22

Windows 10/11 x64 本地音乐播放器。支持文件夹导入、多选、收藏、播放列表、歌词、定时暂停、快捷键、托盘、深浅主题与系统文件关联。可在离线状态下播放音乐和使用随附扩展。

## 0.1.0.22 修复

- **修复 Windows 10 图标显示为空白方框**：界面原先指定了 Windows 11 的 `Segoe Fluent Icons` 字体，Windows 10 默认不提供该字体，缺失字形会回退为方框。现在改用项目随附的微软开源 [Fluent System Icons](https://github.com/microsoft/fluentui-system-icons)，不再依赖系统安装图标字体。
- **内置 Regular 与 Filled 两套字体**：字体文件随程序和便携包一同分发，覆盖普通、悬停、选中、禁用和实心激活状态；不联网也能正确显示。
- **统一应用自绘图标**：左侧导航、工具栏、搜索、歌曲列表与画廊、收藏星标、正在播放页、播放控制栏、播放列表、插件中心、设置页以及托盘相关图标均已迁移。
- **保留原布局、设置和曲库**：只调整图标字体与字形资源，不改动功能、插件接口或用户数据格式。Release 构建为 0 警告、0 错误；Windows 10 上已实测启动、播放栏、插件中心和设置页图标正常显示，并完成本地化、听歌统计和插件回归测试。

## 0.1.0.21 新增功能

- **图片模糊度调节**：「画境」插件新增 0%–100% 的「图片模糊度 (%)」滑块，默认 0%，原有配置无需调整即可保持清晰效果。调整时详情页预览与窗口背景实时更新，重启后保留设置。
- **整窗统一背景**：背景图不再只铺在内容区，而是连续显示到标题栏、左侧导航栏、内容区和底部播放栏；「画境」详情页也会直接预览当前背景。
- **更多背景同样可模糊**：模糊同时适用于自选图片、内置「暮色山景」和播放时跟随的专辑封面；恢复默认图片、切换封面或调整不透明度时仍保持所设模糊度。
- **兼容已有设置**：升级不会重置已选背景、不透明度与跟随封面选项。内置暮色背景补充了 PNG 资源，专辑封面与 PNG/JPG 图片都可以参与实时预览。

## 开始使用

**便携版**　完整解压后双击包内的 `启动播放器.cmd` 或 `Portable\HydrogenPlayer.exe`。首次启动时在「我的音乐」添加歌曲或文件夹。请保留 `Portable\portable.flag` 和程序的配套文件。

**从 Git 克隆**　仓库只存放源码、打包模板和许可材料。在 Windows x64 安装 .NET 10 SDK，打开 [解决方案](Source/Hydrogen%20Player%20NET10.slnx) 开发，或在仓库根目录的 PowerShell 中运行下面的命令生成完整便携版。

```powershell
.\Source\scripts\Publish-Portable.ps1
```

将 `Dist\HydrogenPlayer-Portable` 整个文件夹复制到仓库外再日常使用，便于独立更新和备份。

## 项目目录

| 路径 | 用途 |
| --- | --- |
| [Source/HydrogenPlayer_NET10](Source/HydrogenPlayer_NET10) | 播放器本体，子目录 `Plugins` 负责加载和管理扩展 |
| [Source/plugins](Source/plugins) | 共享接口、三个内置插件及打包规则 |
| [Source/tests](Source/tests) · [Source/scripts](Source/scripts) | 测试项目、检查与发布脚本 |
| [Source/docs](Source/docs) | 插件开发文档 |
| [packaging/portable](packaging/portable) | 发布时复制到包内的启动脚本和使用说明 |
| `Dist/` | 本地生成的便携版和 MSIX，不纳入 Git |

## 插件中心

在左栏点「插件中心」，在「全部」或「未启用」中选择一个扩展，点「启用」即可自动安装并启用；已启用的扩展可点「禁用」。内置的三个包在 `Portable\Extensions`，按需启用即可。可以按名称、作者、功能搜索，或只查看已启用、未启用的扩展。

| 扩展 | 使用方式 |
| --- | --- |
| 画境 | 内置暮色山景。可选本地图片，设置 5% 到 80% 的不透明度和 0% 到 100% 的图片模糊度（默认 0%）。模糊实时应用于整窗背景及插件详情预览；开启跟随封面后，封面也使用同样的模糊度，缺少封面的曲目沿用自选图片或默认山景。正在播放页的歌词背景仍由歌词设置控制。 |
| 听歌统计 | 查看收听时长、播放次数与常听歌曲。可以调整计次门槛和最近记录上限。 |
| 正在播放导出 | 将曲名和歌手写入扩展目录的 `now-playing.txt`，可供直播软件读取。关闭精简输出后还会包含音频路径及播放状态。 |

通过「从文件安装」选择 Hydrogen Player 的 `.hpplugin` 或 `.zip` 包。扩展在播放器进程内运行，拥有相同的用户权限，请只启用可信来源的扩展。禁用会保留设置。卸载会把整个扩展目录移到 `Data\RemovedPlugins`，重新安装时不会自动恢复旧设置。

## 氢实验室

Hydrogen Player 的 H 代表氢。点左栏设置上方的「插件中心」，左下角的「氢实验室」会显示当前组合。启用画境会得到水（H₂O），再启用听歌统计与正在播放导出，就会看到甘氨酸（C₂H₅NO₂）。点卡片打开组合图鉴。

外观、统计和工具分别对应氧、碳和氮。每类只算一次，安装但未启用的插件不参与。插件详情里能预览下一次变化。有插件运行时，标题栏也会显示化学式。

## 迁移和分享

- 默认数据位置为 `Portable\Data`。更新前先退出程序并备份此目录和自己的音乐。选作背景的图片会复制到扩展目录中。
- 希望连音乐一起迁移时，先将音频放入 `Portable\Music` 再导入。退出后整体复制 `Portable`。外部歌曲仍依赖原来的路径。
- 分享时打包刚生成且没有运行过的 `Dist\HydrogenPlayer-Portable`，并附上对应版本的源码或仓库链接。请勿附带自己的曲库、缓存、插件设置和日志。

## 继续开发

从 [开发说明](Source/README.md) 开始。开发扩展可以参考 [扩展接口与打包](Source/docs/Plugin-API.md) 和 [播放信息导出示例](Source/plugins/NowPlayingFilePlugin)。

默认生成未签名便携版。MSIX 的打包和签名步骤见开发说明。项目采用 [GPL-3.0-only 许可证](LICENSE)，第三方组件声明见 [Notices](Notices)，各第三方组件仍受其各自许可证约束。

界面图标采用微软开源的 [Fluent System Icons](https://github.com/microsoft/fluentui-system-icons)，随程序分发 Regular 与 Filled 字体，使 Windows 10 与 Windows 11 都能显示一致的图标。字体许可证见 [FluentSystemIcons-LICENSE.txt](Notices/FluentSystemIcons-LICENSE.txt)。源码使用方式见 [AppIcons.cs](Source/HydrogenPlayer_NET10/Helpers/AppIcons.cs)。
