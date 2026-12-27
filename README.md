![Muse Paper · 为 Windows 版 Muse 换一张壁纸](docs/cover.png)

<p align="center">
  <a href="https://github.com/pb8hvgt5jh-boop/MusePaper/releases/latest"><strong>下载 Windows x64 便携版</strong></a>
  &nbsp; · &nbsp; <a href="docs/guide.md">使用说明</a>
  &nbsp; · &nbsp; <a href="#从源码构建">从源码构建</a>
  &nbsp; · &nbsp; <a href="https://github.com/pb8hvgt5jh-boop/MusePaper/issues">反馈问题</a>
</p>

# Muse Paper

给 **Meta Muse** 单独选一张壁纸。拖入图片或视频，点一下想保留的主体，缩放窗口时画面会自动重新取景。Windows 桌面仍然使用原来的壁纸。

![Muse Paper 选图面板，正在预览内置示例「雾紫山谷」](docs/panel.png)

## 第一次使用

1. 将 Windows x64 便携包完整解压到一个固定、可写的文件夹。
2. 打开 **Meta Muse** 主窗口，再双击 `MusePaper.exe`。首次启动只显示选图面板。
3. 点 **导入文件**，或从随包的三张示例图里任选一张。点 **应用到 Muse**。
4. 想下次登录时自动恢复，勾选 **登录后自动恢复**。点关闭按钮收起面板，双击托盘月亮图标可以再次选图。

建议先用 **自动铺满** 和 **16%** 强度。竖图用在宽屏时，点 **原图定焦**，再点人物的眼睛。用滚轮拉近、拖动调整，切到 **阅读预览** 看看文字对比度。

## 素材与显示方式

**2.5.1 的视频拖动优化**　[VideoFrame.cs](src/VideoFrame.cs) 把透明度交给外层子窗口，视频在里面播放。窗口只改变位置时，播放器不再逐次查询桌面合成状态或重排画面。调整窗口大小时仍会重新取景。

| 素材 | 显示方式 | 取景 |
| --- | --- | --- |
| JPG、JPEG、PNG、BMP | 默认嵌入主窗口 | 自动铺满、居中铺满、完整、柔边 |
| MP4、M4V、WMV 及引擎视频项目 | 嵌入并静音循环，最小化暂停 | 与图片共用取景设置 |
| Wallpaper Engine 标准场景 | 由已运行的引擎打开独立播放器 | 引擎决定构图，面板显示封面 |

- **窗口移动**　默认把透明图层建成 Muse 的 [Windows 子窗口](https://learn.microsoft.com/en-us/windows/win32/winmsg/window-features#child-windows)。平移由系统一起处理，尺寸或层级改变时再调整图层。切到其他软件时保留图层，由系统决定遮挡关系。
- **点击与阅读**　图层允许鼠标穿透。半透明画面也会叠在文字上，建议根据明暗调整强度。程序不修改 Muse 安装文件，不读取聊天内容。
- **兼容模式**　嵌入创建失败时会尝试独立跟随窗口。遇到图层不可见的情况，也可手动启用。独立窗口和引擎场景在快速移动时可能略有延迟。
- **后台运行**　壁纸需要 Muse Paper 进程。关闭面板会保留托盘，右键退出会移除图层。登录恢复默认关闭，只在用户勾选后写入当前用户的启动项。

## 环境与验证

面向 Windows 11 x64、.NET Framework 4.8 及以上、Microsoft Store 版 Meta Muse。应用按 `Facebook.Muse` 包目录、`Muse.Root.exe` 和主窗口特征识别目标，排除辅助窗。其他发行版及后续窗口结构变更可能影响识别。图片和视频可独立使用，视频解码取决于系统组件。

在 Meta Muse 7.19 上用临时色块验证过嵌入显色和鼠标穿透。仓库自动测试使用两个独立进程和专用测试窗，覆盖 336 组取景、切换遮挡、连续移动、调整尺寸、最小化还原、关闭重连和清理。移动测试核对窗口坐标，无法测量显示器实际呈现每帧的延迟。被遮挡的颜色采样会注明跳过。

## 从源码构建

在 Windows 上打开项目目录，用 PowerShell 运行以下命令。构建脚本使用系统 .NET Framework x64 编译器，无需下载 NuGet 包。

```powershell
.\Compile.ps1
.\bin\MusePaper.exe
```

运行回归测试时会短暂显示并切换测试窗口。请保持桌面解锁，尽量不要遮挡测试区域。测试无需启动 Muse，也不会应用个人壁纸。

```powershell
.\Compile.ps1 -Test
```

| 代码 | 功能 |
| --- | --- |
| [Main.xaml](src/Main.xaml) · [App.cs](src/App.cs) | 选图、预览、设置 |
| [Layout.cs](src/Layout.cs) · [Catalog.cs](src/Catalog.cs) | 取景和本地素材读取 |
| [Windows.cs](src/Windows.cs) · [Follow.cs](src/Follow.cs) | 目标识别、嵌入、窗口事件 |
| [Playback.cs](src/Playback.cs) · [TrayHost.cs](src/TrayHost.cs) | 渲染线程、托盘与登录恢复 |
| [Regression.cs](tests/Regression.cs) | 跨进程测试与取景检查 |

独立社区项目，与 Meta 和 Wallpaper Engine 没有隶属关系。便携程序未签名。提交问题时请说明系统版本、Muse 版本、素材类型和显示模式，注意遮盖对话与本地路径。

可选的视频回归测试会在专用测试窗口检查嵌入、移动、缩放和最小化还原。传入一个本地 MP4 文件即可，命令为 `.\Compile.ps1 -Video '.\sample.mp4'`。
