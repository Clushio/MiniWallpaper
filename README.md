# MiniWallpaper

MiniWallpaper 是面向 Windows 10 和 Windows 11 的轻量动态壁纸项目。当前支持本地 MP4 预览、主屏动态壁纸、循环、音量、等比缩放、壁纸恢复、托盘和登录 Windows 后自动启动。

## 下载和运行

从 [GitHub Releases](https://github.com/Clushio/MiniWallpaper/releases) 下载 Windows x64 版本。两种包均内置 .NET 桌面运行时。

- **免安装版 ZIP**：完整解压到本地目录，双击 `MiniWallpaper.exe`。
- **安装版 EXE**：安装到当前用户目录并创建开始菜单快捷方式。升级或卸载前，从托盘菜单退出程序。卸载会保留视频和已有设置。

打开控制窗口后，点 **选择视频** 打开本地 MP4。预览加载后，点 **设为壁纸** 应用到主屏，点 **停止壁纸** 恢复系统背景。关闭控制窗口会将程序留在任务栏通知区域，并继续播放已启用的桌面壁纸。单击托盘图标可打开窗口，右击可停止壁纸或退出程序。退出会结束播放并释放壁纸窗口。重新打开程序时，若上次壁纸处于启用状态，程序会恢复播放。点击 **停止壁纸** 会记住停止状态。默认静音并循环播放。**适应**保留完整画面，**填充**保持比例并从中心裁切。音量和显示模式也适用于预览。程序使用 Windows 的 Media Foundation 和 D3D11 播放视频。应用以普通用户权限运行，播放数据来自本地文件。

在窗口勾选 **开机启动** 后，程序会在当前用户登录 Windows 时在托盘运行，并按保存的设置恢复壁纸。该选项默认关闭。移动程序目录后，在新位置打开程序，再取消并重新勾选 **开机启动**，即可更新路径。Windows 的启动应用设置也会影响是否自动运行。

## 设置和恢复

配置保存在 `%LOCALAPPDATA%\MiniWallpaper\settings.json`，记录上次成功应用的视频、音量、显示模式和启用状态。Explorer 重建桌面时，程序会重新连接主屏壁纸层。原壁纸在停止时重新露出。视频移动或配置无法读取时，界面会显示提示。

## 从源码构建

需要 Windows x64、[.NET 10 SDK 10.0.4xx](https://dotnet.microsoft.com/en-us/download/dotnet/10.0) 和 Visual Studio 的 C++ 桌面工具集 v143（含 Windows SDK）。C# 界面使用 WPF，原生 DLL 使用 Windows SDK 编译。软件运行期间仅使用本地视频流。

在项目目录执行以下命令。

```powershell
.\build.ps1
```

若 SDK 解压到了独立目录，将其 `dotnet.exe` 路径传给构建脚本。

```powershell
.\build.ps1 -DotnetPath 'C:\Tools\dotnet10\dotnet.exe'
```

生成的调试或发布配置程序位于 `src\MiniWallpaper\bin\<配置>\net10.0-windows\`。添加 `-Publish` 生成 `artifacts\preview\` 下的 win-x64 自包含目录，以及 `artifacts\MiniWallpaper-win-x64.zip`。如需同时生成安装 EXE，使用 Inno Setup 6.6 或更新版本的编译器。

```powershell
.\build.ps1 -Publish -InnoSetupPath 'C:\Tools\Inno Setup 6\ISCC.exe'
```

安装包从同一份自包含文件生成，输出到 `artifacts\`。

## 阶段验收

| 阶段 | 验收 |
| --- | --- |
| 1. 本地预览 | 打开 MP4 后静音播放，暂停和恢复，窗口缩放后保持比例，处理无法播放的文件，正常退出。 |
| 2. 主屏壁纸 | 在 Win10 和 Win11 24H2 以上验证图标、桌面菜单、任务栏及显示桌面功能，停止后恢复系统背景。 |
| 3. 播放设置 | 验证循环、音量和填充或适应模式。 |
| 4. 恢复 | 验证 JSON 配置、Explorer 重启、显示设置变更及文件失效。 |
| 5. 启动与发布 | 验证托盘、自启开关及未安装 .NET 的电脑上的自包含包。 |
