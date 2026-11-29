# 汐光 Ultra 推理滑条

用于 DeepSeek Harness（DSH）桌面端。直接选择原生 DeepSeek Flash 或 Pro，在「推理等级」里使用汐光的并行分析与交叉复核档位。已在 Windows 的 DSH 0.2.1-rc.3 验证。

| 档位 | 滑条效果 |
| --- | --- |
| High、Max | 蓝色，无星空 |
| Ultra X5、Ultra X10 | 紫色星空，正常速度 |
| Ultra X20、Ultra Smart | 紫色星空，动画速度为 1.75 倍 |

## 安装

- **Windows 一键安装**。下载 [Xiguang-Ultra-Slider-Setup.exe](https://github.com/4rfzfhwdcc-gif/xiguang-ultra-slider/releases/latest/download/Xiguang-Ultra-Slider-Setup.exe)。打开后确认 DSH 程序和配置目录，点击「安装并重启」。安装器会备份当前配置并迁移它识别到的旧版条目。重启可能中断正在运行的 DSH 任务，安装器未签名。
- **手动安装**。下载 [xiguang-ultra-slider-1.0.0.tgz](https://github.com/4rfzfhwdcc-gif/xiguang-ultra-slider/releases/download/v1.0.0/xiguang-ultra-slider-1.0.0.tgz)，无需解压。在 DSH 的「插件 → 添加插件 → 安装第三方插件」输入归档的完整本地路径并安装，然后重启 DSH。

如果手动从分开安装的版本升级，请先关闭旧滑条和旧汐光插件。如果旧汐光是通过本地模块加载的，请移除桌面配置 `cordis.patch.yml` 中引用该模块的条目。旧会话的模型和档位 ID 仍可识别。

可在[发布页](https://github.com/4rfzfhwdcc-gif/xiguang-ultra-slider/releases/latest)下载 SHA-256 校验文件。

## 从源码构建

在 Windows 上准备 Node.js（含 npm）、系统自带的 `tar.exe` 和 .NET Framework 4.x，在仓库目录运行以下命令。

```powershell
.\installer\build.ps1
```

脚本会检查 JavaScript 语法、打包插件、编译安装器并在临时配置下运行自检。构建产物位于 `dist`。

## 授权

本项目采用 MIT 许可证。滑条源自 [dsh-reasoning-effort-slider](https://github.com/sleepinggggggggggg/dsh-reasoning-effort-slider)，原版权声明见 [LICENSE](LICENSE)。
