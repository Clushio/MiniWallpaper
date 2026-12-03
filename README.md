# MiniWallpaper

MiniWallpaper 是面向 Windows 10 和 Windows 11 的轻量动态壁纸项目。当前支持本地 MP4 预览、主屏动态壁纸、循环、音量、等比缩放及壁纸恢复。开机启动将在后续阶段实现。

## 运行预览

如果已有自包含预览目录，双击其 `MiniWallpaper.exe`，然后点 **选择视频** 打开本地 MP4。预览加载后，点 **设为壁纸** 应用到主屏，点 **停止壁纸** 恢复系统背景。关闭窗口会结束本次播放。重新打开程序时，若上次壁纸处于启用状态，程序会恢复播放。点击 **停止壁纸** 会记住停止状态。默认静音并循环播放。**适应**保留完整画面，**填充**保持比例并从中心裁切。音量和显示模式也适用于预览。程序使用 Windows 的 Media Foundation 和 D3D11 播放视频。应用以普通用户权限运行，播放数据来自本地文件。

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

生成的调试或发布配置程序位于 `src\MiniWallpaper\bin\<配置>\net10.0-windows\`。添加 `-Publish` 生成 `artifacts\preview\` 下的 win-x64 自包含预览目录。

## 阶段验收

| 阶段 | 验收 |
| --- | --- |
| 1. 本地预览 | 打开 MP4 后静音播放，暂停和恢复，窗口缩放后保持比例，处理无法播放的文件，正常退出。 |
| 2. 主屏壁纸 | 在 Win10 和 Win11 24H2 以上验证图标、桌面菜单、任务栏及显示桌面功能，停止后恢复系统背景。 |
| 3. 播放设置 | 验证循环、音量和填充或适应模式。 |
| 4. 恢复 | 验证 JSON 配置、Explorer 重启、显示设置变更及文件失效。 |
| 5. 启动与发布 | 验证托盘、自启开关及未安装 .NET 的电脑上的自包含包。 |
