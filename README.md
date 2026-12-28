# Hydrogen Player

Hydrogen Player 是一个面向 Windows 10 (1809及以上版本) 及Windows 11 x64 的本地音乐播放器，使用 C#、WinUI 3、.NET 10 和 Windows App SDK 开发。
音乐库、播放列表、收藏、歌词和设置均保存在本机，做一个体验好的离线音乐播放器。
<img width="1628" height="1038" alt="SnowShot_2026-12-28_14-48-57" src="https://github.com/user-attachments/assets/ed3e6cdd-1da6-4b0b-84ab-1a9600da2394" />

## 功能
- 提供便携包和安装版本，多种选择
- 本地音乐库导入、文件夹扫描与缺失文件清理
- 收藏、播放列表、播放队列与随机播放
- 本地歌词显示、定时暂停、全局快捷键
- 深浅主题、强调色、系统托盘和文件关联

## 运行与数据

便携包个人数据保存在 `Portable\Data`。MSIX 版安装后使用 `%LOCALAPPDATA%\HydrogenPlayer` 保存数据。程序不会删除音乐源文件，除非在删除确认中单独勾选。

## 从源码构建

需要 Windows x64 和 .NET 10 SDK。完整命令、发布步骤和代码入口见 [Source/README.md](Source/README.md)。

```powershell
cd Source
dotnet build "Hydrogen Player NET10.slnx" -c Release
powershell -NoProfile -ExecutionPolicy Bypass -File .\scripts\Test-Localization.ps1
```

## MSIX 打包与签名

项目包含 `Source/HydrogenPlayer_NET10/Package.appxmanifest`，便携构建默认仍为 `WindowsPackageType=None`。MSIX 使用自包含运行库，不包含个人 Data 或 `portable.flag`。

```powershell
cd Source
dotnet publish .\HydrogenPlayer_NET10\HydrogenPlayer.csproj -c Release -r win-x64 --self-contained true `
  -p:WindowsPackageType=MSIX -p:GenerateAppxPackageOnBuild=true `
  -p:AppxPackageSigningEnabled=false -p:AppxBundle=Never -p:AppxPackageDir=.\Dist\MSIX
```

签名前需把清单中的 `Identity Publisher` 改为签名证书主题，再使用 Windows SDK 的 `signtool.exe` 签名。仓库不包含证书、私钥或密码。当前开发包使用本机测试证书 `CN=LocalDeveloper`；对外分发应改用公开受信任的代码签名证书。

## 第三方声明

第三方组件和运行库授权见 [Notices](Notices)。

## 授权

本项目使用 [MIT License](LICENSE)。
