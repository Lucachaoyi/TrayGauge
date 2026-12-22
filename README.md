# TrayGauge · 外设电量

A small Windows tray app for checking wireless peripheral batteries in one panel. The interface is in Simplified Chinese. Each device profile has its own name and polling interval. No account, cloud service or installer.

**Preview v0.3.0** · Three experimental profiles have passed simulated packet tests. Hardware confirmation is still needed. If nothing matches, the panel stays empty.

| Profile | Connection | Reference |
| --- | --- | --- |
| VGN V98 Pro V3 | 2.4 GHz, 258A:024F | [wdbattery](https://github.com/RIVERCROFT111/wdbattery) |
| Razer Viper Ultimate | 1532:007B | [OpenMouse](https://github.com/OpenMouse-Project/mouse-protocol/blob/main/docs/razer-testing.md) |
| SteelSeries Arctis Nova Pro Wireless | Base station, 1038:12E0 | [HaloDaemon protocol notes](https://github.com/TimP4w/HaloDaemon-plugins/blob/main/steelseries_arctis/docs/protocol.md) |

## Try it

Extract the Windows release ZIP. Keep the protocols folder beside TrayGauge.exe. Click the tray battery to open the panel. Click any card to rename it or change its refresh interval (5 seconds to 24 hours, or manual). The refresh button queries all connected profiles. Right-click the tray icon to exit.

## 中文说明

解压后运行 TrayGauge.exe，保留同级 protocols 目录。点击托盘电池查看电量，点击卡片可改名或设置刷新间隔。默认每五分钟刷新，频繁查询可能影响休眠。同型号设备目前共用卡片。偏好仅保存在本机 %LOCALAPPDATA%\TrayGauge 目录。

本次预览包含上表三份实验协议，仅通过模拟报文测试。欢迎在 Issues 反馈型号、连接方式、Windows 版本、电量能否读取和充电状态是否正确。请勿上传序列号、完整设备路径或个人设置文件。

## Build and test

On Windows with a .NET SDK and .NET Framework 4.8, run these commands from the repository root.

    dotnet build TrayGauge.csproj -c Release
    dotnet build tests/Tests.csproj -c Release
    .\tests\bin\Release\net48\Tests.exe protocols

The app is in bin/Release/net48. Profiles are reloaded on refresh. XML profiles send HID commands to hardware. Only install reviewed battery queries from trusted sources. Windows may deny access to some receiver interfaces. Reports of both successful and unsuccessful tests are welcome.

Built with AI assistance.
