# Pixel Lock

Pixel Lock 是一款 Windows 单文件图片浏览器。切换图片时保留缩放倍率和观察位置，方便对比同一处细节。进入纯净全屏后，可以用方向键浏览，用空格把想保留的原图移入拣选文件夹。

**[下载 PixelLock.exe](https://github.com/emilnier/pixel-lock/releases/latest/download/PixelLock.exe)** · [查看版本说明](https://github.com/emilnier/pixel-lock/releases)

需要 Windows 和 .NET Framework 4.8。下载后直接运行。

## 开始拣选

1. 把图片或文件夹拖进窗口。打开单张图片会同时载入同目录的图片；一次选中多个文件时，只浏览所选文件。文件名按自然顺序排列，例如 `frame1`、`frame2`、`frame10`。
2. 点击 **选择拣选文件夹**。悬停在按钮上可查看完整目标路径，点击可更换。目标目录在本次运行期间有效。
3. 按 `F11` 进入全屏，用 `←` / `→` 浏览。按一次 `空格` 会**移动当前原文件**，保留文件名与内容，并自动显示下一张。首次按空格时若尚未设置目标，程序会先让你选择目录。

遇到同名文件时会保留两份文件并提示冲突。长按空格只拣选一张。

| 操作 | 快捷键 |
| --- | --- |
| 打开图片 / 打开文件夹 | `Ctrl+O` / `Ctrl+Shift+O` |
| 上一张 / 下一张 | `←` / `→` |
| 拣选当前原图 | `空格` |
| 切换全屏 / 退出全屏 | `F11` / `Esc` |
| 以鼠标位置为中心缩放 / 平移 | 滚轮 / 按住鼠标左键拖动 |
| 适应窗口 / 原始大小 | `F` / `1` |

支持 PNG、JPEG、BMP、GIF、TIFF 和 WebP。GIF 和多页 TIFF 显示首帧，WebP 需要系统具备对应的图像解码器。

## 从源码构建

在 Windows 的 PowerShell 中，从仓库根目录运行以下命令。构建脚本使用 .NET Framework 自带的 C# 编译器，输出为 `outputs/PixelLock.exe`。

```powershell
.\outputs\source\build.ps1
```

在已登录的 Windows 桌面会话中运行回归检查。测试会短暂打开窗口和目录选择器，并在 `work` 中创建和清理测试图片副本。

```powershell
.\work\check.ps1
```
